using System.Collections.Concurrent;
using MostaqlK.Core;
using MostaqlK.Core.Authority;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.FlowControl;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline.WorkerPool;

public sealed class WorkerPool : IAsyncDisposable
{
    public static PositiveInt MinWorkerCount { get; } = PositiveInt.From(PlainInt.From(1));
    public static PositiveInt MaxWorkerCount { get; } = PositiveInt.From(PlainInt.From(16));
    private const int DefaultRetryWheelCapacity = 4096;

    private readonly DiscoveryQueue _discoveryQueue;
    private readonly IEnrichmentService _enrichmentService;
    private readonly InFlightTracker _inFlightTracker;
    private readonly IProjectRepository _projectRepository;
    private readonly IOwnerRepository _ownerRepository;
    private readonly IProjectBidderRepository? _bidderRepository;
    private readonly MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator? _medallionCoordinator;
    private readonly SourcePipelineStatus _status;
    private readonly INotificationDispatcher _notificationDispatcher;
    private readonly Action? _maintenance;
    private readonly IFeatureFlagEvaluator? _featureFlags;
    private readonly TimeProvider _clock;
    private readonly IDisposable? _enablementSubscription;
    private readonly Lock _workerGate = new();
    private readonly Dictionary<int, WorkerSlot> _workers = new();
    private readonly Dictionary<int, WorkerSlot> _stoppingWorkers = new();
    private readonly Lock _suspendGate = new();
    private TaskCompletionSource _resumeTcs = CreateCompletedSignal();
    private readonly Lock _retryGate = new();
    private readonly DelayWheel<SourceProjectId> _retryWheel = new(PositiveInt.From(PlainInt.From(DefaultRetryWheelCapacity)));
    private readonly ConcurrentDictionary<SourceProjectId, int> _retryAttempts = new();
    private readonly SemaphoreSlim _retryWakeSignal = new(0, 1);
    private CancellationTokenSource? _poolCts;
    private Task? _backlogHydrationTask;
    private Task? _retryPumpTask;
    private volatile bool _suspended;
    private bool _stopping;
    private bool _disposed;

    public PositiveInt WorkerCount { get; private set; } = PositiveInt.From(PlainInt.From(3));

    public WorkerPool(
        DiscoveryQueue discoveryQueue,
        IEnrichmentService enrichmentService,
        InFlightTracker inFlightTracker,
        IProjectRepository projectRepository,
        IOwnerRepository ownerRepository,
        SourcePipelineStatus status,
        INotificationDispatcher notificationDispatcher,
        Action? maintenance = null,
        IProjectBidderRepository? bidderRepository = null,
        IFeatureFlagEvaluator? featureFlags = null,
        MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator? medallionCoordinator = null,
        IAuthorityBus? authorityBus = null,
        TimeProvider? clock = null)
    {
        _maintenance = maintenance;
        _discoveryQueue = discoveryQueue;
        _enrichmentService = enrichmentService;
        _inFlightTracker = inFlightTracker;
        _projectRepository = projectRepository;
        _ownerRepository = ownerRepository;
        _bidderRepository = bidderRepository;
        _medallionCoordinator = medallionCoordinator;
        _status = status;
        _notificationDispatcher = notificationDispatcher;
        _featureFlags = featureFlags;
        _clock = clock ?? TimeProvider.System;
        if (authorityBus is not null)
        {
            _enablementSubscription = authorityBus.Subscribe<SourceEnablementChanged>(OnSourceEnablementChanged);
        }
    }

    private void OnSourceEnablementChanged(AuthorityEnvelope<SourceEnablementChanged> envelope)
    {
        if (envelope.Signal.Source != _status.Source)
        {
            return;
        }

        SetPaused(PlainBool.From(!envelope.Signal.IsEnabled.Value));
    }

