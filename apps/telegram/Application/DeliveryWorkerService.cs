using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Drains due ledger rows: claims a batch, renders each card via
/// <see cref="TelegramMessageFormatter"/>, sends through the transport, and records
/// sent / retryable / permanent outcomes with Retry-After-aware backoff. Honors the
/// global 30 msg/s ceiling and 1 msg/s per-chat floor from
/// <see cref="DeliverySchedulerPolicy"/>.
/// </summary>
public sealed class DeliveryWorkerService(
    IDeliveryLedgerRepository ledger,
    ITelegramTransport transport,
    TelegramOptions options)
{
    public async Task<int> DispatchDueAsync(CancellationToken cancellationToken)
    {
        var rows = await ledger.ClaimDueAsync(options.DeliveryBatchSize, cancellationToken);
        var sent = 0;
        var globalInterval = TimeSpan.FromSeconds(1.0 / DeliverySchedulerPolicy.GlobalMessagesPerSecond);
        var lastSend = DateTimeOffset.MinValue;

        foreach (var row in rows)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            // Global rate ceiling.
            var wait = lastSend + globalInterval - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, cancellationToken);
            }

            var copy = BuiltInTelegramCopyPacks.Resolve(row.LanguageTag);
            var html = TelegramMessageFormatter.Format(
                row.Project, TelegramMessageProfile.StandardCard, copy, row.LanguageTag,
                row.FieldSupport);

            var result = await transport.SendMessageAsync(row.ChatId, html, keyboard: null, cancellationToken);
            lastSend = DateTimeOffset.UtcNow;

            if (result.Success)
            {
                await ledger.MarkSentAsync(row.ChatId, row.SourceId, row.SiteProjectId,
                    result.Value, cancellationToken);
                sent++;
                continue;
            }

            var error = result.Error;
            if (error?.Code.Value == "TG-003") // user blocked the bot
            {
                await ledger.MarkPermanentAsync(row.ChatId, row.SourceId, row.SiteProjectId,
                    row.AttemptCount + 1, error.Code.Value, cancellationToken);
            }
            else if (row.AttemptCount + 1 >= DeliverySchedulerPolicy.MaxAttempts)
            {
                await ledger.MarkPermanentAsync(row.ChatId, row.SourceId, row.SiteProjectId,
                    row.AttemptCount + 1, error?.Code.Value, cancellationToken);
            }
            else
            {
                var nextRetry = DeliverySchedulerPolicy.NextRetryAt(
                    DateTimeOffset.UtcNow, row.AttemptCount + 1, result.RetryAfterSeconds);
                await ledger.MarkRetryableAsync(row.ChatId, row.SourceId, row.SiteProjectId,
                    row.AttemptCount + 1, nextRetry, error?.Code.Value, cancellationToken);
            }
        }

        return sent;
    }
}
