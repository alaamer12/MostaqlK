using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using MostaqlK.Core;
using MostaqlK.Core.FlowControl;
using MostaqlK.Services.FlowControl;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Localization;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Telegram.Application.Adapters;

/// <summary>
/// Stage-1 work item representing one claimed delivery ledger row awaiting Telegram send.
/// </summary>
public sealed record DeliveryJob(DeliveryRow Row, UtcInstant EnqueuedAtUtc);

/// <summary>
/// Stage-2 outcome returned by <see cref="TelegramSendStageExecutor"/> after Bot API send.
/// </summary>
public sealed record SendReceipt(
    TelegramTransportResult<TelegramMessageId> TransportResult,
    UtcInstant CompletedAtUtc);

/// <summary>
/// Stage-4 durable ledger commit outcome returned by <see cref="TelegramLedgerCommitSinkAdapter"/>.
/// </summary>
public sealed record LedgerReceipt(
    PlainBool Sent,
    PlainBool Blocked,
    PlainBool Permanent);

/// <summary>
/// Bounded LRU per-chat send timestamp tracker enforcing the 1 msg/s Telegram courtesy floor
/// without unbounded memory growth (<c>ADR-0024</c> RC-9, default cap <c>10_000</c>).
/// </summary>
public sealed class TelegramChatPaceTracker
{
    /// <summary>Default maximum distinct chats retained in memory.</summary>
    public const int DefaultMaxTrackedChats = 10_000;

    private readonly int _maxCapacity;
    private readonly Lock _gate = new();
    private readonly Dictionary<TelegramChatId, LinkedListNode<ChatEntry>> _index;
    private readonly LinkedList<ChatEntry> _lru = new();

    public TelegramChatPaceTracker(PositiveInt? maxCapacity = null)
    {
        var resolved = maxCapacity?.Value ?? DefaultMaxTrackedChats;
        _maxCapacity = resolved;
        _index = new Dictionary<TelegramChatId, LinkedListNode<ChatEntry>>(Math.Min(resolved, 1024));
    }

    /// <summary>Current number of tracked chat entries (always &lt;= capacity).</summary>
    public NonNegativeInt Count
    {
        get
        {
            lock (_gate)
            {
                return NonNegativeInt.From(PlainInt.From(_index.Count));
            }
        }
    }

    /// <summary>Returns the earliest instant this chat may receive another message.</summary>
    public UtcInstant EarliestNextSend(TelegramChatId chatId)
    {
        lock (_gate)
        {
            if (!_index.TryGetValue(chatId, out var node))
            {
                return UtcInstant.From(DateTimeOffset.MinValue);
            }

            return DeliverySchedulerPolicy.EarliestPerChatSend(node.Value.SentAtUtc);
        }
    }

    /// <summary>Records a send for <paramref name="chatId"/>, promoting it to MRU and evicting LRU if over cap.</summary>
    public void RecordSend(TelegramChatId chatId, UtcInstant sentAtUtc)
    {
        lock (_gate)
        {
            if (_index.TryGetValue(chatId, out var existing))
            {
                existing.Value = new ChatEntry(
                    chatId,
                    sentAtUtc.Value > existing.Value.SentAtUtc.Value ? sentAtUtc : existing.Value.SentAtUtc);
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                return;
            }

            var node = _lru.AddFirst(new ChatEntry(chatId, sentAtUtc));
            _index[chatId] = node;

            while (_index.Count > _maxCapacity && _lru.Last is { } oldest)
            {
                _lru.RemoveLast();
                _index.Remove(oldest.Value.ChatId);
            }
        }
    }

    private readonly record struct ChatEntry(TelegramChatId ChatId, UtcInstant SentAtUtc);
}

/// <summary>
/// Stage-1 <see cref="IWorkFrontierSource{TKey, TWork}"/> adapter over a claimed batch of
/// Telegram delivery rows. Coordinates per-chat 1 msg/s courtesy pacing via bounded LRU
/// <see cref="TelegramChatPaceTracker"/> and global 30 msg/s pacing via persistent
/// <see cref="GcraValve"/> so paced chats never head-of-line block ready chats.
/// </summary>
public sealed class TelegramDeliveryFrontierAdapter : IWorkFrontierSource<TelegramChatId, DeliveryJob>
{
    private static readonly ConcurrencyPermitCount PerChatMaxInFlight = ConcurrencyPermitCount.From(PlainInt.From(1));

