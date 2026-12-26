using System.Collections.Concurrent;

using MostaqlK.Core;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Telegram.FeatureFlags;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Application service: turns one inbound <see cref="TelegramUpdate"/> into state-machine
/// transitions + outbound <see cref="BotAction"/>s over <see cref="ITelegramTransport"/>.
/// Loads/saves the subscriber snapshot; resolves the copy pack per subscriber language
/// and the catalog strings (sources/categories) through the Platform API client with
/// graceful empty-list fallback when the API is down.
/// </summary>
public sealed class BotCommandService(
    ISubscriberRepository subscribers,
    ISubscriberQueryRepository subscriberQueries,
    IPlatformApiClient platformApi,
    ITelegramTransport transport,
    IFeatureFlagEvaluator flags,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <summary>Per-subscriber cap on saved searches — bounds P2 poll lanes and picker noise.</summary>
    private const int MaxSavedQueries = 10;

    /// <summary>
    /// Admin contract vocabulary for <c>POST /queries</c>: validation runs off the request
    /// path (the live ping can queue behind the source's request gate for minutes), so the
    /// endpoint answers <c>202 { status: "validating" }</c> until the row flips active.
    /// </summary>
    private const string QueryStatusValidating = "validating";
    private static readonly TimeSpan QueryValidationPollInterval = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan QueryValidationTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Chats with a background validation poll in flight — a second captured query from
    /// the same chat joins the "still validating" notice instead of stacking pollers.
    /// </summary>
    private readonly ConcurrentDictionary<long, byte> _queryValidationInFlight = new();
    public async Task HandleUpdateAsync(TelegramUpdate update, CancellationToken cancellationToken)
    {
        if (update.ChatId is not { } chatId)
        {
            return;
        }

        if (update.CallbackQueryId is { Length: > 0 } callbackQueryId)
        {
            await transport.AnswerCallbackAsync(callbackQueryId, cancellationToken);
        }

        var existing = await subscribers.GetAsync(chatId, cancellationToken);
        if (existing is null && !flags.IsEnabled(TelegramFlags.OpsTelegramSignups).Value)
        {
            // telegram.new_signups OFF: first contact gets the TG-008 notice and
            // no subscriber row is created; existing subscribers are unaffected.
            var notice = BuiltInTelegramCopyPacks.Resolve(TelegramLanguages.NewSubscriberDefault);
            await transport.SendMessageAsync(chatId, notice.SignupsPaused(), keyboard: null, cancellationToken);
            return;
        }

        var snapshot = existing ?? NewSubscriber(chatId, update.DisplayName);
        var copy = BuiltInTelegramCopyPacks.Resolve(snapshot.LanguageTag);

        // The Platform API catalog is only needed when the input can actually reach
        // a picker: onboarding entry commands, picker callbacks, and Next on the
        // sources step (which renders the categories picker). /help, /lang, plain
        // text and confirm/restart/lang callbacks must not cost two API calls.
        // Parse once at the boundary: the catalog decision and the state machine
        // share the same typed values — raw tokens never enter Core.
        var command = update.Command is { } raw ? TelegramBotCommands.Parse(raw) : (TelegramBotCommand?)null;
        var callback = update.CallbackData is { } cb ? TelegramCallbackCodec.Parse(cb) : (BotCallback?)null;

        // /filter is flag-gated: OFF maps to Unknown so the menu entry never half-works.
        if (command == TelegramBotCommand.Filter
            && !flags.IsEnabled(TelegramFlags.RelTelegramSavedQueries).Value)
        {
            command = TelegramBotCommand.Unknown;
        }

        // pending_input capture: the NEXT plain text message is the saved-search payload.
        // Commands/callbacks never reach here — the state machine consumes+clears pending.
        // Flag-gated like /filter itself: a stale PendingInput.Query must not capture text
        // while rel.telegram.queries.saved_queries is OFF.
        if (command is null && callback is null
            && snapshot.PendingInput == PendingInputKind.Query
            && flags.IsEnabled(TelegramFlags.RelTelegramSavedQueries).Value
            && !string.IsNullOrWhiteSpace(update.Text))
        {
            await HandleQueryInputAsync(chatId, snapshot, update.Text, copy, cancellationToken);
            return;
        }

        var needsCatalog =
            command == TelegramBotCommand.Start
            || (command == TelegramBotCommand.Prefs
                && snapshot.State is SubscriberState.Active or SubscriberState.Paused)
            || callback?.Kind is BotCallbackKind.SourceToggle
                or BotCallbackKind.CategoryToggle or BotCallbackKind.Restart
            || (callback?.Kind == BotCallbackKind.Next
                && snapshot.OnboardingStep == OnboardingStep.Sources);

        var (sources, categories) = needsCatalog
            ? await LoadCatalogAsync(cancellationToken)
            : ((IReadOnlyList<SourceId>)Array.Empty<SourceId>(), (IReadOnlyList<string>)Array.Empty<string>());

        var input = new BotInput(chatId, command, callback, update.Text);
        var (next, actions) = OnboardingStateMachine.Reduce(
            snapshot, input, copy, sources, categories);

        if (!next.Equals(snapshot))
        {
            await subscribers.SaveAsync(next, cancellationToken);
        }

        foreach (var action in actions)
        {
            await ExecuteActionAsync(chatId, update.MessageId, action, cancellationToken);
        }
    }

    private async Task ExecuteActionAsync(
        TelegramChatId chatId, TelegramMessageId? replyToMessageId, BotAction action, CancellationToken cancellationToken)
    {
        switch (action.Kind)
        {
            case BotActionKind.SendMessage:
                await transport.SendMessageAsync(chatId, action.Text, action.Keyboard, cancellationToken);
                break;
            case BotActionKind.EditMessage:
                if (replyToMessageId is { } messageId)
                {
                    await transport.EditMessageAsync(chatId, messageId, action.Text, action.Keyboard, cancellationToken);
                }
                else
                {
                    // Callback without a message (inline-mode) — nothing to edit; send instead.
                    await transport.SendMessageAsync(chatId, action.Text, action.Keyboard, cancellationToken);
                }

                break;
        }
    }

    private static SubscriberSnapshot NewSubscriber(TelegramChatId chatId, string? displayName) =>
        new(chatId,
            string.IsNullOrWhiteSpace(displayName) ? "user" : displayName,
            TelegramLanguages.NewSubscriberDefault,
            SubscriberState.Onboarding,
            OnboardingStep.Sources,
            new HashSet<SourceId>(),
            new HashSet<string>(StringComparer.Ordinal),
            PendingInputKind.None,
            1);

    /// <summary>
    /// Handles the pending-input capture: registers the pasted URL/query on the Platform API
    /// (single validation ping admin-side), links it locally, bumps the global subscriber
    /// count only when the link is new, and always consumes the pending state — retries go
    /// through /filter again.
    /// </summary>
    private async Task HandleQueryInputAsync(
        TelegramChatId chatId,
        SubscriberSnapshot snapshot,
        string text,
        ITelegramCopyPack copy,
        CancellationToken cancellationToken)
    {
        var consumed = snapshot with { PendingInput = PendingInputKind.None };
        await subscribers.SaveAsync(consumed, cancellationToken);

        if (await subscriberQueries.CountAsync(chatId, cancellationToken) >= MaxSavedQueries)
        {
            await transport.SendMessageAsync(
                chatId, copy.QueryLimitReached(snapshot.LanguageTag, MaxSavedQueries),
                keyboard: null, cancellationToken);
            return;
        }

        var registration = await platformApi.RegisterQueryAsync(
            text, sourceId: null,
            idempotencyKey: $"tgq-{Guid.NewGuid():N}", cancellationToken);

        if (registration.Success && registration.Value is { Status: QueryStatusValidating })
        {
            // The admin validates off-request (live ping behind the rate gate can take
            // minutes). Tell the user once, then hand the re-poll to a background
            // tracker — awaiting it here would stall the single update loop for every
            // other subscriber (F1: one /filter must never become a bot-wide DoS).
            await transport.SendMessageAsync(
                chatId, copy.QueryValidating(snapshot.LanguageTag), keyboard: null, cancellationToken);
            TrackQueryValidation(chatId, snapshot.LanguageTag, text, cancellationToken);
            return;
        }

        await CompleteQueryRegistrationAsync(chatId, snapshot.LanguageTag, registration, cancellationToken);
    }

    /// <summary>
    /// Finishes a query registration once validation settled: maps the outcome onto the
    /// localized notice, links the query locally, bumps the global subscriber count only
    /// for a genuinely new link, and rolls the link back if the count bump fails.
    /// Shared by the synchronous path and the background validation tracker.
    /// </summary>
    private async Task CompleteQueryRegistrationAsync(
        TelegramChatId chatId,
        LanguageTag languageTag,
        PlatformApiResult<SavedQueryRegistration> registration,
        CancellationToken cancellationToken)
    {
        var copy = BuiltInTelegramCopyPacks.Resolve(languageTag);
        if (!registration.Success || registration.Value is not { } query
            || string.Equals(query.Status, QueryStatusValidating, StringComparison.Ordinal))
        {
            var message = registration.Error?.Code.Value switch
            {
                TelegramErrors.CodeQueryRejected => copy.QueryRejected(languageTag),
                TelegramErrors.CodePlatformTransient or TelegramErrors.CodePlatformDisabled
                    or TelegramErrors.CodeTransportTransient => copy.QueryUnavailable(languageTag),
                _ => copy.QueryInvalid(languageTag),
            };
            await transport.SendMessageAsync(chatId, message, keyboard: null, cancellationToken);
            return;
        }

        if (!SourceId.TryFrom(PlainString.From(query.SourceId), out var sourceId))
        {
            await transport.SendMessageAsync(
                chatId, copy.QueryUnavailable(languageTag), keyboard: null, cancellationToken);
            return;
        }

        var added = await subscriberQueries.AddAsync(
            chatId, new SavedQueryRef(query.QueryId, sourceId, query.Query), cancellationToken);
        if (added)
        {
            // The global count drives the P2 poll scheduler — only a genuinely new link bumps it.
            var adjusted = await platformApi.AdjustQuerySubscribersAsync(
                query.QueryId, delta: 1, cancellationToken);
            if (!adjusted.Success)
            {
                // Roll the local link back: an uncounted query would never be polled — better
                // to fail visibly and let the user retry (validation is now cached admin-side).
                await subscriberQueries.RemoveAsync(chatId, query.QueryId, cancellationToken);
                await transport.SendMessageAsync(
                    chatId, copy.QueryUnavailable(languageTag), keyboard: null, cancellationToken);
                return;
            }
        }

        await transport.SendMessageAsync(
            chatId, copy.QuerySaved(languageTag, query.Query, query.ProjectCount),
            keyboard: null, cancellationToken);
    }

    /// <summary>
    /// Runs the validation re-poll off the update loop, then delivers the outcome message.
    /// Deduped per chat; failures degrade to the unavailable notice. The poller's own
    /// deadline bounds the task's lifetime even if the host never shuts down.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "background-query-validation-tracker")]
    private void TrackQueryValidation(
        TelegramChatId chatId, LanguageTag languageTag, string text, CancellationToken cancellationToken)
    {
        var key = chatId.Primitive.Value;
        if (!_queryValidationInFlight.TryAdd(key, 0))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var registration = await PollQueryValidationAsync(text, cancellationToken);
                await CompleteQueryRegistrationAsync(chatId, languageTag, registration, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Host shutdown mid-poll — the query simply stays unregistered; the user
                // can retry via /filter (admin-side validation is cached by text).
            }
            catch (Exception)
            {
                try
                {
                    var copy = BuiltInTelegramCopyPacks.Resolve(languageTag);
                    await transport.SendMessageAsync(
                        chatId, copy.QueryUnavailable(languageTag), keyboard: null,
                        CancellationToken.None);
                }
#pragma warning disable RCS1075 // Deliberate fail-safe: the fallback notice is best-effort only.
                catch (Exception)
                {
                    // Best-effort notice only — never let the tracker fault the host.
                }
#pragma warning restore RCS1075
            }
            finally
            {
                _queryValidationInFlight.TryRemove(key, out _);
            }
        }, CancellationToken.None);
    }

    /// <summary>
    /// Re-POSTs the same query text until validation settles: a non-<c>validating</c> success
    /// (the row is active), a terminal refusal (rejected/invalid/disabled — polling cannot
    /// change those), or <see cref="QueryValidationTimeout"/>. Transient transport/API
    /// failures keep polling — they are the expected shape while the admin is busy.
    /// Each attempt carries a fresh Idempotency-Key because the admin caches 2xx responses
    /// per key and would otherwise replay the first 202 indefinitely.
    /// </summary>
    private async Task<PlatformApiResult<SavedQueryRegistration>> PollQueryValidationAsync(
        string text, CancellationToken cancellationToken)
    {
        var deadline = _time.GetUtcNow() + QueryValidationTimeout;
        while (true)
        {
            await Task.Delay(QueryValidationPollInterval, _time, cancellationToken);
            var result = await platformApi.RegisterQueryAsync(
                text, sourceId: null,
                idempotencyKey: $"tgq-{Guid.NewGuid():N}", cancellationToken);

            if (result.Success && result.Value is { } registration
                && !string.Equals(registration.Status, QueryStatusValidating, StringComparison.Ordinal))
            {
                return result;
            }

            if (result.Error?.Code.Value is TelegramErrors.CodeQueryRejected
                or TelegramErrors.CodePlatformBadRequest or TelegramErrors.CodePlatformDisabled)
            {
                return result;
            }

            if (_time.GetUtcNow() >= deadline)
            {
                return result;
            }
        }
    }

    private async Task<(IReadOnlyList<SourceId> Sources, IReadOnlyList<string> Categories)> LoadCatalogAsync(
        CancellationToken cancellationToken)
    {
        var sourcesTask = platformApi.FetchSourcesAsync(cancellationToken);
        var categoriesTask = platformApi.FetchCategoriesAsync(cancellationToken);
        await Task.WhenAll(sourcesTask, categoriesTask);

        var sources = await sourcesTask is { Success: true, Value: { } sourceList }
            ? sourceList.Sources.Select(s => s.SourceId).ToArray()
            : Array.Empty<SourceId>();
        var categories = await categoriesTask is { Success: true, Value: { } categoryList }
            ? categoryList.Categories.Select(c => c.Slug).ToArray()
            : Array.Empty<string>();
        return (sources, categories);
    }
}
