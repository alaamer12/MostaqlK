using System.Collections.Concurrent;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.FeatureFlags;
using MostaqlK.Telegram.Localization;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Drains due ledger rows: claims a batch, resolves /fc field support per source via
/// <see cref="IFieldSupportResolver"/>, renders each card via
/// <see cref="TelegramMessageFormatter"/> with an inline URL button, sends through the
/// transport honoring global (30 msg/s) and per-chat (1 msg/s) pacing, marks blocked
/// subscribers on Telegram 403 Forbidden, and records sent / retryable / permanent outcomes.
/// </summary>
public sealed class DeliveryWorkerService(
    IDeliveryLedgerRepository ledger,
    ITelegramTransport transport,
    IFieldSupportResolver fieldSupport,
    TelegramOptions options,
    ITelegramFeatureFacade flags,
    TimeProvider? timeProvider = null,
    ISubscriberRepository? subscribers = null)
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<TelegramChatId, DateTimeOffset> _lastPerChatSend = new();

    public async Task<NonNegativeInt> DispatchDueAsync(CancellationToken cancellationToken)
    {
        if (!flags.IsDeliveryEnabled.Value)
        {
            return NonNegativeInt.Zero;
        }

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

            // Global rate ceiling (30 msg/s).
            var globalWait = lastSend + globalInterval - _time.GetUtcNow();
            if (globalWait > TimeSpan.Zero)
            {
                await Task.Delay(globalWait, _time, cancellationToken);
            }

            // Per-chat courtesy floor (1 msg/s) within the active batch too.
            if (_lastPerChatSend.TryGetValue(row.ChatId, out var lastChatSend))
            {
                var earliest = DeliverySchedulerPolicy.EarliestPerChatSend(UtcInstant.From(lastChatSend)).Value;
                var chatWait = earliest - _time.GetUtcNow();
                if (chatWait > TimeSpan.Zero)
                {
                    await Task.Delay(chatWait, _time, cancellationToken);
                }
            }

            if (!supportCache.TryGetValue(row.Project.SourceId, out var support))
            {
                support = fieldSupport.ForSource(row.Project.SourceId);
                supportCache[row.Project.SourceId] = support;
            }

            var copy = BuiltInTelegramCopyPacks.Resolve(row.LanguageTag);
            var sourceName = row.Project.SourceDisplayName
                ?? fieldSupport.SourceDisplayName(row.Project.SourceId, row.LanguageTag);
            var html = TelegramMessageFormatter.Format(
                row.Project, TelegramMessageProfile.StandardCard, copy, row.LanguageTag, support, sourceName);

            IReadOnlyList<IReadOnlyList<InlineButtonCell>>? buttons = null;
            if (ProjectUrl.TryFrom(row.Project.Url.AsPlain(), out var projectUrl))
            {
                var buttonLabel = NonEmptyString.From(PlainString.From(copy.OpenProject(row.LanguageTag)));
                buttons = [[InlineButtonCell.Link(buttonLabel, projectUrl)]];
            }

            var result = await transport.SendMessageWithButtonsAsync(
                row.ChatId, html.Value, buttons, cancellationToken);
            var sentNow = _time.GetUtcNow();
            lastSend = sentNow;
            _lastPerChatSend[row.ChatId] = sentNow;

            if (result.Success)
            {
                await ledger.MarkSentAsync(row.ChatId, row.SourceId, row.SiteProjectId,
                    result.Value, cancellationToken);
                sent++;
                continue;
            }

            var error = result.Error;
            var attempts = row.AttemptCount;
            if (TelegramErrors.IsBlocked(error).Value) // TG-003: user blocked the bot (403 Forbidden)
            {
                if (subscribers is not null)
                {
                    await subscribers.MarkBlockedAsync(row.ChatId, cancellationToken);
                }

                await ledger.MarkPermanentAsync(row.ChatId, row.SourceId, row.SiteProjectId,
                    attempts, error?.Code.Value, cancellationToken);
            }
            else if (attempts >= DeliverySchedulerPolicy.MaxAttempts)
            {
                await ledger.MarkPermanentAsync(row.ChatId, row.SourceId, row.SiteProjectId,
                    attempts, error?.Code.Value, cancellationToken);
            }
            else
            {
                var retryAfter = result.RetryAfterSeconds is > 0
                    ? PositiveInt.From(PlainInt.From(result.RetryAfterSeconds.Value))
                    : (PositiveInt?)null;
                var nextRetry = DeliverySchedulerPolicy.NextRetryAt(
                    UtcInstant.From(_time.GetUtcNow()),
                    NonNegativeInt.From(PlainInt.From(Math.Max(0, attempts))),
                    retryAfter).Value;
                await ledger.MarkRetryableAsync(row.ChatId, row.SourceId, row.SiteProjectId,
                    attempts, nextRetry, error?.Code.Value, cancellationToken);
            }
        }

        return NonNegativeInt.From(PlainInt.From(sent));
    }
}