    private readonly GcraValve _globalValve;
    private readonly TelegramChatPaceTracker _chatPace;
    private readonly TimeProvider _time;
    private readonly Lock _queueGate = new();
    private readonly Dictionary<TelegramChatId, Queue<DeliveryJob>> _queues = new();
    private readonly SemaphoreSlim _stateChanged = new(0, 1);
    private int _remainingQueued;
    private Exception? _fatalException;

    public TelegramDeliveryFrontierAdapter(
        IReadOnlyList<DeliveryRow> rows,
        GcraValve globalValve,
        TelegramChatPaceTracker chatPace,
        TimeProvider timeProvider)
    {
        _globalValve = globalValve ?? throw new ArgumentNullException(nameof(globalValve));
        _chatPace = chatPace ?? throw new ArgumentNullException(nameof(chatPace));
        _time = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

        var nowUtc = UtcInstant.From(_time.GetUtcNow());
        foreach (var row in rows)
        {
            if (!_queues.TryGetValue(row.ChatId, out var queue))
            {
                queue = new Queue<DeliveryJob>();
                _queues[row.ChatId] = queue;
            }

            queue.Enqueue(new DeliveryJob(row, nowUtc));
            _remainingQueued++;
        }
    }

    /// <summary>Distinct chat tributaries present in this delivery batch.</summary>
    public IReadOnlyCollection<TelegramChatId> ChatIds
    {
        get
        {
            lock (_queueGate)
            {
                return [.. _queues.Keys];
            }
        }
    }

    /// <summary>True while at least one job remains queued for dispatch.</summary>
    public PlainBool HasPendingWork
    {
        get
        {
            lock (_queueGate)
            {
                return PlainBool.From(_remainingQueued > 0);
            }
        }
    }

    /// <summary>Signals the dispatch driver that an in-flight item completed or failed.</summary>
    public void NotifyStateChanged()
    {
        if (_stateChanged.CurrentCount == 0)
        {
            try
            {
                _stateChanged.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already signaled — coalesced wakeup.
            }
        }
    }

    /// <summary>Captures the first fatal transport exception to rethrow after draining the batch.</summary>
    public void RecordFatalException(Exception exception)
    {
        Interlocked.CompareExchange(ref _fatalException, exception, null);
        NotifyStateChanged();
    }

    /// <summary>Returns the captured fatal exception, if any.</summary>
    public Exception? FatalException => Volatile.Read(ref _fatalException);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<TributaryReadiness<TelegramChatId>>> PeekReadyTributariesAsync(
        UtcInstant nowUtc, CancellationToken ct)
    {
        var globalReady = _globalValve.PeekNextReadyAtUtc(nowUtc);
        var entries = new List<TributaryReadiness<TelegramChatId>>();

        lock (_queueGate)
        {
            foreach (var (chatId, queue) in _queues)
            {
                var hasWork = queue.Count > 0;
                var chatReady = hasWork ? _chatPace.EarliestNextSend(chatId) : UtcInstant.From(DateTimeOffset.MaxValue);
                var nextReady = chatReady.Value > globalReady.Value ? chatReady : globalReady;

                entries.Add(new TributaryReadiness<TelegramChatId>(
                    chatId,
                    PlainBool.From(hasWork),
                    PlainBool.From(hasWork),
                    nextReady,
                    PerChatMaxInFlight,
                    WorkLane.Discovery));
            }
        }

        return ValueTask.FromResult<IReadOnlyList<TributaryReadiness<TelegramChatId>>>(entries);
    }

    /// <inheritdoc />
    public ValueTask<DeliveryJob?> TryClaimNextAsync(
        TelegramChatId key, WorkLane lane, UtcInstant nowUtc, CancellationToken ct)
    {
        if (_fatalException is not null)
        {
            return ValueTask.FromResult<DeliveryJob?>(null);
        }

        lock (_queueGate)
        {
            if (!_queues.TryGetValue(key, out var queue) || queue.Count == 0)
            {
                return ValueTask.FromResult<DeliveryJob?>(null);
            }

            if (_chatPace.EarliestNextSend(key).Value > nowUtc.Value)
            {
                return ValueTask.FromResult<DeliveryJob?>(null);
            }

            var verdict = _globalValve.TryAcquire(nowUtc, PositiveInt.From(PlainInt.From(1)));
            if (verdict is not ValveVerdict.Granted)
            {
                return ValueTask.FromResult<DeliveryJob?>(null);
            }

            var job = queue.Dequeue();
            _remainingQueued--;
            _chatPace.RecordSend(key, nowUtc);
            return ValueTask.FromResult<DeliveryJob?>(job);
        }
    }

