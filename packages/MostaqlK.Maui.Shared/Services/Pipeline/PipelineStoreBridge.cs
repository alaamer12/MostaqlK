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

        void OnProjectDiscovered(InternalProjectId internalId, PlainString title)
        {
            var projectId = _registry.FromInternalProjectId(pipeline.Source, internalId);
            _ = _feedStore.RefreshFromPipelineAsync(pipeline.Source);
            Raise(() => ProjectDiscovered, projectId);
        }

        void OnProjectEnrichmentFinished(SourceProjectId projectId, PlainBool succeeded)
        {
            _ = succeeded;
            _ = _feedStore.RefreshFromPipelineAsync(pipeline.Source);
            Raise(() => ProjectEnriched, projectId);
        }

        void OnProjectRemovedFromQueue(InternalProjectId internalId) =>
            _ = _feedStore.RefreshFromPipelineAsync(pipeline.Source);

        void OnStatusPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (string.Equals(e.PropertyName, nameof(SourcePipelineStatus.LastScanCompletedAt), StringComparison.Ordinal)
                && status.LastScanNewCount.Value > 0)
            {
                _ = _feedStore.RefreshFromPipelineAsync(pipeline.Source);
                Raise(() => ScanCompleted, pipeline.Source);
            }
        }

        status.ProjectDiscovered += OnProjectDiscovered;
        status.ProjectEnrichmentFinished += OnProjectEnrichmentFinished;
        status.ProjectRemovedFromQueue += OnProjectRemovedFromQueue;
        status.PropertyChanged += OnStatusPropertyChanged;

        _detach.Add(() => status.ProjectDiscovered -= OnProjectDiscovered);
        _detach.Add(() => status.ProjectEnrichmentFinished -= OnProjectEnrichmentFinished);
        _detach.Add(() => status.ProjectRemovedFromQueue -= OnProjectRemovedFromQueue);
        _detach.Add(() => status.PropertyChanged -= OnStatusPropertyChanged);
    }

    private void Raise<T>(Func<Action<T>?> getHandler, T argument)
    {
        // Same contract as SourceFeedStore.RaiseSnapshotUpdated: read the invocation list INSIDE
        // the marshal lambda so subscribers detached while queued are never invoked, and isolate
        // each subscriber so one fault neither starves others nor escapes onto the worker thread.
        try
        {
            _marshal(() =>
            {
                var handler = getHandler();
                if (handler is null)
                {
                    return;
                }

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