    private static TaskCompletionSource CreateCompletedSignal()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        tcs.SetResult();
        return tcs;
    }

    private void SignalRetryPump()
    {
        try
        {
            if (_retryWakeSignal.CurrentCount == 0)
            {
                _retryWakeSignal.Release();
            }
        }
        catch (ObjectDisposedException)
        {
            // Pool is already disposed.
        }
        catch (SemaphoreFullException)
        {
            // Wakeup is already pending.
        }
    }

    internal async Task WaitWhileSuspendedAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task waitTask;
            lock (_suspendGate)
            {
                if (!_suspended)
                {
                    return;
                }

                waitTask = _resumeTcs.Task;
            }

            await waitTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    internal PlainBool ScheduleRetry(SourceProjectId projectId, PositiveInt nextAttempt, UtcInstant retryAtUtc)
    {
        bool accepted;
        lock (_retryGate)
        {
            if (_stopping || _disposed)
            {
                return PlainBool.False;
            }

            accepted = _retryWheel.Schedule(projectId, retryAtUtc).IsOk.Value;
            if (accepted)
            {
                _retryAttempts[projectId] = nextAttempt.Value;
            }
        }

        if (accepted)
        {
            SignalRetryPump();
        }

        return PlainBool.From(accepted);
    }

    internal PositiveInt TakeAttempt(SourceProjectId projectId) =>
        PositiveInt.From(PlainInt.From(_retryAttempts.TryRemove(projectId, out var attempt) ? Math.Max(1, attempt) : 1));

    public async Task<Result<PlainBool>> StartAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            lock (_workerGate)
            {
                if (_disposed)
                {
                    return Result<PlainBool>.Ok(PlainBool.False);
                }

                if (_poolCts is not null)
                {
                    return Result<PlainBool>.Ok(PlainBool.False);
                }

                _poolCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _stopping = false;
                _status.EnsureWorkerCapacity(WorkerCount);
                for (var i = 0; i < WorkerCount.Value; i++)
                {
                    SpawnWorkerLocked(i, _poolCts.Token);
                }

                _backlogHydrationTask = HydrateBacklogAsync(_poolCts.Token);
                _retryPumpTask = RunRetryPumpAsync(_poolCts.Token);
            }