    /// <inheritdoc />
    public ValueTask<UtcInstant?> GetNextDueWorkAtUtcAsync(CancellationToken ct) =>
        ValueTask.FromResult(PeekEarliestWakeUtc(UtcInstant.From(_time.GetUtcNow())));

    /// <inheritdoc />
    public ValueTask ReleaseOrDeferAsync(
        DeliveryJob work, UtcInstant retryAtUtc, FlowReasonCode reason, CancellationToken ct)
    {
        NotifyStateChanged();
        return ValueTask.CompletedTask;
    }

    /// <summary>Computes the earliest instant at which any queued chat can be dispatched next.</summary>
    public UtcInstant? PeekEarliestWakeUtc(UtcInstant nowUtc)
    {
        var globalReady = _globalValve.PeekNextReadyAtUtc(nowUtc);
        UtcInstant? earliest = null;

        lock (_queueGate)
        {
            foreach (var (chatId, queue) in _queues)
            {
                if (queue.Count == 0)
                {
                    continue;
                }

                var chatReady = _chatPace.EarliestNextSend(chatId);
                var candidate = chatReady.Value > globalReady.Value ? chatReady : globalReady;
                if (earliest is null || candidate.Value < earliest.Value.Value)
                {
                    earliest = candidate;
                }
            }
        }

        return earliest;
    }

    /// <summary>Waits until either an in-flight completion signals or <paramref name="maxDelay"/> elapses.</summary>
    public async Task WaitForWakeOrCompletionAsync(TimeSpan maxDelay, CancellationToken cancellationToken)
    {
        var bounded = maxDelay <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(1) : maxDelay;
        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var signalTask = _stateChanged.WaitAsync(waitCts.Token);
        var delayTask = Task.Delay(bounded, _time, waitCts.Token);
        try
        {
            await Task.WhenAny(signalTask, delayTask).ConfigureAwait(false);
        }
        finally
        {
            await waitCts.CancelAsync().ConfigureAwait(false);
            try
            {
                await Task.WhenAll(signalTask, delayTask).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when the losing waiter or caller cancels.
            }
        }
    }

    /// <summary>Rethrows the captured fatal exception preserving its original stack trace.</summary>
    public void ThrowIfFatal()
    {
        if (FatalException is { } ex)
        {
            ExceptionDispatchInfo.Capture(ex).Throw();
        }
    }
}

