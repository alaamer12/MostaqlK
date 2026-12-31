using MostaqlK.Core;
using MostaqlK.Core.FlowControl;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Services.FlowControl;

/// <summary>
/// Lightweight readiness peek for one tributary before claiming any durable DB lease
/// (Mercator/Heritrix + Oban Pro Lease-or-Yield invariant).
/// </summary>
public sealed record TributaryReadiness<TKey>(
    TKey Key,
    PlainBool IsEnabled,
    PlainBool HasDueWork,
    UtcInstant NextReadyAtUtc,
    ConcurrencyPermitCount MaxInFlight,
    WorkLane? PreferredLane = null)
    where TKey : notnull;

/// <summary>
/// Result returned by <see cref="IWorkStageExecutor{TWork, TFetchResult}.ExecuteAsync"/> carrying
/// latency, transport signal, and optional hard <c>Retry-After</c> floor for Loop A feedback.
/// </summary>
public sealed record StageExecutionOutcome<TFetchResult>(
    TFetchResult? Payload,
    NonNegativeLong LatencyMs,
    TransportSignalKind Signal,
    UtcInstant? RetryAfterUntilUtc = null,
    PlainBool ShouldDefer = default,
    UtcInstant? RetryAtUtc = null,
    UtcInstant? EnqueuedAtUtc = null,
    WorkLane Lane = WorkLane.Discovery);

/// <summary>
/// Stage-1 frontier port implemented by each host (Admin, Desktop/Mobile, Telegram).
/// </summary>
public interface IWorkFrontierSource<TKey, TWork>
    where TKey : notnull
{
    /// <summary>Peeks readiness metadata across tributaries without acquiring durable leases.</summary>
    public ValueTask<IReadOnlyList<TributaryReadiness<TKey>>> PeekReadyTributariesAsync(UtcInstant nowUtc, CancellationToken ct);

    /// <summary>
    /// Claims the next unit of work for <paramref name="key"/> and <paramref name="lane"/>.
    /// Invoked ONLY after Stage-1 has granted both a frontier slot and a Flink credit.
    /// </summary>
    public ValueTask<TWork?> TryClaimNextAsync(TKey key, WorkLane lane, UtcInstant nowUtc, CancellationToken ct);

    /// <summary>Returns the earliest due work timestamp for deterministic timed wakeup.</summary>
    public ValueTask<UtcInstant?> GetNextDueWorkAtUtcAsync(CancellationToken ct);

    /// <summary>Releases or defers a claimed item without sleeping inside a worker slot.</summary>
    public ValueTask ReleaseOrDeferAsync(TWork work, UtcInstant retryAtUtc, FlowReasonCode reason, CancellationToken ct);
}

/// <summary>
/// Stage-2/3 parallel execution port (network fetch/send + CPU parse/projection, zero DB locks).
/// </summary>
public interface IWorkStageExecutor<TWork, TFetchResult>
{
    /// <summary>Executes one admitted work item under the supplied <paramref name="permit"/>.</summary>
    public ValueTask<Result<StageExecutionOutcome<TFetchResult>>> ExecuteAsync(TWork work, FlowPermitLease permit, CancellationToken ct);
}

/// <summary>
/// Stage-4 serialized durable commit sink port. Credits are released strictly after completion.
/// </summary>
public interface IWorkCommitSink<TWork, TFetchResult, TCommitResult>
{
    /// <summary>Enqueues durable persistence and returns only after commit completes (or fails).</summary>
    public ValueTask<Result<TCommitResult>> EnqueueCommitAsync(TWork work, TFetchResult result, CreditToken credit, CancellationToken ct);
}

