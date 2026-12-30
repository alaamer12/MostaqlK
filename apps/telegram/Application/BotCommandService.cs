using System.Collections.Concurrent;
using MostaqlK.Core;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.FeatureFlags;
using MostaqlK.Telegram.Localization;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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
    ITelegramFeatureFacade flags,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    private const int MaxSavedQueries = 10;
    private const string QueryStatusValidating = "validating";
    private static readonly TimeSpan QueryValidationPollInterval = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan QueryValidationTimeout = TimeSpan.FromMinutes(5);
    private static readonly NonEmptyString DefaultDisplayName = NonEmptyString.From(PlainString.From("user"));
    private static readonly PositiveLong InitialRowVersion = PositiveLong.From(PlainLong.From(1));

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
        if (existing is null && !flags.AreSignupsEnabled.Value)
        {
            var notice = BuiltInTelegramCopyPacks.Resolve(TelegramLanguages.NewSubscriberDefault);
            await transport.SendMessageAsync(chatId, notice.SignupsPaused(), keyboard: null, cancellationToken);
            return;
        }

        var snapshot = existing ?? NewSubscriber(chatId, update.DisplayName);
        var copy = BuiltInTelegramCopyPacks.Resolve(snapshot.LanguageTag);

        var command = update.Command is { } raw ? TelegramBotCommands.Parse(PlainString.From(raw)) : (TelegramBotCommand?)null;
        var callback = update.CallbackData is { } cb ? TelegramCallbackCodec.Parse(cb) : (BotCallback?)null;

        if (command == TelegramBotCommand.Filter && !flags.AreSavedQueriesEnabled.Value)
        {
            command = TelegramBotCommand.Unknown;
        }

        // Handle ADR-0021 Upgrade button callback directly in Application via Platform API.
        if (callback is { Kind: BotCallbackKind.Upgrade } upgradeCallback)
        {
            await HandleUpgradeCallbackAsync(chatId, snapshot.LanguageTag, upgradeCallback.Argument, copy, cancellationToken);
            return;
        }

        if (command is null && callback is null
            && snapshot.PendingInput == PendingInputKind.Query
            && flags.AreSavedQueriesEnabled.Value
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
                or BotCallbackKind.CategoryToggle
                or BotCallbackKind.CategoryPage
                or BotCallbackKind.Restart
            || (callback?.Kind == BotCallbackKind.Next
                && snapshot.OnboardingStep is OnboardingStep.Sources or OnboardingStep.Categories);

        var (sources, categories, sourceLabels, categoryLabels) = needsCatalog
            ? await LoadCatalogAsync(snapshot.LanguageTag, cancellationToken)
            : (Array.Empty<SourceId>(), Array.Empty<NonEmptyString>(),
                new Dictionary<SourceId, NonEmptyString>(), new Dictionary<NonEmptyString, NonEmptyString>());

        var input = new BotInput(chatId, command, callback, update.Text is null ? null : PlainString.From(update.Text));
        var (next, actions) = OnboardingStateMachine.Reduce(
            snapshot, input, copy, sources, categories, sourceLabels, categoryLabels);

        if (!next.Equals(snapshot))
        {
            await subscribers.SaveAsync(next, cancellationToken);
        }

        foreach (var action in actions)
        {
            await ExecuteActionAsync(chatId, update.MessageId, action, cancellationToken);
        }
    }

    private async Task HandleUpgradeCallbackAsync(
        TelegramChatId chatId,
        LanguageTag languageTag,
        PlainString actionKeyRaw,
        ITelegramCopyPack copy,
        CancellationToken cancellationToken)
    {
        if (!UpgradeActionKey.TryFrom(actionKeyRaw, out var actionKey))
        {
            await transport.SendMessageAsync(chatId, copy.UnknownCommand(languageTag), keyboard: null, cancellationToken);
            return;
        }

        var result = await platformApi.RecordUpgradeIntentAsync(
            chatId, actionKey, $"tgu-{Guid.NewGuid():N}", cancellationToken);
        var reply = result.Success
            ? copy.AccessUpgradeRecorded(languageTag)
            : copy.QueryUnavailable(languageTag);
        await transport.SendMessageAsync(chatId, reply, keyboard: null, cancellationToken);
    }

    private async Task ExecuteActionAsync(
        TelegramChatId chatId, TelegramMessageId? replyToMessageId, BotAction action, CancellationToken cancellationToken)
    {
        var keyboard = action.Keyboard?
            .Select(row => (IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>)row
                .Select(cell => (cell.Label.Value, cell.CallbackData))
                .ToArray())
            .ToArray();

        switch (action.Kind)
        {
            case BotActionKind.SendMessage:
                await transport.SendMessageAsync(chatId, action.Text.Value, keyboard, cancellationToken);
                break;
            case BotActionKind.EditMessage:
                if (replyToMessageId is { } messageId)
                {
                    await transport.EditMessageAsync(chatId, messageId, action.Text.Value, keyboard, cancellationToken);
                }
                else
                {
                    await transport.SendMessageAsync(chatId, action.Text.Value, keyboard, cancellationToken);
                }

                break;
        }
    }

    private static SubscriberSnapshot NewSubscriber(TelegramChatId chatId, string? displayName) =>
        new(chatId,
            NonEmptyString.TryFrom(PlainString.From(displayName ?? string.Empty).Trim(), out var parsedName)
                ? parsedName
                : DefaultDisplayName,
            TelegramLanguages.NewSubscriberDefault,
            SubscriberState.Onboarding,
            OnboardingStep.Sources,
            new HashSet<SourceId>(),
            new HashSet<NonEmptyString>(),
            PendingInputKind.None,
            InitialRowVersion);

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
            await transport.SendMessageAsync(
                chatId, copy.QueryValidating(snapshot.LanguageTag), keyboard: null, cancellationToken);
            TrackQueryValidation(chatId, snapshot.LanguageTag, text, cancellationToken);
            return;
        }

        await CompleteQueryRegistrationAsync(chatId, snapshot.LanguageTag, registration, cancellationToken);
    }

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
            var adjusted = await platformApi.AdjustQuerySubscribersAsync(
                query.QueryId, delta: 1, cancellationToken);
            if (!adjusted.Success)
            {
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
                // Host shutdown mid-poll — the user can retry via /filter.
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await TrySendUnavailableNoticeAsync(chatId, languageTag);
            }
            finally
            {
                _queryValidationInFlight.TryRemove(key, out _);
            }
        }, CancellationToken.None);
    }

    [ErrorOutcome(ErrorOutcome.Ignored, Label = "best-effort-validation-fallback-notice")]
    private async Task TrySendUnavailableNoticeAsync(TelegramChatId chatId, LanguageTag languageTag)
    {
        try
        {
            var copy = BuiltInTelegramCopyPacks.Resolve(languageTag);
            await transport.SendMessageAsync(
                chatId, copy.QueryUnavailable(languageTag), keyboard: null,
                CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort notice only — never let the tracker fault the host.
        }
    }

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

    private async Task<(
        IReadOnlyList<SourceId> Sources,
        IReadOnlyList<NonEmptyString> Categories,
        IReadOnlyDictionary<SourceId, NonEmptyString> SourceLabels,
        IReadOnlyDictionary<NonEmptyString, NonEmptyString> CategoryLabels)> LoadCatalogAsync(
        LanguageTag languageTag,
        CancellationToken cancellationToken)
    {
        var sourcesTask = platformApi.FetchSourcesAsync(cancellationToken);
        var categoriesTask = platformApi.FetchCategoriesAsync(cancellationToken);
        await Task.WhenAll(sourcesTask, categoriesTask);

        var isArabic = languageTag == LanguageTag.Arabic || languageTag.Parent == LanguageTag.Arabic;
        var sourceLabels = new Dictionary<SourceId, NonEmptyString>();
        var sources = Array.Empty<SourceId>();
        if (await sourcesTask is { Success: true, Value: { } sourceList })
        {
            sources = sourceList.Sources.Select(s => s.SourceId).ToArray();
            foreach (var descriptor in sourceList.Sources)
            {
                var label = isArabic
                    ? descriptor.DisplayName
                    : NonEmptyString.TryFrom(descriptor.DisplayNameEn ?? PlainString.Empty, out var en)
                        ? en
                        : descriptor.DisplayName;
                sourceLabels[descriptor.SourceId] = label;
            }
        }

        var categoryLabels = new Dictionary<NonEmptyString, NonEmptyString>();
        var categories = new List<NonEmptyString>();
        if (await categoriesTask is { Success: true, Value: { } categoryList })
        {
            foreach (var category in categoryList.Categories)
            {
                if (!NonEmptyString.TryFrom(PlainString.From(category.Slug), out var slug))
                {
                    continue;
                }

                categories.Add(slug);
                var labelRaw = isArabic ? category.LabelAr : category.LabelEn;
                categoryLabels[slug] = NonEmptyString.TryFrom(PlainString.From(labelRaw), out var label)
                    ? label
                    : slug;
            }
        }

        return (sources, categories, sourceLabels, categoryLabels);
    }
}