/// <summary>
/// Stage-2/3 <see cref="IWorkStageExecutor{TWork, TFetchResult}"/> adapter rendering each project
/// alert card via <see cref="TelegramMessageFormatter"/> and sending over <see cref="ITelegramTransport"/>.
/// </summary>
public sealed class TelegramSendStageExecutor(
    ITelegramTransport transport,
    IFieldSupportResolver fieldSupport,
    TelegramChatPaceTracker chatPace,
    TelegramDeliveryFrontierAdapter frontier,
    TimeProvider timeProvider)
    : IWorkStageExecutor<DeliveryJob, SendReceipt>
{
    private readonly ConcurrentDictionary<SourceId, IReadOnlyDictionary<TelegramProjectField, FieldSupport>> _supportCache = new();

    /// <inheritdoc />
    public async ValueTask<Result<StageExecutionOutcome<SendReceipt>>> ExecuteAsync(
        DeliveryJob work, FlowPermitLease permit, CancellationToken ct)
    {
        var startTimestamp = timeProvider.GetTimestamp();
        var row = work.Row;

        var support = _supportCache.GetOrAdd(row.Project.SourceId, fieldSupport.ForSource);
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

        TelegramTransportResult<TelegramMessageId> sendResult;
        try
        {
            sendResult = await transport
                .SendMessageWithButtonsAsync(row.ChatId, html.Value, buttons, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            frontier.RecordFatalException(ex);
            throw;
        }

        var completedAt = UtcInstant.From(timeProvider.GetUtcNow());
        chatPace.RecordSend(row.ChatId, completedAt);

        var latencyMs = NonNegativeLong.From(
            PlainLong.From(Math.Max(0L, (long)timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds)));
        var signal = sendResult.Success
            ? TransportSignalKind.Clean
            : TelegramErrors.IsBlocked(sendResult.Error).Value
                ? TransportSignalKind.ClientError4xx
                : sendResult.RetryAfterSeconds is > 0
                    ? TransportSignalKind.RateLimited429
                    : TransportSignalKind.TransientNetwork;

        UtcInstant? retryAfterUtc = sendResult.RetryAfterSeconds is > 0
            ? UtcInstant.From(completedAt.Value.AddSeconds(
                Math.Min(sendResult.RetryAfterSeconds.Value, DeliverySchedulerPolicy.MaxHonoredRetryAfterSeconds)))
            : null;

        return Result<StageExecutionOutcome<SendReceipt>>.Ok(
            new StageExecutionOutcome<SendReceipt>(
                new SendReceipt(sendResult, completedAt),
                latencyMs,
                signal,
                retryAfterUtc,
                EnqueuedAtUtc: work.EnqueuedAtUtc,
                Lane: WorkLane.Discovery));
    }
}

/// <summary>
/// Stage-4 <see cref="IWorkCommitSink{TWork, TFetchResult, TCommitResult}"/> adapter recording
/// sent / blocked-403 / permanent / retryable outcomes against <see cref="IDeliveryLedgerRepository"/>.
/// </summary>
public sealed class TelegramLedgerCommitSinkAdapter(
    IDeliveryLedgerRepository ledger,
    ISubscriberRepository? subscribers,
    TelegramDeliveryFrontierAdapter frontier,
    TimeProvider timeProvider)
    : IWorkCommitSink<DeliveryJob, SendReceipt, LedgerReceipt>
{
    private int _sentCount;

    /// <summary>Total messages successfully marked sent by this sink.</summary>
    public NonNegativeInt SentCount => NonNegativeInt.From(PlainInt.From(Volatile.Read(ref _sentCount)));

    /// <inheritdoc />
    public async ValueTask<Result<LedgerReceipt>> EnqueueCommitAsync(
        DeliveryJob work, SendReceipt result, CreditToken credit, CancellationToken ct)
    {
        var row = work.Row;
        var transportResult = result.TransportResult;

        try
        {
            if (transportResult.Success)
            {
                await ledger
                    .MarkSentAsync(row.ChatId, row.SourceId, row.SiteProjectId, transportResult.Value, ct)
                    .ConfigureAwait(false);
                Interlocked.Increment(ref _sentCount);
                return Result<LedgerReceipt>.Ok(new LedgerReceipt(PlainBool.True, PlainBool.False, PlainBool.False));
            }

            var error = transportResult.Error;
            var attempts = row.AttemptCount;
            if (TelegramErrors.IsBlocked(error).Value)
            {
                if (subscribers is not null)
                {
                    await subscribers.MarkBlockedAsync(row.ChatId, ct).ConfigureAwait(false);
                }

                await ledger
                    .MarkPermanentAsync(row.ChatId, row.SourceId, row.SiteProjectId, attempts, error?.Code.Value, ct)
                    .ConfigureAwait(false);
                return Result<LedgerReceipt>.Ok(new LedgerReceipt(PlainBool.False, PlainBool.True, PlainBool.True));
            }

            if (attempts >= DeliverySchedulerPolicy.MaxAttempts)
            {
                await ledger
                    .MarkPermanentAsync(row.ChatId, row.SourceId, row.SiteProjectId, attempts, error?.Code.Value, ct)
                    .ConfigureAwait(false);
                return Result<LedgerReceipt>.Ok(new LedgerReceipt(PlainBool.False, PlainBool.False, PlainBool.True));
            }

            var retryAfter = transportResult.RetryAfterSeconds is > 0
                ? PositiveInt.From(PlainInt.From(transportResult.RetryAfterSeconds.Value))
                : (PositiveInt?)null;
            var nextRetry = DeliverySchedulerPolicy.NextRetryAt(
                UtcInstant.From(timeProvider.GetUtcNow()),
                NonNegativeInt.From(PlainInt.From(Math.Max(0, attempts))),
                retryAfter).Value;
            await ledger
                .MarkRetryableAsync(row.ChatId, row.SourceId, row.SiteProjectId, attempts, nextRetry, error?.Code.Value, ct)
                .ConfigureAwait(false);
            return Result<LedgerReceipt>.Ok(new LedgerReceipt(PlainBool.False, PlainBool.False, PlainBool.False));
        }
        finally
        {
            frontier.NotifyStateChanged();
        }
    }
}