/// <summary>Execution tuning parameters for <see cref="FlowExecutionKernel{TKey, TWork, TFetchResult, TCommitResult}"/>.</summary>
public sealed record FlowExecutionKernelOptions(
    PositiveInt MaxParallelExecutions,
    TimeSpan IdleFallbackInterval,
    TimeSpan ShutdownDrainTimeout,
    TimeSpan HardPressureWakeInterval,
    Func<TributaryKeyInfo, SourceId>? SourceIdMapper = null)
{
    /// <summary>Creates default options for a given global in-flight I/O limit.</summary>
    public static FlowExecutionKernelOptions Default(PositiveInt? maxParallelExecutions = null) =>
        new(
            maxParallelExecutions ?? PositiveInt.From(PlainInt.From(8)),
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromSeconds(5));
}

/// <summary>Placeholder key context reserved for optional audit mapping.</summary>
public readonly record struct TributaryKeyInfo(PlainString KeyText);

/// <summary>
/// Host-agnostic unified 4-Stage SEDA execution kernel (<c>ADR-0024 §1.2</c>):
/// <list type="number">
/// <item>Stage 1 — Sequential in-memory admission (<see cref="FrontierScheduler{TKey}"/> + <see cref="HtbCreditPool{TKey}"/> + Loop B + Lease-or-Yield).</item>
/// <item>Stage 2 — Bounded parallel fetch / send I/O across tributaries.</item>
/// <item>Stage 3 — Parallel CPU-only parse / transform (delegated inside executor, zero DB locks).</item>
/// <item>Stage 4 — Serialized commit sink releasing Flink <see cref="CreditToken"/> strictly after commit.</item>
/// </list>
/// Supports clean warm-process restart (calling <see cref="StartAsync"/> / <see cref="StopAsync"/> repeatedly).
/// </summary>
public sealed class FlowExecutionKernel<TKey, TWork, TFetchResult, TCommitResult> : IAsyncDisposable
    where TKey : notnull
{
    private readonly IWorkFrontierSource<TKey, TWork> _frontierSource;
    private readonly IWorkStageExecutor<TWork, TFetchResult> _executor;
    private readonly IWorkCommitSink<TWork, TFetchResult, TCommitResult> _commitSink;
    private readonly FrontierScheduler<TKey> _scheduler;
    private readonly HtbCreditPool<TKey> _credits;
    private readonly IHostResourceProbePlugin _pressureProbe;
    private readonly CoDelQueueGuard _codel;
    private readonly TimeProvider _clock;
    private readonly FlowExecutionKernelOptions _options;
    private readonly Func<TKey, SourceId> _sourceIdResolver;
    private readonly Action<TKey, NonNegativeLong, TransportSignalKind, UtcInstant?>? _onOutcome;

    private readonly SemaphoreSlim _wakeSignal = new(0, 1);
    private readonly SemaphoreSlim _concurrencySlots;
    private readonly Lock _lifecycleLock = new();
    private readonly HashSet<Task> _inFlightTasks = [];

    private CancellationTokenSource? _runCts;
    private Task? _loopTask;
    private long _admissionCompleted;
    private long _admissionDeferred;
    private long _fetchCompleted;
    private long _fetchDeferred;
    private long _commitCompleted;
    private long _commitDeferred;
    private long _leaseSequence;
    private int _activeFetchWorkers;
    private int _activeCommitWorkers;
    private bool _disposed;

    /// <summary>Creates a new <see cref="FlowExecutionKernel{TKey, TWork, TFetchResult, TCommitResult}"/>.</summary>
    public FlowExecutionKernel(
        IWorkFrontierSource<TKey, TWork> frontierSource,
        IWorkStageExecutor<TWork, TFetchResult> executor,
        IWorkCommitSink<TWork, TFetchResult, TCommitResult> commitSink,
        FrontierScheduler<TKey> scheduler,
        HtbCreditPool<TKey> credits,
        IHostResourceProbePlugin pressureProbe,
        CoDelQueueGuard? codel = null,
        TimeProvider? clock = null,
        FlowExecutionKernelOptions? options = null,
        Func<TKey, SourceId>? sourceIdResolver = null,
        Action<TKey, NonNegativeLong, TransportSignalKind, UtcInstant?>? onOutcome = null)
    {
        _frontierSource = frontierSource ?? throw new ArgumentNullException(nameof(frontierSource));
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _commitSink = commitSink ?? throw new ArgumentNullException(nameof(commitSink));
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _credits = credits ?? throw new ArgumentNullException(nameof(credits));
        _pressureProbe = pressureProbe ?? throw new ArgumentNullException(nameof(pressureProbe));
        _codel = codel ?? new CoDelQueueGuard();
        _clock = clock ?? TimeProvider.System;
        _options = options ?? FlowExecutionKernelOptions.Default();
        _sourceIdResolver = sourceIdResolver ?? ResolveSourceIdFallback;
        _onOutcome = onOutcome;
        _concurrencySlots = new SemaphoreSlim(_options.MaxParallelExecutions.Value, _options.MaxParallelExecutions.Value);
    }

    /// <summary>Whether the Stage-1 dispatch loop is currently accepting new work.</summary>
    public PlainBool IsAcceptingWork
    {
        get
        {
            lock (_lifecycleLock)
            {
                return PlainBool.From(_runCts is { IsCancellationRequested: false });
            }
        }
    }

    /// <summary>Starts (or restarts) the kernel dispatch loop.</summary>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_lifecycleLock)
        {
            if (_loopTask is { IsCompleted: false })
            {
                return Task.CompletedTask;
            }

            _runCts?.Dispose();
            _runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = _runCts.Token;
            _loopTask = Task.Run(() => RunDispatchLoopAsync(token), CancellationToken.None);
        }

        return Task.CompletedTask;
    }

    /// <summary>Wakes the Stage-1 scheduler immediately (coalesced).</summary>
    public void SignalWorkAvailable()
    {
        if (_wakeSignal.CurrentCount == 0)
        {
            try
            {
                _wakeSignal.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already signaled — coalesced wakeup.
            }
        }
    }

    /// <summary>
    /// Stops admission cleanly and drains in-flight tasks up to <see cref="FlowExecutionKernelOptions.ShutdownDrainTimeout"/>.
    /// Does not dispose reusable signals so warm-process hosts can safely call <see cref="StartAsync"/> again.
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        CancellationTokenSource? cts;
        Task? loop;
        lock (_lifecycleLock)
        {
            cts = _runCts;
            loop = _loopTask;
            _runCts = null;
            _loopTask = null;
        }

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        if (loop is not null)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown.
            }
        }

        Task[] pending;
        lock (_lifecycleLock)
        {
            pending = [.. _inFlightTasks];
        }

        if (pending.Length > 0)
        {
            using var drainCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            drainCts.CancelAfter(_options.ShutdownDrainTimeout);
            try
            {
                await Task.WhenAll(pending).WaitAsync(drainCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Bounded drain timeout reached; durable leases recover via fencing tokens.
            }
        }

        cts?.Dispose();
    }

    /// <summary>Executes a single deterministic admission tick (useful for tests and bounded OS cycles).</summary>
    public async Task<PlainBool> PumpOnceAsync(CancellationToken cancellationToken = default)
    {
        var nowUtc = UtcInstant.From(_clock.GetUtcNow());
        var pressure = _pressureProbe.ReadSnapshot(nowUtc);
        if (pressure.Level == ResourcePressureLevel.Hard)
        {
            Interlocked.Increment(ref _admissionDeferred);
            return PlainBool.False;
        }

        var readiness = await _frontierSource.PeekReadyTributariesAsync(nowUtc, cancellationToken).ConfigureAwait(false);
        foreach (var entry in readiness)
        {
            _scheduler.UpdateReadiness(entry.Key, entry.IsEnabled, entry.HasDueWork, entry.NextReadyAtUtc, entry.MaxInFlight);
        }

        var verdict = _scheduler.SelectNext(nowUtc, pressure.Level);
        if (verdict is not DispatchVerdict<TKey>.Dispatch dispatch)
        {
            if (verdict is DispatchVerdict<TKey>.WaitUntil)
            {
                Interlocked.Increment(ref _admissionDeferred);
            }

            return PlainBool.False;
        }

        if (!_credits.TryAcquire(dispatch.Key, dispatch.CreditsReserved, pressure.Level, out var credit))
        {
            Interlocked.Increment(ref _admissionDeferred);
            return PlainBool.False;
        }

        TWork? work;
        try
        {
            work = await _frontierSource.TryClaimNextAsync(dispatch.Key, dispatch.Lane, nowUtc, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _credits.Release(dispatch.Key, credit);
            throw;
        }

        if (work is null)
        {
            _credits.Release(dispatch.Key, credit);
            Interlocked.Increment(ref _admissionDeferred);
            return PlainBool.False;
        }

        _scheduler.MarkDispatched(dispatch.Key);
        Interlocked.Increment(ref _admissionCompleted);

        var lease = new FlowPermitLease(
            FlowPermitLeaseId.From(PlainString.From($"lease-{Interlocked.Increment(ref _leaseSequence)}")),
            _sourceIdResolver(dispatch.Key),
            FlowStageId.FetchIo,
            dispatch.CreditsReserved);

        var task = ExecuteWorkLifecycleAsync(dispatch.Key, dispatch.Lane, work, lease, credit, cancellationToken);
        TrackTask(task);
        return PlainBool.True;
    }

    /// <summary>Returns a snapshot of per-stage SEDA execution counters.</summary>
    public IReadOnlyList<StageTelemetrySnapshot> GetStageTelemetry() =>
    [
        new StageTelemetrySnapshot(
            FlowStageId.Admission,
            NonNegativeInt.Zero,
            NonNegativeInt.From(PlainInt.From(IsAcceptingWork.Value ? 1 : 0)),
            NonNegativeLong.From(PlainLong.From(Interlocked.Read(ref _admissionCompleted))),
            NonNegativeLong.From(PlainLong.From(Interlocked.Read(ref _admissionDeferred)))),
        new StageTelemetrySnapshot(
            FlowStageId.FetchIo,
            NonNegativeInt.Zero,
            NonNegativeInt.From(PlainInt.From(Math.Max(0, Volatile.Read(ref _activeFetchWorkers)))),
            NonNegativeLong.From(PlainLong.From(Interlocked.Read(ref _fetchCompleted))),
            NonNegativeLong.From(PlainLong.From(Interlocked.Read(ref _fetchDeferred)))),
        new StageTelemetrySnapshot(
            FlowStageId.CommitSink,
            NonNegativeInt.Zero,
            NonNegativeInt.From(PlainInt.From(Math.Max(0, Volatile.Read(ref _activeCommitWorkers)))),
            NonNegativeLong.From(PlainLong.From(Interlocked.Read(ref _commitCompleted))),
            NonNegativeLong.From(PlainLong.From(Interlocked.Read(ref _commitDeferred)))),
    ];

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _wakeSignal.Dispose();
        _concurrencySlots.Dispose();
    }

    private async Task RunDispatchLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _concurrencySlots.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            var dispatched = false;
            try
            {
                var nowUtc = UtcInstant.From(_clock.GetUtcNow());
                var pressure = _pressureProbe.ReadSnapshot(nowUtc);
                if (pressure.Level == ResourcePressureLevel.Hard)
                {
                    _concurrencySlots.Release();
                    Interlocked.Increment(ref _admissionDeferred);
                    await WaitUntilNextWakeAsync(_options.HardPressureWakeInterval, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var readiness = await _frontierSource.PeekReadyTributariesAsync(nowUtc, cancellationToken).ConfigureAwait(false);
                foreach (var entry in readiness)
                {
                    _scheduler.UpdateReadiness(entry.Key, entry.IsEnabled, entry.HasDueWork, entry.NextReadyAtUtc, entry.MaxInFlight);
                }

                var verdict = _scheduler.SelectNext(nowUtc, pressure.Level);
                if (verdict is DispatchVerdict<TKey>.Dispatch dispatch)
                {
                    if (_credits.TryAcquire(dispatch.Key, dispatch.CreditsReserved, pressure.Level, out var credit))
                    {
                        TWork? work;
                        try
                        {
                            work = await _frontierSource.TryClaimNextAsync(dispatch.Key, dispatch.Lane, nowUtc, cancellationToken).ConfigureAwait(false);
                        }
                        catch
                        {
                            _credits.Release(dispatch.Key, credit);
                            throw;
                        }

                        if (work is not null)
                        {
                            _scheduler.MarkDispatched(dispatch.Key);
                            Interlocked.Increment(ref _admissionCompleted);
                            var lease = new FlowPermitLease(
                                FlowPermitLeaseId.From(PlainString.From($"lease-{Interlocked.Increment(ref _leaseSequence)}")),
                                _sourceIdResolver(dispatch.Key),
                                FlowStageId.FetchIo,
                                dispatch.CreditsReserved);

                            dispatched = true;
                            var task = ExecuteWorkLifecycleAsync(dispatch.Key, dispatch.Lane, work, lease, credit, cancellationToken, releaseSlot: true);
                            TrackTask(task);
                            continue;
                        }

                        _credits.Release(dispatch.Key, credit);
                    }

                    Interlocked.Increment(ref _admissionDeferred);
                    _concurrencySlots.Release();
                    await WaitUntilNextWakeAsync(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                _concurrencySlots.Release();
                var waitDelay = await ComputeNextWakeDelayAsync(verdict, nowUtc, cancellationToken).ConfigureAwait(false);
                await WaitUntilNextWakeAsync(waitDelay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (!dispatched)
                {
                    _concurrencySlots.Release();
                }

                break;
            }
            catch
            {
                if (!dispatched)
                {
                    _concurrencySlots.Release();
                }

                await WaitUntilNextWakeAsync(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task ExecuteWorkLifecycleAsync(
        TKey key,
        WorkLane lane,
        TWork work,
        FlowPermitLease lease,
        CreditToken credit,
        CancellationToken cancellationToken,
        bool releaseSlot = false)
    {
        var creditReleased = false;
        try
        {
            Interlocked.Increment(ref _activeFetchWorkers);
            Result<StageExecutionOutcome<TFetchResult>> execution;
            try
            {
                execution = await _executor.ExecuteAsync(work, lease, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Decrement(ref _activeFetchWorkers);
            }

            if (execution.IsError.Value)
            {
                Interlocked.Increment(ref _fetchDeferred);
                var deferUntil = UtcInstant.From(_clock.GetUtcNow().AddSeconds(30));
                await _frontierSource.ReleaseOrDeferAsync(work, deferUntil, FlowReasonCode.GcraDeferred, cancellationToken).ConfigureAwait(false);
                return;
            }

            var outcome = execution.Value;
            _onOutcome?.Invoke(key, outcome.LatencyMs, outcome.Signal, outcome.RetryAfterUntilUtc);

            if (outcome.EnqueuedAtUtc is { } enqueuedAt
                && _codel.ShouldShed(lane, enqueuedAt, UtcInstant.From(_clock.GetUtcNow())).Value)
            {
                Interlocked.Increment(ref _fetchDeferred);
                var shedUntil = UtcInstant.From(_clock.GetUtcNow().AddSeconds(60));
                await _frontierSource.ReleaseOrDeferAsync(work, shedUntil, FlowReasonCode.CodelShed, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (outcome.ShouldDefer.Value || outcome.Payload is null)
            {
                Interlocked.Increment(ref _fetchDeferred);
                var retryAt = outcome.RetryAtUtc ?? outcome.RetryAfterUntilUtc ?? UtcInstant.From(_clock.GetUtcNow().AddSeconds(30));
                var reason = outcome.RetryAfterUntilUtc is not null ? FlowReasonCode.RetryAfter : FlowReasonCode.GcraDeferred;
                await _frontierSource.ReleaseOrDeferAsync(work, retryAt, reason, cancellationToken).ConfigureAwait(false);
                return;
            }

            Interlocked.Increment(ref _fetchCompleted);

            Interlocked.Increment(ref _activeCommitWorkers);
            try
            {
                var commitResult = await _commitSink.EnqueueCommitAsync(work, outcome.Payload, credit, cancellationToken).ConfigureAwait(false);
                if (commitResult.IsError.Value)
                {
                    Interlocked.Increment(ref _commitDeferred);
                }
                else
                {
                    Interlocked.Increment(ref _commitCompleted);
                }
            }
            finally
            {
                Interlocked.Decrement(ref _activeCommitWorkers);
                // Flink credit invariant: released strictly AFTER durable commit attempt finishes.
                _credits.Release(key, credit);
                creditReleased = true;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Leave durable lease to recover cleanly via fencing token.
        }
        finally
        {
            if (!creditReleased)
            {
                _credits.Release(key, credit);
            }

            _scheduler.MarkCompleted(key);
            if (releaseSlot)
            {
                _concurrencySlots.Release();
            }

            SignalWorkAvailable();
        }
    }

    private async Task<TimeSpan> ComputeNextWakeDelayAsync(
        DispatchVerdict<TKey> verdict,
        UtcInstant nowUtc,
        CancellationToken cancellationToken)
    {
        TimeSpan candidate = verdict switch
        {
            DispatchVerdict<TKey>.WaitUntil wait => wait.WakeAtUtc.Value - nowUtc.Value,
            _ => _options.IdleFallbackInterval,
        };

        var nextDue = await _frontierSource.GetNextDueWorkAtUtcAsync(cancellationToken).ConfigureAwait(false);
        if (nextDue is { } due)
        {
            var dueDelta = due.Value - nowUtc.Value;
            if (dueDelta < candidate)
            {
                candidate = dueDelta;
            }
        }

        if (candidate <= TimeSpan.Zero)
        {
            return TimeSpan.FromMilliseconds(25);
        }

        return candidate > _options.IdleFallbackInterval ? _options.IdleFallbackInterval : candidate;
    }

    private async Task WaitUntilNextWakeAsync(TimeSpan maxDelay, CancellationToken cancellationToken)
    {
        var bounded = maxDelay <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(25) : maxDelay;
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var waitTask = _wakeSignal.WaitAsync(delayCts.Token);
        var delayTask = Task.Delay(bounded, _clock, delayCts.Token);
        try
        {
            await Task.WhenAny(waitTask, delayTask).ConfigureAwait(false);
        }
        finally
        {
            await delayCts.CancelAsync().ConfigureAwait(false);
            try
            {
                await Task.WhenAll(waitTask, delayTask).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when the losing waiter or caller cancels.
            }
        }
    }

    private void TrackTask(Task task)
    {
        lock (_lifecycleLock)
        {
            _inFlightTasks.Add(task);
        }

        _ = task.ContinueWith(
            static (completed, state) =>
            {
                var self = (FlowExecutionKernel<TKey, TWork, TFetchResult, TCommitResult>)state!;
                lock (self._lifecycleLock)
                {
                    self._inFlightTasks.Remove(completed);
                }
            },
            this,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static SourceId ResolveSourceIdFallback(TKey key)
    {
        if (key is SourceId sourceId)
        {
            return sourceId;
        }

        return SourceId.TryFrom(PlainString.From(key.ToString() ?? string.Empty), out var parsed)
            ? parsed
            : SourceId.LegacyDefaultSource;
    }
}
