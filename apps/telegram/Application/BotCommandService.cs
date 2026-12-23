using MostaqlK.Core.FeatureFlags;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;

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
    IPlatformApiClient platformApi,
    ITelegramTransport transport,
    IFeatureFlagEvaluator flags)
{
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
        if (existing is null && !flags.IsEnabled(FeatureFlags.TelegramNewSignups).Value)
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
            1);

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
