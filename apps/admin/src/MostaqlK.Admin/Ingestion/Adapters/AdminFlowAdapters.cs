using System.Diagnostics;
using MostaqlK.Admin.Infrastructure.Memory;
using MostaqlK.Core;
using MostaqlK.Core.Business;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Services.FlowControl;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Admin.Ingestion.Adapters;

/// <summary>
/// Admin host commit bundle handed from Stage 2/3 (<see cref="AdminScrapingStageExecutor"/>)
/// to Stage 4 (<see cref="AdminCommitSinkAdapter"/>).
/// </summary>
public sealed record AdminEnrichmentPayload(
    WorkLease ExecutionLease,
    ProjectDetails Details,
    LifecycleDecision Decision,
    AuthMode AuthMode,
    NonNegativeLong LatencyMs);

/// <summary>
/// Thin Stage-1 frontier adapter wiring <see cref="AdminIngestionStore"/> onto the unified
/// <see cref="FlowExecutionKernel{TKey, TWork, TFetchResult, TCommitResult}"/> (ADR-0024 §1.2).
/// Enforces Lease-or-Yield: <see cref="PeekReadyTributariesAsync"/> inspects due rows without
/// acquiring any durable lease; <see cref="TryClaimNextAsync"/> runs only after Stage-1 grants
/// both a frontier slot and a Flink credit.
/// </summary>
public sealed class AdminFrontierSourceAdapter(
    AdminIngestionStore store,
    SourceRegistry registry,
    PlatformEnablement enablement,
    SourceRuntimeCollection runtimes,
    FlowCoordinator coordinator,
    TimeProvider? clock = null) : IWorkFrontierSource<SourceId, WorkLease>
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<TributaryReadiness<SourceId>>> PeekReadyTributariesAsync(
        UtcInstant nowUtc,
        CancellationToken ct)
    {
        var dueRows = await store.PeekDueSourcesByLaneAsync(UtcTimestamp.From(nowUtc), ct).ConfigureAwait(false);
        var dueMap = new Dictionary<SourceId, IReadOnlySet<WorkLane>>();
        foreach (var (source, lanes) in dueRows)
        {
            dueMap[source] = lanes;
        }

        var result = new List<TributaryReadiness<SourceId>>(registry.All.Count);
        foreach (var descriptor in registry.All)
        {
            var source = descriptor.Id;
            var enabled = enablement.IsEnabled(source);
            var hasDue = dueMap.TryGetValue(source, out var lanes) && lanes.Count > 0;
            var nextReady = coordinator.NextWakeAtUtc(source, SourceRequestKind.Work) ?? nowUtc;
            var runtime = runtimes.For(source);
            var preferredLane = hasDue
                ? runtime.Scheduler.SelectLane(lanes!, UtcTimestamp.From(nowUtc))
                : null;
            var maxInFlight = ConcurrencyPermitCount.From(PlainInt.From(Math.Clamp(
                descriptor.TrafficProfile.MaxConcurrency.Primitive.Value,
                1,
                Math.Max(1, runtimes.ConfiguredIoConcurrency.Value))));

            result.Add(new TributaryReadiness<SourceId>(
                source,
                enabled,
                PlainBool.From(hasDue && preferredLane is not null),
                nextReady,
                maxInFlight,
                preferredLane));
        }

        return result;
    }

    /// <inheritdoc />
    public async ValueTask<WorkLease?> TryClaimNextAsync(
        SourceId key,
        WorkLane lane,
        UtcInstant nowUtc,
        CancellationToken ct)
    {
        _ = nowUtc;
        var claimed = await store.ClaimNextAsync(key, lane, ct).ConfigureAwait(false);
        if (claimed is null)
        {
            runtimes.For(key).Scheduler.NoteLaneEmpty(lane);
        }

        return claimed;
    }

    /// <inheritdoc />
    public async ValueTask<UtcInstant?> GetNextDueWorkAtUtcAsync(CancellationToken ct)
        => await store.GetNextDueWorkAtUtcAsync(ct).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask ReleaseOrDeferAsync(
        WorkLease work,
        UtcInstant retryAtUtc,
        FlowReasonCode reason,
        CancellationToken ct)
    {
        var nowUtc = _clock.GetUtcNow();
        var delay = retryAtUtc.Value - nowUtc;
        if (delay < TimeSpan.FromSeconds(5))
        {
            delay = TimeSpan.FromSeconds(5);
        }

        var error = reason == FlowReasonCode.RetryAfter || reason == FlowReasonCode.CreditsExhausted
            ? IngestionErrors.RateBudgetExhausted()
            : IngestionErrors.Paused();
        await store.ReleaseLeaseAsync(work, error, delay, ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Thin Stage-2/3 parallel execution adapter for <see cref="FlowExecutionKernel{TKey, TWork, TFetchResult, TCommitResult}"/>.
/// Performs network enrichment and lifecycle decisioning with zero SQLite write locks held.
/// </summary>
public sealed class AdminScrapingStageExecutor(
    AdminIngestionStore store,
    IEnumerable<ISourceEnrichment> enrichments,
    ISettingsRepository settings,
    PlatformEnablement enablement,
    SourceRuntimeCollection runtimes,
    SourceAccessPolicy access,
    FlowCoordinator coordinator,
    TimeProvider? clock = null) : IWorkStageExecutor<WorkLease, AdminEnrichmentPayload>
{
    private readonly Dictionary<SourceId, ISourceEnrichment> _enrichments = BuildMap(enrichments);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <inheritdoc />
    public async ValueTask<Result<StageExecutionOutcome<AdminEnrichmentPayload>>> ExecuteAsync(
        WorkLease work,
        FlowPermitLease permit,
        CancellationToken ct)
    {
        var source = work.Source;
        var runtime = runtimes.For(source);
        if (!settings.GetGlobal(SettingsKeys.IsPollingActive, true) || !enablement.IsEnabled(source).Value)
        {
            return Result<StageExecutionOutcome<AdminEnrichmentPayload>>.Ok(
                Defer(work, TimeSpan.FromSeconds(30), TransportSignalKind.Clean));
        }

        if (!_enrichments.TryGetValue(source, out var enrichment))
        {
            return Result<StageExecutionOutcome<AdminEnrichmentPayload>>.Err(
                IngestionErrors.SourceUnknown(source.AsPlain()));
        }

        var accessResult = await access.PrepareAsync(source, ct).ConfigureAwait(false);
        if (accessResult.IsError.Value)
        {
            return Result<StageExecutionOutcome<AdminEnrichmentPayload>>.Ok(
                Defer(work, TimeSpan.FromMinutes(10), TransportSignalKind.Clean));
        }

        var executionLease = await store.StartWorkExecutionAsync(work, ct).ConfigureAwait(false);
        if (executionLease is null)
        {
            return Result<StageExecutionOutcome<AdminEnrichmentPayload>>.Ok(
                Defer(work, TimeSpan.FromSeconds(15), TransportSignalKind.Clean));
        }

        var gate = new FlowRequestGate(coordinator, source);
        runtime.IncrementWorkers();
        var startedTicks = Stopwatch.GetTimestamp();
        try
        {
            using var permitScope = gate.BeginReservedPermitScope(SourceRequestKind.Work, permit);
            var enrichResult = await enrichment
                .EnrichAsync(new SourceProjectId(source, executionLease.ProjectId), ct)
                .ConfigureAwait(false);
            var elapsedMs = NonNegativeLong.From(PlainLong.From(
                Math.Max(0L, (long)Stopwatch.GetElapsedTime(startedTicks).TotalMilliseconds)));

            if (enrichResult.IsError.Value)
            {
                var assessment = HttpFailurePolicy.ClassifyTransport(enrichResult.Error);
                var isRateLimited = assessment.Signal == TransportSignalKind.RateLimited429;
                var isMissing = assessment.Signal == TransportSignalKind.Missing;
                var retryUntil = isRateLimited
                    ? UtcInstant.From(_clock.GetUtcNow().Add(runtime.Rate.Backoff))
                    : (UtcInstant?)null;
                if (isRateLimited)
                {
                    runtime.Rate.OnRateLimited();
                    runtime.Scheduler.FreezeColdLane(runtime.Rate.Backoff);
                }

                runtime.MarkError(FailureCode.From(enrichResult.Error.Code));
                await store.MarkFailureAsync(
                    executionLease,
                    enrichResult.Error,
                    terminal: PlainBool.False,
                    missing: PlainBool.From(isMissing),
                    retryDelay: isRateLimited ? runtime.Rate.Backoff : null,
                    ct).ConfigureAwait(false);

                return Result<StageExecutionOutcome<AdminEnrichmentPayload>>.Ok(
                    new StageExecutionOutcome<AdminEnrichmentPayload>(
                        Payload: null,
                        LatencyMs: elapsedMs,
                        Signal: assessment.Signal,
                        RetryAfterUntilUtc: retryUntil,
                        ShouldDefer: PlainBool.False,
                        RetryAtUtc: retryUntil,
                        EnqueuedAtUtc: executionLease.FirstObservedAtUtc.Primitive,
                        Lane: executionLease.Lane));
            }

            var details = enrichResult.Value;
            details.Source = source;
            details.Owner.Source = source;
            var observedNow = UtcTimestamp.Now(_clock);
            if (details.DiscoveredAt == default)
            {
                details.DiscoveredAt = executionLease.FirstObservedAtUtc;
            }

            var dueCount = await store.GetDueLifecycleCountAsync(source, observedNow, ct).ConfigureAwait(false);
            var decision = LifecyclePolicy.Compute(
                runtime.Descriptor,
                executionLease,
                details,
                observedNow,
                dueCount,
                runtime.Settings);
            runtime.Rate.OnSuccess(observedNow);

            return Result<StageExecutionOutcome<AdminEnrichmentPayload>>.Ok(
                new StageExecutionOutcome<AdminEnrichmentPayload>(
                    Payload: new AdminEnrichmentPayload(executionLease, details, decision, accessResult.Value, elapsedMs),
                    LatencyMs: elapsedMs,
                    Signal: TransportSignalKind.Clean,
                    EnqueuedAtUtc: executionLease.FirstObservedAtUtc.Primitive,
                    Lane: executionLease.Lane));
        }
        finally
        {
            runtime.DecrementWorkers();
        }
    }

    private StageExecutionOutcome<AdminEnrichmentPayload> Defer(
        WorkLease work,
        TimeSpan delay,
        TransportSignalKind signal) =>
        new(
            Payload: null,
            LatencyMs: NonNegativeLong.Zero,
            Signal: signal,
            ShouldDefer: PlainBool.True,
            RetryAtUtc: UtcInstant.From(_clock.GetUtcNow().Add(delay)),
            EnqueuedAtUtc: work.FirstObservedAtUtc.Primitive,
            Lane: work.Lane);

    private static Dictionary<SourceId, ISourceEnrichment> BuildMap(IEnumerable<ISourceEnrichment> services)
    {
        var map = new Dictionary<SourceId, ISourceEnrichment>();
        foreach (var service in services)
        {
            map[service.Source] = service;
        }

        return map;
    }
}

/// <summary>
/// Thin Stage-4 durable commit sink adapter delegating to <see cref="AdminIngestionStore.CommitAsync"/>
/// (which serializes through <c>SqliteWriteBarrier</c> with <c>BEGIN IMMEDIATE</c>).
/// The kernel releases the Flink <see cref="CreditToken"/> strictly after this method returns.
/// </summary>
public sealed class AdminCommitSinkAdapter(
    AdminIngestionStore store,
    SourceRuntimeCollection runtimes,
    TimeProvider? clock = null) : IWorkCommitSink<WorkLease, AdminEnrichmentPayload, CommitOutcome>
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <inheritdoc />
    public async ValueTask<Result<CommitOutcome>> EnqueueCommitAsync(
        WorkLease work,
        AdminEnrichmentPayload result,
        CreditToken credit,
        CancellationToken ct)
    {
        _ = work;
        _ = credit;
        var commit = await store.CommitAsync(
            result.ExecutionLease,
            result.Details,
            result.Decision,
            result.AuthMode,
            ct).ConfigureAwait(false);

        var runtime = runtimes.For(result.ExecutionLease.Source);
        if (!commit.Fenced.Value)
        {
            if (commit.EnrichmentFailed.Value)
            {
                var errorCode = FailureCode.From(IngestionErrors.DetailsIncomplete().Code);
                runtime.MarkError(errorCode);
                await store.UpdateSourceErrorAsync(result.ExecutionLease.Source, errorCode, ct).ConfigureAwait(false);
            }
            else
            {
                runtime.MarkSuccess(UtcTimestamp.Now(_clock), discovery: PlainBool.False);
                await store.UpdateSourceErrorAsync(result.ExecutionLease.Source, null, ct).ConfigureAwait(false);
            }
        }

        return Result<CommitOutcome>.Ok(commit);
    }
}
