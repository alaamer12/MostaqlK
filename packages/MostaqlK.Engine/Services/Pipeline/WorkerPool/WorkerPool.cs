using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services.Diagnostics;

namespace MostaqlK.Services.Pipeline.WorkerPool;

public sealed class WorkerPool
{
    public const int MinWorkerCount = 1;
    public const int MaxWorkerCount = 16;

    private readonly DiscoveryQueue _discoveryQueue;
    private readonly IEnrichmentService _enrichmentService;
    private readonly InFlightTracker _inFlightTracker;
    private readonly IProjectRepository _projectRepository;
    private readonly IOwnerRepository _ownerRepository;
    private readonly IProjectBidderRepository? _bidderRepository;
    private readonly SourcePipelineStatus _status;
    private readonly INotificationDispatcher _notificationDispatcher;
    private readonly Action? _maintenance;
    private readonly object _workerGate = new();
    private readonly Dictionary<int, WorkerSlot> _workers = new();
    private readonly Dictionary<int, WorkerSlot> _stoppingWorkers = new();
    private CancellationTokenSource? _poolCts;
    private Task? _backlogHydrationTask;
    private volatile bool _suspended;

    public int WorkerCount { get; private set; } = 3;

    public WorkerPool(
        DiscoveryQueue discoveryQueue,
        IEnrichmentService enrichmentService,
        InFlightTracker inFlightTracker,
        IProjectRepository projectRepository,
        IOwnerRepository ownerRepository,
        SourcePipelineStatus status,
        INotificationDispatcher notificationDispatcher,
        Action? maintenance = null,
        IProjectBidderRepository? bidderRepository = null)
    {
        _maintenance = maintenance;
        _discoveryQueue = discoveryQueue;
        _enrichmentService = enrichmentService;
        _inFlightTracker = inFlightTracker;
        _projectRepository = projectRepository;
        _ownerRepository = ownerRepository;
        _bidderRepository = bidderRepository;
        _status = status;
        _notificationDispatcher = notificationDispatcher;
    }

    public async Task<Result<bool>> StartAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            lock (_workerGate)
            {
                if (_poolCts is not null)
                {
                    return Result<bool>.Ok(false);
                }

                _poolCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                _status.EnsureWorkerCapacity(WorkerCount);
                for (var i = 0; i < WorkerCount; i++)
                {
                    SpawnWorkerLocked(i, _poolCts.Token);
                }

                _backlogHydrationTask = HydrateBacklogAsync(_poolCts.Token);
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await _projectRepository.CleanOldBacklogAsync(30, cancellationToken);
                }
                catch (Exception ex)
                {
                    EngineCrashReporter.Report("WorkerPool.CleanOldBacklog", ex);
                }

                try
                {
                    _maintenance?.Invoke();
                }
                catch (Exception ex)
                {
                    EngineCrashReporter.Report("WorkerPool.Maintenance", ex);
                }
            }, cancellationToken);

            return Result<bool>.Ok(true);
        }
        catch (OperationCanceledException)
        {
            return Result<bool>.Ok(true);
        }
        catch (Exception ex)
        {
            EngineCrashReporter.Report("WorkerPool.StartAsync", ex);
            return Result<bool>.Err(EnrichErrors.Unexpected(new SourceProjectId(_status.Source, 0), ex));
        }
    }

    private async Task HydrateBacklogAsync(CancellationToken cancellationToken)
    {
        IProjectRepository.BacklogCursor? cursor = null;
        do
        {
            var page = await _projectRepository.GetBacklogPageAsync(_status.Source, cursor, 100, cancellationToken);
            if (page.IsError)
            {
                InteractionLogger.Failure("WorkerPool.HydrateBacklog", page.Error, new { Source = _status.Source.ToString() });
                return;
            }

            foreach (var projectId in page.Value.Items)
            {
                if (_inFlightTracker.TryMarkInFlight(projectId))
                {
                    await _discoveryQueue.EnqueueAsync(projectId, cancellationToken);
                    _status.NotifyProjectDiscovered(projectId);
                    _status.UpdateQueueCount(_discoveryQueue.Count);
                }
            }

            cursor = page.Value.NextCursor;
        } while (cursor is not null);
    }

    public bool IsSuspended => _suspended;

    public void SetPaused(bool suspended) => _suspended = suspended;

    public void Reconfigure(int workerCount)
    {
        var count = Math.Clamp(workerCount, MinWorkerCount, MaxWorkerCount);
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

            if (count > WorkerCount)
            {
                for (var i = WorkerCount; i < count; i++)
                {
                    if (_stoppingWorkers.TryGetValue(i, out var stopping))
                    {
                        _ = stopping.Task.ContinueWith(_ =>
                        {
                            lock (_workerGate)
                            {
                                _stoppingWorkers.Remove(i);
                                if (_poolCts is not null && i < WorkerCount && !_workers.ContainsKey(i))
                                {
                                    SpawnWorkerLocked(i, _poolCts.Token);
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
                for (var i = count; i < WorkerCount; i++)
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
            id,
            _discoveryQueue,
            _enrichmentService,
            _inFlightTracker,
            _projectRepository,
            _ownerRepository,
            _bidderRepository,
            _status,
            _notificationDispatcher,
            () => _suspended,
            stopCts.Token,
            lifetimeToken);
        var task = Task.Run(async () =>
        {
            try
            {
                await worker.RunAsync(stopCts.Token, lifetimeToken);
            }
            catch (OperationCanceledException)
            {
                // Expected when an excess worker is stopped or the pool shuts down.
            }
            catch (Exception ex)
            {
                EngineCrashReporter.Report("WorkerPool.WorkerTask", ex, new { WorkerId = id });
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
        }

        stopCts.Dispose();
    }

    public async Task StopAsync()
    {
        List<Task> tasks;
        lock (_workerGate)
        {
            _poolCts?.Cancel();
            foreach (var slot in _workers.Values)
            {
                slot.StopCts.Cancel();
            }

            tasks = _workers.Values.Select(slot => slot.Task).ToList();
            tasks.AddRange(_stoppingWorkers.Values.Select(slot => slot.Task));
            if (_backlogHydrationTask is not null)
            {
                tasks.Add(_backlogHydrationTask);
            }

            _workers.Clear();
            _stoppingWorkers.Clear();
        }

        _discoveryQueue.Complete();
        try
        {
            await Task.WhenAll(tasks);
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.Threading.Channels.ChannelClosedException)
        {
            // Expected when shutdown completes the channel or cancels backlog hydration.
        }
        finally
        {
            lock (_workerGate)
            {
                _poolCts?.Dispose();
                _poolCts = null;
            }
        }
    }

    private sealed record WorkerSlot(Task Task, CancellationTokenSource StopCts);
}
