using MostaqlK.Core.FlowControl;
using MostaqlK.Services.FlowControl;
using MostaqlK.Telegram.Application.Adapters;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.FeatureFlags;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Drains due ledger rows through the unified <see cref="FlowExecutionKernel{TKey, TWork, TFetchResult, TCommitResult}"/>:
/// enforces a persistent global 30 msg/s <see cref="GcraValve"/> (burst <c>3</c>) and a per-chat
/// 1 msg/s courtesy floor via bounded LRU (<c>10_000</c>) <see cref="TelegramChatPaceTracker"/>,
/// eliminating head-of-line blocking across chats and burst resets across batches.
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
    /// <summary>Global GCRA burst allowance across consecutive sends.</summary>
    public const int GlobalBurstAllowance = 3;

    private static readonly ConcurrencyPermitCount PerChatMaxInFlight = ConcurrencyPermitCount.From(PlainInt.From(1));
    private static readonly FlowCreditCount PerChatExclusiveCredit = FlowCreditCount.One;
    private static readonly TributaryWeight DefaultChatWeight = TributaryWeight.Default;

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly GcraValve _globalValve = new(
        NonNegativeDouble.From(PlainDouble.From(DeliverySchedulerPolicy.GlobalMessagesPerSecond * 60.0)),
        SpacingMilliseconds.Zero,
        PositiveInt.From(PlainInt.From(GlobalBurstAllowance)));
    private readonly TelegramChatPaceTracker _chatPace = new(PositiveInt.From(PlainInt.From(TelegramChatPaceTracker.DefaultMaxTrackedChats)));
    private readonly GcHostResourcePressureProvider _pressureProbe = new();

    /// <summary>Persistent global 30 msg/s GCRA valve shared across dispatch batches.</summary>
    public GcraValve GlobalValve => _globalValve;

    /// <summary>Persistent bounded-LRU per-chat 1 msg/s pacing tracker.</summary>
    public TelegramChatPaceTracker ChatPaceTracker => _chatPace;

    public async Task<NonNegativeInt> DispatchDueAsync(CancellationToken cancellationToken)
    {
        if (!flags.IsDeliveryEnabled.Value)
        {
            return NonNegativeInt.Zero;
        }

        await fieldSupport.RefreshAsync(cancellationToken).ConfigureAwait(false);

        var rows = await ledger.ClaimDueAsync(options.DeliveryBatchSize, cancellationToken).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return NonNegativeInt.Zero;
        }

        var frontier = new TelegramDeliveryFrontierAdapter(rows, _globalValve, _chatPace, _time);
        var chatIds = frontier.ChatIds;

        var scheduler = new FrontierScheduler<TelegramChatId>();
        var credits = new HtbCreditPool<TelegramChatId>(
            FlowCreditCount.From(PlainInt.From(Math.Max(1, chatIds.Count))));
        foreach (var chatId in chatIds)
        {
            scheduler.RegisterTributary(chatId, DefaultChatWeight, PerChatMaxInFlight);
            credits.RegisterTributary(chatId, PerChatExclusiveCredit, PerChatExclusiveCredit);
        }

        var executor = new TelegramSendStageExecutor(transport, fieldSupport, _chatPace, frontier, _time);
        var sink = new TelegramLedgerCommitSinkAdapter(ledger, subscribers, frontier, _time);
        var kernelOptions = FlowExecutionKernelOptions.Default(
            PositiveInt.From(PlainInt.From(Math.Min(8, Math.Max(1, chatIds.Count)))));

        await using var kernel = new FlowExecutionKernel<TelegramChatId, DeliveryJob, SendReceipt, LedgerReceipt>(
            frontier,
            executor,
            sink,
            scheduler,
            credits,
            _pressureProbe,
            clock: _time,
            options: kernelOptions);

        while (frontier.HasPendingWork.Value && frontier.FatalException is null && !cancellationToken.IsCancellationRequested)
        {
            var pumped = await kernel.PumpOnceAsync(cancellationToken).ConfigureAwait(false);
            if (pumped.Value)
            {
                continue;
            }

            if (frontier.FatalException is not null)
            {
                break;
            }

            var nowUtc = UtcInstant.From(_time.GetUtcNow());
            var wakeAt = frontier.PeekEarliestWakeUtc(nowUtc);
            if (wakeAt is null)
            {
                break;
            }

            var waitDelay = wakeAt.Value.Value - nowUtc.Value;
            await frontier
                .WaitForWakeOrCompletionAsync(waitDelay > TimeSpan.Zero ? waitDelay : TimeSpan.FromMilliseconds(5), cancellationToken)
                .ConfigureAwait(false);
        }

        await kernel.StopAsync(cancellationToken).ConfigureAwait(false);
        frontier.ThrowIfFatal();

        return sink.SentCount;
    }
}
