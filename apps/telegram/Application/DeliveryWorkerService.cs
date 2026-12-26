using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.FeatureFlags;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Drains due ledger rows: claims a batch, resolves /fc field support per source via
/// <see cref="IFieldSupportResolver"/>, renders each card via
/// <see cref="TelegramMessageFormatter"/>, sends through the transport, and records
/// sent / retryable / permanent outcomes with Retry-After-aware backoff. Honors the
/// global 30 msg/s ceiling and 1 msg/s per-chat floor from
/// <see cref="DeliverySchedulerPolicy"/>.
/// </summary>
public sealed class DeliveryWorkerService(
    IDeliveryLedgerRepository ledger,
    ITelegramTransport transport,
    IFieldSupportResolver fieldSupport,
    TelegramOptions options,
    ITelegramFeatureFacade flags,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public async Task<int> DispatchDueAsync(CancellationToken cancellationToken)
    {
        // telegram.bot_delivery OFF: zero sends; sync + ledger continue and the
        // backlog drains on re-enable (flag evaluated once per cycle — /ff chokepoint).
        if (!flags.IsDeliveryEnabled.Value)
        {
            return 0;
        }

        // Refresh the remote /fc capability snapshot (TTL-guarded inside the resolver).
        await fieldSupport.RefreshAsync(cancellationToken);

        var rows = await ledger.ClaimDueAsync(options.DeliveryBatchSize, cancellationToken);
        var sent = 0;
        var globalInterval = TimeSpan.FromSeconds(1.0 / DeliverySchedulerPolicy.GlobalMessagesPerSecond);
        var lastSend = DateTimeOffset.MinValue;
        var supportCache = new Dictionary<SourceId, IReadOnlyDictionary<TelegramProjectField, FieldSupport>>();

        foreach (var row in rows)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            // Global rate ceiling.
            var wait = lastSend + globalInterval - _time.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, cancellationToken);
            }

            if (!supportCache.TryGetValue(row.Project.SourceId, out var support))
            {
                support = fieldSupport.ForSource(row.Project.SourceId);
                supportCache[row.Project.SourceId] = support;
            }

            var copy = BuiltInTelegramCopyPacks.Resolve(row.LanguageTag);
            var html = TelegramMessageFormatter.Format(
                row.Project, TelegramMessageProfile.StandardCard, copy, row.LanguageTag, support);

            var result = await transport.SendMessageAsync(row.ChatId, html, keyboard: null, cancellationToken);
            lastSend = _time.GetUtcNow();

            if (result.Success)
            {
                await ledger.MarkSentAsync(row.ChatId, row.SourceId, row.SiteProjectId,
                    result.Value, cancellationToken);
                sent++;
                continue;
            }

            var error = result.Error;
            if (TelegramErrors.IsBlocked(error)) // TG-003: user blocked the bot
            {
                await ledger.MarkPermanentAsync(row.ChatId, row.SourceId, row.SiteProjectId,
                    row.AttemptCount + 1, error?.Code.Value, cancellationToken);
            }
            else if (row.AttemptCount + 1 >= DeliverySchedulerPolicy.MaxAttempts)
            {
                await ledger.MarkPermanentAsync(row.ChatId, row.SourceId, row.SiteProjectId,
                    row.AttemptCount + 1, error?.Code.Value, cancellationToken);
            }
            else
            {
                var nextRetry = DeliverySchedulerPolicy.NextRetryAt(
                    _time.GetUtcNow(), row.AttemptCount + 1, result.RetryAfterSeconds);
                await ledger.MarkRetryableAsync(row.ChatId, row.SourceId, row.SiteProjectId,
                    row.AttemptCount + 1, nextRetry, error?.Code.Value, cancellationToken);
            }
        }

        return sent;
    }
}
