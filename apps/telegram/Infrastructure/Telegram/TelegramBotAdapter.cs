using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;

namespace MostaqlK.Telegram.Infrastructure.Telegram;

/// <summary>
/// Sole Telegram.Bot importer — the transport boundary. Wraps every Bot API call into
/// <see cref="TelegramTransportResult{T}"/>, mapping ApiRequestException 429/403 onto
/// TG-002/TG-003 and everything else onto TG-004. Long-polling only; webhook mode is
/// flag-gated and deferred (telegram.webhook_mode).
/// </summary>
public sealed class TelegramBotAdapter : ITelegramTransport, IAsyncDisposable
{
    private readonly TelegramBotClient _client;

    public TelegramBotAdapter(string botToken)
    {
        _client = new TelegramBotClient(botToken);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled)]
    public async Task<TelegramTransportResult<long>> SendMessageAsync(
        long chatId,
        string htmlText,
        IReadOnlyList<IReadOnlyList<(string Label, string CallbackData)>>? keyboard,
        CancellationToken cancellationToken)
    {
        try
        {
            var markup = ToMarkup(keyboard);
            var message = await _client.SendMessage(
                chatId: chatId,
                text: htmlText,
                parseMode: ParseMode.Html,
                replyMarkup: markup,
                cancellationToken: cancellationToken);
            return new TelegramTransportResult<long>(true, message.MessageId, null);
        }
        catch (Exception ex)
        {
            return Failure<long>(ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled)]
    public async Task<TelegramTransportResult<bool>> EditMessageAsync(
        long chatId,
        long messageId,
        string htmlText,
        IReadOnlyList<IReadOnlyList<(string Label, string CallbackData)>>? keyboard,
        CancellationToken cancellationToken)
    {
        try
        {
            await _client.EditMessageText(
                chatId: chatId,
                messageId: (int)messageId,
                text: htmlText,
                parseMode: ParseMode.Html,
                replyMarkup: ToMarkup(keyboard),
                cancellationToken: cancellationToken);
            return new TelegramTransportResult<bool>(true, true, null);
        }
        catch (Exception ex)
        {
            return Failure<bool>(ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled)]
    public async Task AnswerCallbackAsync(string callbackQueryId, CancellationToken cancellationToken)
    {
        try
        {
            await _client.AnswerCallbackQuery(callbackQueryId: callbackQueryId, cancellationToken: cancellationToken);
        }
        catch (Exception)
        {
            // AnswerCallbackQuery failures are cosmetic — the client spinner times out on its own.
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled)]
    public async Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
        long offset, int timeoutSeconds, CancellationToken cancellationToken)
    {
        try
        {
            var updates = await _client.GetUpdates(
                offset: (int)offset,
                timeout: timeoutSeconds,
                cancellationToken: cancellationToken);

            return updates.Select(MapUpdate).ToArray();
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static TelegramUpdate MapUpdate(Update update)
    {
        var chatId = update.Message?.Chat.Id
            ?? update.CallbackQuery?.Message?.Chat.Id
            ?? update.CallbackQuery?.From.Id;

        var command = update.Message?.Text?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (command is { Length: > 0 } && !command.StartsWith('/'))
        {
            command = null;
        }

        return new TelegramUpdate(
            UpdateId: update.Id,
            ChatId: chatId,
            DisplayName: update.Message?.From?.FirstName ?? update.CallbackQuery?.From.FirstName,
            Command: command,
            CallbackData: update.CallbackQuery?.Data,
            Text: update.Message?.Text,
            CallbackQueryId: update.CallbackQuery?.Id,
            MessageId: (long?)(update.Message?.MessageId ?? update.CallbackQuery?.Message?.MessageId));
    }

    private static InlineKeyboardMarkup? ToMarkup(
        IReadOnlyList<IReadOnlyList<(string Label, string CallbackData)>>? keyboard)
    {
        if (keyboard is null || keyboard.Count == 0)
        {
            return null;
        }

        var rows = keyboard
            .Select(row => row
                .Select(cell => (InlineKeyboardButton)InlineKeyboardButton.WithCallbackData(cell.Label, cell.CallbackData))
                .ToArray())
            .ToArray();
        return new InlineKeyboardMarkup(rows);
    }

    private static TelegramTransportResult<T> Failure<T>(Exception exception)
    {
        if (exception is ApiRequestException api)
        {
            if (api.ErrorCode == 429)
            {
                return new TelegramTransportResult<T>(false, default, TelegramErrors.TelegramRateLimited(),
                    RetryAfterSeconds(api));
            }

            if (api.ErrorCode == 403)
            {
                return new TelegramTransportResult<T>(false, default, TelegramErrors.TelegramBlocked());
            }
        }

        return new TelegramTransportResult<T>(false, default, TelegramErrors.PlatformApiTransient());
    }

    private static int? RetryAfterSeconds(ApiRequestException api)
    {
        return api.Parameters?.RetryAfter;
    }

    public ValueTask DisposeAsync()
    {
        // TelegramBotClient is stateless HTTP — nothing to dispose.
        return ValueTask.CompletedTask;
    }
}
