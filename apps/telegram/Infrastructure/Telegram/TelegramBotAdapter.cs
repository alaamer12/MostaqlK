using MostaqlK.Core;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace MostaqlK.Telegram.Infrastructure.Telegram;

/// <summary>
/// Sole Telegram.Bot importer — the transport boundary. Wraps every Bot API call into
/// <see cref="TelegramTransportResult{T}"/>, mapping ApiRequestException 429/403 onto
/// TG-002/TG-003 and preserving exception causes on <see cref="DomainError.Cause"/>.
/// </summary>
public sealed class TelegramBotAdapter : ITelegramTransport, IAsyncDisposable
{
    private readonly TelegramBotClient _client;

    public TelegramBotAdapter(string botToken, string? botApiBaseUrl = null)
    {
        _client = string.IsNullOrWhiteSpace(botApiBaseUrl)
            ? new TelegramBotClient(botToken)
            : new TelegramBotClient(new TelegramBotClientOptions(botToken, botApiBaseUrl));
    }

    [ErrorOutcome(ErrorOutcome.Handled)]
    public async Task<TelegramTransportResult<TelegramMessageId>> SendMessageAsync(
        TelegramChatId chatId,
        string htmlText,
        IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? keyboard,
        CancellationToken cancellationToken)
    {
        try
        {
            var markup = ToMarkup(keyboard);
            var message = await _client.SendMessage(
                chatId: chatId.Primitive.Value,
                text: htmlText,
                parseMode: ParseMode.Html,
                replyMarkup: markup,
                cancellationToken: cancellationToken);
            return TelegramTransportResult<TelegramMessageId>.Ok(
                TelegramMessageId.From(PlainInt.From(message.MessageId)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failure<TelegramMessageId>(ex);
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled)]
    public async Task<TelegramTransportResult<TelegramMessageId>> SendMessageWithButtonsAsync(
        TelegramChatId chatId,
        string htmlText,
        IReadOnlyList<IReadOnlyList<InlineButtonCell>>? keyboard,
        CancellationToken cancellationToken)
    {
        try
        {
            var markup = ToMarkup(keyboard);
            var message = await _client.SendMessage(
                chatId: chatId.Primitive.Value,
                text: htmlText,
                parseMode: ParseMode.Html,
                replyMarkup: markup,
                cancellationToken: cancellationToken);
            return TelegramTransportResult<TelegramMessageId>.Ok(
                TelegramMessageId.From(PlainInt.From(message.MessageId)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failure<TelegramMessageId>(ex);
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled)]
    public async Task<TelegramTransportResult<bool>> EditMessageAsync(
        TelegramChatId chatId,
        TelegramMessageId messageId,
        string htmlText,
        IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? keyboard,
        CancellationToken cancellationToken)
    {
        try
        {
            await _client.EditMessageText(
                chatId: chatId.Primitive.Value,
                messageId: messageId.Primitive.Value,
                text: htmlText,
                parseMode: ParseMode.Html,
                replyMarkup: ToMarkup(keyboard),
                cancellationToken: cancellationToken);
            return TelegramTransportResult<bool>.Ok(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failure<bool>(ex);
        }
    }

    [ErrorOutcome(ErrorOutcome.Ignored, Label = "cosmetic-callback-spinner-ack")]
    public async Task AnswerCallbackAsync(string callbackQueryId, CancellationToken cancellationToken)
    {
        try
        {
            await _client.AnswerCallbackQuery(callbackQueryId: callbackQueryId, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // AnswerCallbackQuery failures are cosmetic — the client spinner times out on its own.
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled)]
    public async Task<TelegramTransportResult<bool>> SetMyCommandsAsync(
        IReadOnlyList<BotCommandSpec> commands,
        string? languageCode,
        CancellationToken cancellationToken)
    {
        try
        {
            var botCommands = commands
                .Select(c => new BotCommand(c.Name, c.Description))
                .ToArray();
            await _client.SetMyCommands(botCommands, languageCode: languageCode, cancellationToken: cancellationToken);
            return TelegramTransportResult<bool>.Ok(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failure<bool>(ex);
        }
    }

    public async Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
        long offset, int timeoutSeconds, CancellationToken cancellationToken)
    {
        var safeOffset = (int)Math.Clamp(offset, 0, int.MaxValue);
        var updates = await _client.GetUpdates(
            offset: safeOffset,
            timeout: timeoutSeconds,
            cancellationToken: cancellationToken);

        return updates.Select(MapUpdate).ToArray();
    }

    private static TelegramUpdate MapUpdate(Update update)
    {
        long? chatIdRaw = update.Message?.Chat.Id
            ?? update.CallbackQuery?.Message?.Chat.Id
            ?? update.CallbackQuery?.From.Id;
        var chatId = chatIdRaw is { } raw && TelegramChatId.TryFrom(PlainLong.From(raw), out var cid) ? cid : (TelegramChatId?)null;

        var command = update.Message?.Text?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (command is { Length: > 0 } && !command.StartsWith('/'))
        {
            command = null;
        }

        var callbackWire = update.CallbackQuery?.Data;
        var callbackData = callbackWire is not null
            && TelegramCallbackData.TryFrom(PlainString.From(callbackWire), out var cd) ? cd : (TelegramCallbackData?)null;
        var messageIdRaw = update.Message?.MessageId ?? update.CallbackQuery?.Message?.MessageId;
        var messageId = messageIdRaw is { } mid
            && TelegramMessageId.TryFrom(PlainInt.From(mid), out var midBrand) ? midBrand : (TelegramMessageId?)null;

        return new TelegramUpdate(
            UpdateId: update.Id,
            ChatId: chatId,
            DisplayName: update.Message?.From?.FirstName ?? update.CallbackQuery?.From.FirstName,
            Command: command,
            CallbackData: callbackData,
            Text: update.Message?.Text,
            CallbackQueryId: update.CallbackQuery?.Id,
            MessageId: messageId);
    }

    private static InlineKeyboardMarkup? ToMarkup(
        IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? keyboard)
    {
        if (keyboard is null || keyboard.Count == 0)
        {
            return null;
        }

        var rows = keyboard
            .Select(row => row
                .Select(cell => InlineKeyboardButton.WithCallbackData(cell.Label, cell.CallbackData.ToString()))
                .ToArray())
            .ToArray();
        return new InlineKeyboardMarkup(rows);
    }

    private static InlineKeyboardMarkup? ToMarkup(
        IReadOnlyList<IReadOnlyList<InlineButtonCell>>? keyboard)
    {
        if (keyboard is null || keyboard.Count == 0)
        {
            return null;
        }

        var rows = keyboard
            .Select(row => row
                .Select(cell => cell.Url is { } url
                    ? InlineKeyboardButton.WithUrl(cell.Label.Value, url.Primitive.Value)
                    : InlineKeyboardButton.WithCallbackData(cell.Label.Value, cell.CallbackData!.Value.ToString()))
                .ToArray())
            .Where(row => row.Length > 0)
            .ToArray();
        return rows.Length == 0 ? null : new InlineKeyboardMarkup(rows);
    }

    private static TelegramTransportResult<T> Failure<T>(Exception exception)
    {
        if (exception is ApiRequestException api)
        {
            if (api.ErrorCode == 429)
            {
                return TelegramTransportResult<T>.Fail(
                    TelegramErrors.TelegramRateLimited(api),
                    RetryAfterSeconds(api));
            }

            if (api.ErrorCode == 403)
            {
                return TelegramTransportResult<T>.Fail(TelegramErrors.TelegramBlocked(api));
            }
        }

        return TelegramTransportResult<T>.Fail(TelegramErrors.TransportTransient(exception));
    }

    private static int? RetryAfterSeconds(ApiRequestException api) => api.Parameters?.RetryAfter;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
