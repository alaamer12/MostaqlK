using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Application service: turns one inbound <see cref="TelegramUpdate"/> into state-machine
/// transitions + outbound <see cref="BotAction"/>s over <see cref="ITelegramTransport"/>.
/// Loads/saves the subscriber snapshot; resolves catalog strings (sources/categories)
/// through the Platform API client with graceful empty-list fallback when the API is down.
/// </summary>
public sealed class BotCommandService(
    ISubscriberRepository subscribers,
    IPlatformApiClient platformApi,
    ITelegramTransport transport,
    ITelegramCopyPack copyPack)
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
        var snapshot = existing ?? NewSubscriber(chatId, update.DisplayName);
        var available = await LoadCatalogAsync(cancellationToken);

        var input = new BotInput(chatId, update.Command, update.CallbackData, update.Text);
        var (next, actions) = OnboardingStateMachine.Reduce(
            snapshot, input, copyPack, available.Sources, available.Categories);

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
        long chatId, long? replyToMessageId, BotAction action, CancellationToken cancellationToken)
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
                break;
            case BotActionKind.AnswerCallback:
                break;
        }
    }

    private static SubscriberSnapshot NewSubscriber(long chatId, string? displayName) =>
        new(chatId,
            string.IsNullOrWhiteSpace(displayName) ? "user" : displayName!,
            "ar",
            SubscriberState.Onboarding,
            OnboardingStep.Sources,
            new HashSet<string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal),
            1);

    private async Task<(IReadOnlyList<string> Sources, IReadOnlyList<string> Categories)> LoadCatalogAsync(
        CancellationToken cancellationToken)
    {
        var sourcesTask = platformApi.FetchSourcesAsync(cancellationToken);
        var categoriesTask = platformApi.FetchCategoriesAsync(cancellationToken);
        await Task.WhenAll(sourcesTask, categoriesTask);

        var sources = sourcesTask.Result.Success
            ? sourcesTask.Result.Value!.Sources.Select(s => s.SourceId).ToArray()
            : Array.Empty<string>();
        var categories = categoriesTask.Result.Success
            ? categoriesTask.Result.Value!.Categories.Select(c => c.Slug).ToArray()
            : Array.Empty<string>();
        return (sources, categories);
    }
}
