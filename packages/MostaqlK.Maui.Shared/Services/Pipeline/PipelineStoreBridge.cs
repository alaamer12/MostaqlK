using MostaqlK.Core.Sources;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline;

/// <summary>
/// App-lifetime reactive bridge (mobile-reactive-ui plan R0.3): subscribes to EVERY
/// <see cref="SourcePipeline"/> in the <see cref="SourcePipelineOrchestrator"/> — not just the
/// active projection — and pushes each pipeline event into the singleton
/// <see cref="SourceFeedStore"/> so read-model surfaces stay live whether or not any feed tab was
/// ever opened. This is the single pipeline→store trigger; tab-scoped view-models must NOT
/// re-subscribe to pipeline events for refresh purposes.
/// <para>
/// Burst safety comes from the store itself: discovery/enrichment storms collapse inside
/// <see cref="SourceFeedStore.CoalesceWindow"/> into one query pass per source. The bridge's own
/// typed events (<see cref="ProjectDiscovered"/>, <see cref="ProjectEnriched"/>,
/// <see cref="ScanCompleted"/>) are marshalled through the injectable dispatcher so UI subscribers
/// never touch background threads; headless hosts pass the identity marshal.
/// </para>
/// </summary>
public sealed class PipelineStoreBridge : IDisposable
{
    private readonly SourcePipelineOrchestrator _orchestrator;
    private readonly SourceFeedStore _feedStore;
    private readonly SourceRegistry _registry;
    private readonly Action<Action> _marshal;
    private readonly List<Action> _detach = [];

    /// <summary>Raised (marshalled) for every newly discovered project on ANY registered source.</summary>
    public event Action<SourceProjectId>? ProjectDiscovered;

    /// <summary>
    /// Raised (marshalled) when a worker reaches <see cref="WorkerState.Completed"/> or
    /// <see cref="WorkerState.Error"/> for a project — carries the composite
    /// <see cref="SourceProjectId"/> so details/saved/search surfaces can react even for rows
    /// outside the top-100 feed slice.
    /// </summary>
    public event Action<SourceProjectId>? ProjectEnriched;

    /// <summary>Raised (marshalled) when a source's scan completes having found new projects.</summary>
    public event Action<SourceId>? ScanCompleted;

    public PipelineStoreBridge(
        SourcePipelineOrchestrator orchestrator,
        SourceFeedStore feedStore,
        SourceRegistry registry,
        Action<Action>? marshal = null)
    {
        _orchestrator = orchestrator;
        _feedStore = feedStore;
        _registry = registry;
        _marshal = marshal ??= static action => action();

        foreach (var pipeline in _orchestrator.All)
        {
            Attach(pipeline);
        }
    }

    /// <summary>Kicks a coalesced refresh for every registered source — call once pipelines are warm so home/badges paint real counts on frame 1.</summary>
    public void WarmAllSources()
    {
        foreach (var pipeline in _orchestrator.All)
        {
            _ = _feedStore.RefreshAsync(pipeline.Source);
        }
    }

    private void Attach(SourcePipeline pipeline)
    {
        var status = pipeline.Status;
        // workerIndex -> project the worker is currently enriching, remembered from
        // ProjectAssignedToWorker so WorkerStateChanged (which carries no id) can name the row.
        // WorkerStateChanged/ProjectAssignedToWorker are raised on each EnrichmentWorker's own
        // thread, so the map is guarded; Dictionary is not safe for concurrent mutation.
        var workerProjects = new Dictionary<int, SourceProjectId>();
        var workerProjectsLock = new Lock();

        void OnProjectDiscovered(InternalProjectId internalId, PlainString title)
        {
            var projectId = _registry.FromInternalProjectId(pipeline.Source, internalId);
            _ = _feedStore.RefreshFromPipelineAsync(pipeline.Source);
            Raise(ProjectDiscovered, projectId);
        }

        void OnProjectAssignedToWorker(NonNegativeInt workerIndex, InternalProjectId internalId, PlainString title)
        {
            lock (workerProjectsLock)
            {
                workerProjects[workerIndex.Value] = _registry.FromInternalProjectId(pipeline.Source, internalId);
            }
        }

        void OnWorkerStateChanged(NonNegativeInt workerIndex, WorkerState state)
        {
            if (state is WorkerState.Completed or WorkerState.Error)
            {
                _ = _feedStore.RefreshFromPipelineAsync(pipeline.Source);
                SourceProjectId projectId = default;
                var hasProject = false;
                lock (workerProjectsLock)
                {
                    hasProject = workerProjects.TryGetValue(workerIndex.Value, out var foundProjectId);
                    if (hasProject)
                    {
                        projectId = foundProjectId;
                    }
                }
                if (hasProject)
                {
                    Raise(ProjectEnriched, projectId);
                }
            }
            else if (state == WorkerState.Idle)
            {
                lock (workerProjectsLock)
                {
                    workerProjects.Remove(workerIndex.Value);
                }
            }
        }

        void OnProjectRemovedFromQueue(InternalProjectId internalId) =>
            _ = _feedStore.RefreshFromPipelineAsync(pipeline.Source);

        void OnStatusPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (string.Equals(e.PropertyName, nameof(SourcePipelineStatus.LastScanCompletedAt), StringComparison.Ordinal)
                && status.LastScanNewCount.Value > 0)
            {
                _ = _feedStore.RefreshFromPipelineAsync(pipeline.Source);
                Raise(ScanCompleted, pipeline.Source);
            }
        }

        status.ProjectDiscovered += OnProjectDiscovered;
        status.ProjectAssignedToWorker += OnProjectAssignedToWorker;
        status.WorkerStateChanged += OnWorkerStateChanged;
        status.ProjectRemovedFromQueue += OnProjectRemovedFromQueue;
        status.PropertyChanged += OnStatusPropertyChanged;

        _detach.Add(() => status.ProjectDiscovered -= OnProjectDiscovered);
        _detach.Add(() => status.ProjectAssignedToWorker -= OnProjectAssignedToWorker);
        _detach.Add(() => status.WorkerStateChanged -= OnWorkerStateChanged);
        _detach.Add(() => status.ProjectRemovedFromQueue -= OnProjectRemovedFromQueue);
        _detach.Add(() => status.PropertyChanged -= OnStatusPropertyChanged);
    }

    private void Raise<T>(Action<T>? handler, T argument)
    {
        if (handler is null)
        {
            return;
        }

        // Same contract as SourceFeedStore.RaiseSnapshotUpdated: each subscriber is isolated so
        // one faulting handler neither starves later subscribers nor propagates back onto the
        // pipeline worker thread that raised the source event; the marshal itself is guarded for
        // the shutdown window where the dispatcher is already torn down (SourcePipelineStatus
        // precedent).
        try
        {
            _marshal(() =>
            {
                foreach (var subscriber in handler.GetInvocationList())
                {
                    try
                    {
                        ((Action<T>)subscriber)(argument);
                    }
                    catch (Exception ex)
                    {
                        MostaqlK.Services.Diagnostics.InteractionLogger.Fault(
                            PlainString.From($"PipelineStoreBridge.{typeof(T).Name}"), ex);
                    }
                }
            });
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Fault(
                PlainString.From($"PipelineStoreBridge.{typeof(T).Name}.Marshal"), ex);
        }
    }

    public void Dispose()
    {
        foreach (var detach in _detach)
        {
            detach();
        }

        _detach.Clear();
    }
}