#pragma warning disable EPC13 // Deliberate fire-and-forget: the task observes its own failures via EngineCrashReporter inside.
            _ = Task.Run(async () =>
            {
                try
                {
                    await _projectRepository.CleanOldBacklogAsync(PositiveInt.From(PlainInt.From(30)), cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    EngineCrashReporter.Report(PlainString.From("WorkerPool.CleanOldBacklog"), ex);
                }

                try
                {
                    _maintenance?.Invoke();
                }
                catch (Exception ex)
                {
                    EngineCrashReporter.Report(PlainString.From("WorkerPool.Maintenance"), ex);
                }
            }, cancellationToken);
#pragma warning restore EPC13

            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (OperationCanceledException)
        {
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (Exception ex)
        {
            EngineCrashReporter.Report(PlainString.From("WorkerPool.StartAsync"), ex);
            return Result<PlainBool>.Err(EnrichErrors.Unexpected(_status.Source, ex));
        }
    }

    private async Task HydrateBacklogAsync(CancellationToken cancellationToken)
    {
        IProjectRepository.BacklogCursor? cursor = null;
        do
        {
            var page = await _projectRepository.GetBacklogPageAsync(_status.Source, cursor, PositiveInt.From(PlainInt.From(100)), cancellationToken).ConfigureAwait(false);
            if (page.IsError.Value)
            {
                InteractionLogger.Failure(PlainString.From("WorkerPool.HydrateBacklog"), page.Error, new { Source = _status.Source.ToString() });
                return;
            }

            foreach (var projectId in page.Value.Items)
            {
                if (_inFlightTracker.TryMarkInFlight(projectId).Value)
                {
                    await _discoveryQueue.EnqueueAsync(projectId, cancellationToken).ConfigureAwait(false);
                    _status.NotifyProjectDiscovered(projectId);
                    _status.UpdateQueueCount(_discoveryQueue.Count);
                }
            }

            cursor = page.Value.NextCursor;
        } while (cursor is not null);
    }

    private async Task RunRetryPumpAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var nowUtc = UtcInstant.From(_clock.GetUtcNow());
                IReadOnlyList<SourceProjectId> due;
                UtcInstant? nextWake;
                lock (_retryGate)
                {
                    due = _retryWheel.DrainDue(nowUtc);
                    nextWake = _retryWheel.PeekNextDueAtUtc();
                }

                foreach (var projectId in due)
                {
                    var enqueued = false;
                    try
                    {
                        await _discoveryQueue.EnqueueAsync(projectId, cancellationToken).ConfigureAwait(false);
                        enqueued = true;
                        _status.UpdateQueueCount(_discoveryQueue.Count);
                    }
                    finally
                    {
                        if (!enqueued)
                        {
                            _retryAttempts.TryRemove(projectId, out _);
                            _inFlightTracker.MarkComplete(projectId);
                        }
                    }
                }

                if (nextWake is null)
                {
                    await _retryWakeSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var delay = nextWake.Value.Value - _clock.GetUtcNow();
                if (delay <= TimeSpan.Zero)
                {
                    continue;
                }

                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var delayTask = Task.Delay(delay, _clock, waitCts.Token);
                var wakeTask = _retryWakeSignal.WaitAsync(waitCts.Token);
                var completed = await Task.WhenAny(delayTask, wakeTask).ConfigureAwait(false);
                var loser = ReferenceEquals(completed, delayTask) ? wakeTask : delayTask;
                await waitCts.CancelAsync().ConfigureAwait(false);
                try
                {
                    await loser.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected: the losing wait was canceled once the winner completed.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on pool shutdown.
        }
        catch (Exception ex)
        {
            EngineCrashReporter.Report(PlainString.From("WorkerPool.RetryPump"), ex);
        }
    }

    public PlainBool IsSuspended => PlainBool.From(_suspended);

    public void SetPaused(PlainBool suspended)
    {
        TaskCompletionSource? toRelease = null;
        lock (_suspendGate)
        {
            if (_suspended == suspended.Value)
            {
                return;
            }

            _suspended = suspended.Value;
            if (_suspended)
            {
                _resumeTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            else
            {
                toRelease = _resumeTcs;
            }
        }

        toRelease?.TrySetResult();
    }

    public void Reconfigure(PositiveInt workerCount)
    {
        var count = PositiveInt.From(PlainInt.From(Math.Clamp(workerCount.Value, MinWorkerCount.Value, MaxWorkerCount.Value)));
        lock (_workerGate)
        {
            if (count == WorkerCount)
            {
                _status.EnsureWorkerCapacity(count);
                return;
            }

            if (_poolCts is null)
            {
                WorkerCount = count;
                _status.EnsureWorkerCapacity(count);
                return;
            }

            if (count.Value > WorkerCount.Value)
            {
                for (var i = WorkerCount.Value; i < count.Value; i++)
                {
                    if (_stoppingWorkers.TryGetValue(i, out var stopping))
                    {
                        var capturedIndex = i;
                        _ = stopping.Task.ContinueWith(_ =>
                        {
                            lock (_workerGate)
                            {
                                _stoppingWorkers.Remove(capturedIndex);
                                if (_poolCts is not null && capturedIndex < WorkerCount.Value && !_workers.ContainsKey(capturedIndex))
                                {
                                    SpawnWorkerLocked(capturedIndex, _poolCts.Token);
                                }
                            }
                        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    }
                    else
                    {
                        SpawnWorkerLocked(i, _poolCts.Token);
                    }
                }
            }
            else
            {
                for (var i = count.Value; i < WorkerCount.Value; i++)
                {
                    if (_workers.Remove(i, out var slot))
                    {
                        slot.StopCts.Cancel();
                        _stoppingWorkers[i] = slot;
                    }
                }
            }

            WorkerCount = count;
            _status.EnsureWorkerCapacity(count);
        }
    }

    private void SpawnWorkerLocked(int id, CancellationToken lifetimeToken)
    {
        var stopCts = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken);
        var worker = new EnrichmentWorker(
            NonNegativeInt.From(PlainInt.From(id)),
            _discoveryQueue,
            _enrichmentService,
            _inFlightTracker,
            _projectRepository,
            _ownerRepository,
            _bidderRepository,
            _status,
            _notificationDispatcher,
            () => PlainBool.From(_suspended),
            stopCts.Token,
            lifetimeToken,
            _featureFlags,
            _medallionCoordinator,
            WaitWhileSuspendedAsync,
            ScheduleRetry,
            TakeAttempt,
            _clock);
        var task = Task.Run(async () =>
        {
            try
            {
                await worker.RunAsync(stopCts.Token, lifetimeToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when an excess worker is stopped or the pool shuts down.
            }
            catch (Exception ex)
            {
                EngineCrashReporter.Report(PlainString.From("WorkerPool.WorkerTask"), ex, new { WorkerId = id });
            }
        }, lifetimeToken);

        _workers[id] = new WorkerSlot(task, stopCts);
        _ = task.ContinueWith(
            _ => CompleteWorker(id, task, stopCts),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void CompleteWorker(int id, Task task, CancellationTokenSource stopCts)
    {
        var disposeCts = false;
        lock (_workerGate)
        {
            if (_workers.TryGetValue(id, out var active) && ReferenceEquals(active.Task, task))
            {
                _workers.Remove(id);
            }

            if (_stoppingWorkers.TryGetValue(id, out var stopping) && ReferenceEquals(stopping.Task, task))
            {
                _stoppingWorkers.Remove(id);
            }

            disposeCts = !_stopping;
        }

        if (disposeCts)
        {
            stopCts.Dispose();
        }
    }

    public async Task StopAsync()
    {
        List<Task> tasks;
        List<CancellationTokenSource> toCancel;
        List<CancellationTokenSource> workerCts;
        lock (_workerGate)
        {
            _stopping = true;
            toCancel = [];
            workerCts = [];
            if (_poolCts is { } poolCts)
            {
                toCancel.Add(poolCts);
            }

            foreach (var slot in _workers.Values)
            {
                toCancel.Add(slot.StopCts);
            }

            workerCts.AddRange(_workers.Values.Select(slot => slot.StopCts));
            workerCts.AddRange(_stoppingWorkers.Values.Select(slot => slot.StopCts));

            tasks = _workers.Values.Select(slot => slot.Task).ToList();
            tasks.AddRange(_stoppingWorkers.Values.Select(slot => slot.Task));
            if (_backlogHydrationTask is not null)
            {
                tasks.Add(_backlogHydrationTask);
            }
            if (_retryPumpTask is not null)
            {
                tasks.Add(_retryPumpTask);
            }

            _workers.Clear();
            _stoppingWorkers.Clear();
        }

        foreach (var cts in toCancel)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        SignalRetryPump();
        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.Threading.Channels.ChannelClosedException)
        {
            // Expected when shutdown cancels workers, backlog hydration, or the retry pump.
        }
        finally
        {
            IReadOnlyList<SourceProjectId> pendingRetries;
            lock (_retryGate)
            {
                pendingRetries = _retryWheel.DrainDue(UtcInstant.From(DateTimeOffset.MaxValue));
                _retryWheel.Clear();
            }

            foreach (var projectId in pendingRetries)
            {
                _retryAttempts.TryRemove(projectId, out _);
                _inFlightTracker.MarkComplete(projectId);
            }

            lock (_workerGate)
            {
                _poolCts?.Dispose();
                _poolCts = null;
                _backlogHydrationTask = null;
                _retryPumpTask = null;
            }

            foreach (var cts in workerCts)
            {
                cts.Dispose();
            }
        }
    }

    /// <summary>
    /// Stops all workers and permanently closes the singleton discovery queue. Keeping
    /// <see cref="DiscoveryQueue.Complete"/> here (instead of <see cref="StopAsync"/>) prevents
    /// warm-process Mobile restarts from failing with <see cref="System.Threading.Channels.ChannelClosedException"/>.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        lock (_workerGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        await StopAsync().ConfigureAwait(false);
        _enablementSubscription?.Dispose();
        _discoveryQueue.Complete();
        _retryWakeSignal.Dispose();
    }

    private sealed record WorkerSlot(Task Task, CancellationTokenSource StopCts);
}
