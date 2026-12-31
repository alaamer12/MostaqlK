using MostaqlK.Admin.Infrastructure.Memory;
using MostaqlK.Core;
using MostaqlK.Core.Business;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Ingestion;

public sealed class IngestionProcessor(
    AdminIngestionStore store,
    SourceRegistry registry,
    IEnumerable<ISourceEnrichment> enrichments,
    ISettingsRepository settings,
    PlatformEnablement enablement,
    SourceRuntimeCollection runtimes,
    SourceAccessPolicy access,
    IngestionWorkSignal signal,
    ILogger<IngestionProcessor> logger,
    IMemoryGovernor? governor = null,
    TimeSpan? heartbeatInterval = null,
    TimeProvider? clock = null)
{
    public const int MaxBatchSize = 100;

    private readonly Dictionary<SourceId, ISourceEnrichment> _enrichments = BuildMap(enrichments);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private int _sourceCursor = -1;

    public async Task<NonNegativeInt> ProcessBatchAsync(PositiveInt maxItems, CancellationToken cancellationToken)
    {
        var limit = Math.Clamp(maxItems.Value, 1, MaxBatchSize);
        var processed = 0;
        while (processed < limit)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var claimed = await ProcessOneAsync(cancellationToken);
            if (claimed.Value == 0)
            {
                break;
            }

            processed++;
        }

        return NonNegativeInt.From(PlainInt.From(processed));
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "per-item failures are classified, recorded in telemetry/runtime status, and transitioned to retryable or failed lease state")]
    public async Task<NonNegativeInt> ProcessOneAsync(CancellationToken cancellationToken)
    {
        if (!signal.IsAcceptingWork.Value || !settings.GetGlobal(SettingsKeys.IsPollingActive, true))
        {
            return NonNegativeInt.Zero;
        }

        var sources = registry.All.Select(descriptor => descriptor.Id).ToArray();
        if (sources.Length == 0)
        {
            return NonNegativeInt.Zero;
        }

        for (var attempt = 0; attempt < sources.Length; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = NextSource(sources);
            if (!enablement.IsEnabled(source).Value)
            {
                continue;
            }

            if (governor?.Snapshot().HardPressure.Value == true)
            {
                continue;
            }

            var runtime = runtimes.For(source);
            var now = UtcTimestamp.Now(_clock);
            runtime.Rate.MaybeRecover(now);
            // Lease-or-Yield: never claim or release DB leases for a backed-off or zero-budget source.
            if (runtime.Rate.IsBackingOff.Value || !runtime.Rate.HasWorkBudget.Value)
            {
                continue;
            }

            var lanes = await store.GetDueWorkLanesAsync(source, now, cancellationToken);
            var lane = runtime.Scheduler.SelectLane(lanes, now);
            if (lane is null)
            {
                continue;
            }

            var lease = await store.ClaimNextAsync(source, lane.Value, cancellationToken);
            if (lease is null)
            {
                runtime.Scheduler.NoteLaneEmpty(lane.Value);
                continue;
            }

            runtime.IncrementWorkers();
            WorkLease? executionLease = null;
            CancellationTokenSource? heartbeatCts = null;
            Task? heartbeatTask = null;
            try
            {
                if (!signal.IsAcceptingWork.Value || !settings.GetGlobal(SettingsKeys.IsPollingActive, true))
                {
                    await TryReleaseAsync(lease, IngestionErrors.Paused(), TimeSpan.FromSeconds(30), cancellationToken);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                if (!enablement.IsEnabled(source).Value)
                {
                    await TryReleaseAsync(lease, IngestionErrors.Disabled(), TimeSpan.FromSeconds(30), cancellationToken);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                if (runtime.Rate.IsBackingOff.Value)
                {
                    var error = IngestionErrors.RateBudgetExhausted();
                    runtime.MarkError(FailureCode.From(error.Code));
                    await TryReleaseAsync(lease, error, runtime.Rate.Backoff, cancellationToken);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                if (!_enrichments.TryGetValue(source, out var enrichment))
                {
                    var error = IngestionErrors.SourceUnknown(source.AsPlain());
                    runtime.MarkError(FailureCode.From(error.Code));
                    await TryReleaseAsync(lease, error, TimeSpan.FromMinutes(10), cancellationToken);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                var accessResult = await access.PrepareAsync(source, cancellationToken);
                if (accessResult.IsError.Value)
                {
                    runtime.MarkError(FailureCode.From(accessResult.Error.Code));
                    await TryReleaseAsync(
                        lease,
                        accessResult.Error,
                        TimeSpan.FromMinutes(10),
                        cancellationToken);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                if (!runtime.Rate.HasWorkBudget.Value)
                {
                    var error = IngestionErrors.RateBudgetExhausted();
                    runtime.MarkError(FailureCode.From(error.Code));
                    await TryReleaseAsync(lease, error, TimeSpan.FromMinutes(1), cancellationToken);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                await runtime.Rate.WaitForWorkAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (!enablement.IsEnabled(source).Value)
                {
                    await TryReleaseAsync(lease, IngestionErrors.Disabled(), TimeSpan.FromSeconds(30), cancellationToken);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                if (!signal.IsAcceptingWork.Value || !settings.GetGlobal(SettingsKeys.IsPollingActive, true))
                {
                    await TryReleaseAsync(lease, IngestionErrors.Paused(), TimeSpan.FromSeconds(30), cancellationToken);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                accessResult = await access.PrepareAsync(source, cancellationToken);
                if (accessResult.IsError.Value)
                {
                    runtime.MarkError(FailureCode.From(accessResult.Error.Code));
                    await TryReleaseAsync(
                        lease,
                        accessResult.Error,
                        TimeSpan.FromMinutes(10),
                        cancellationToken);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                executionLease = await store.StartWorkExecutionAsync(lease, cancellationToken);
                if (executionLease is null)
                {
                    logger.LogWarning(
                        "Discarded stale ingestion lease for {Source}/{ProjectId} before network access.",
                        source.ToString(),
                        lease.ProjectId.Primitive.Value);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                heartbeatTask = RenewLeaseHeartbeatAsync(executionLease, heartbeatCts);
                var startedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                var result = await enrichment.EnrichAsync(
                    new SourceProjectId(source, executionLease.ProjectId),
                    heartbeatCts.Token);
                var latencyMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(startedTicks).TotalMilliseconds;
                if (result.IsError.Value)
                {
                    var assessment = HttpFailurePolicy.ClassifyTransport(result.Error);
                    var rateLimited = PlainBool.From(assessment.Signal == TransportSignalKind.RateLimited429);
                    var missing = PlainBool.From(assessment.Signal == TransportSignalKind.Missing);
                    await TryRecordTelemetryAsync(
                        source,
                        NonEmptyString.From(PlainString.From("enrichment_http")),
                        LowercaseString.FromNormalized(PlainString.From(rateLimited.Value ? "warn" : "error")),
                        PlainString.From(System.Text.Json.JsonSerializer.Serialize(new
                        {
                            status = rateLimited.Value ? 429 : (missing.Value ? 404 : 500),
                            latency_ms = latencyMs,
                            error_code = result.Error.Code.Value
                        })),
                        cancellationToken);
                    if (rateLimited.Value)
                    {
                        runtime.Rate.OnRateLimited();
                        runtime.Scheduler.FreezeColdLane(runtime.Rate.Backoff);
                        await store.UpdateSourcePolicyAsync(
                            source,
                            runtime.Rate.EffectiveRpm,
                            runtime.Rate.RateLimitedUntilUtc
                                ?? UtcTimestamp.From(UtcInstant.From(_clock.GetUtcNow().Add(runtime.Rate.Backoff))),
                            cancellationToken);
                    }

                    runtime.MarkError(FailureCode.From(result.Error.Code));
                    await TryFailAsync(
                        executionLease,
                        result.Error,
                        terminal: PlainBool.False,
                        missing,
                        rateLimited.Value ? runtime.Rate.Backoff : null,
                        cancellationToken);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                var observedNow = UtcTimestamp.Now(_clock);
                runtime.Rate.OnSuccess(observedNow);
                var details = result.Value;
                if (details.Source != source || details.ProjectId != executionLease.ProjectId)
                {
                    var error = IngestionErrors.SourceIdentityMismatch(source, details.Source);
                    runtime.MarkError(FailureCode.From(error.Code));
                    await TryFailAsync(executionLease, error, terminal: PlainBool.True, missing: PlainBool.False, null, cancellationToken);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                details.Source = source;
                details.Owner.Source = source;
                if (details.DiscoveredAt == default)
                {
                    details.DiscoveredAt = executionLease.FirstObservedAtUtc;
                }

                var dueCount = await store.GetDueLifecycleCountAsync(source, observedNow, cancellationToken);
                var effectiveWorkRpm = NonNegativeDouble.From(
                    PlainDouble.From(Math.Max(0.5, runtime.Rate.EffectiveRpm.Value - 1.0)));
                var decision = LifecyclePolicy.Compute(
                    runtime.Descriptor,
                    executionLease,
                    details,
                    observedNow,
                    dueCount,
                    runtime.Settings,
                    effectiveWorkRpm);
                var commit = await store.CommitAsync(executionLease, details, decision, accessResult.Value, cancellationToken);
                if (commit.Fenced.Value)
                {
                    logger.LogWarning(
                        "Discarded stale ingestion result for {Source}/{ProjectId}; fencing token no longer matches.",
                        source.ToString(),
                        lease.ProjectId.Primitive.Value);
                    return NonNegativeInt.From(PlainInt.From(1));
                }

                if (commit.EnrichmentFailed.Value)
                {
                    var error = IngestionErrors.DetailsIncomplete();
                    var errorCode = FailureCode.From(error.Code);
                    runtime.MarkError(errorCode);
                    await store.UpdateSourceErrorAsync(source, errorCode, cancellationToken);
                }
                else
                {
                    runtime.MarkSuccess(UtcTimestamp.Now(_clock), discovery: PlainBool.False);
                    await store.UpdateSourceErrorAsync(source, null, cancellationToken);
                }

                await TryRecordTelemetryAsync(
                    source,
                    NonEmptyString.From(PlainString.From("enrichment_http")),
                    LowercaseString.FromNormalized(PlainString.From(commit.EnrichmentFailed.Value ? "warn" : "info")),
                    PlainString.From(System.Text.Json.JsonSerializer.Serialize(new
                    {
                        status = 200,
                        latency_ms = latencyMs,
                        title_missing = string.IsNullOrWhiteSpace(details.Title.Primitive.Value),
                        budget_missing = details.Budget is null,
                        skills_missing = details.Skills.Count == 0,
                        proposals_missing = details.ProposalCount.Primitive.Value <= 0 && string.IsNullOrWhiteSpace(details.ProposalCountText.Value)
                    })),
                    cancellationToken);

                signal.Pulse();
                return NonNegativeInt.From(PlainInt.From(1));
            }
            catch (OperationCanceledException)
            {
                if (executionLease is null)
                {
                    await TryReleaseAsync(lease, IngestionErrors.Cancelled(), TimeSpan.FromSeconds(5), CancellationToken.None);
                }
                else
                {
                    await TryFailAsync(
                        executionLease,
                        IngestionErrors.Cancelled(),
                        terminal: PlainBool.False,
                        missing: PlainBool.False,
                        TimeSpan.FromSeconds(5),
                        CancellationToken.None);
                }

                throw;
            }
            catch (Exception ex)
            {
                var error = IngestionErrors.EnrichmentFailed(ex);
                runtime.MarkError(FailureCode.From(error.Code));
                logger.LogWarning(
                    ex,
                    "Ingestion worker retained {Source}/{ProjectId} as retryable after {ErrorCode}.",
                    source.ToString(),
                    lease.ProjectId.Primitive.Value,
                    error.Code.Value);
                if (executionLease is null)
                {
                    await TryReleaseAsync(lease, error, TimeSpan.FromMinutes(1), CancellationToken.None);
                }
                else
                {
                    await TryFailAsync(executionLease, error, terminal: PlainBool.False, missing: PlainBool.False, null, CancellationToken.None);
                }

                return NonNegativeInt.From(PlainInt.From(1));
            }
            finally
            {
                if (heartbeatCts is not null)
                {
                    await heartbeatCts.CancelAsync().ConfigureAwait(false);
                    if (heartbeatTask is not null)
                    {
                        try
                        {
                            await heartbeatTask;
                        }
                        catch (OperationCanceledException)
                        {
                        }
                    }

                    heartbeatCts.Dispose();
                }

                runtime.DecrementWorkers();
            }
        }

        return NonNegativeInt.Zero;
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "cancellation exits the lease heartbeat loop cleanly when the lease token is revoked or worker stops")]
    private async Task RenewLeaseHeartbeatAsync(
        WorkLease lease,
        CancellationTokenSource heartbeatCts)
    {
        using var timer = new PeriodicTimer(heartbeatInterval ?? TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(heartbeatCts.Token))
            {
                if (!(await store.RenewWorkLeaseAsync(lease, heartbeatCts.Token)).Value)
                {
                    logger.LogWarning(
                        "Ingestion lease for {Source}/{ProjectId} could not be renewed; cancelling execution before commit.",
                        lease.Source.ToString(),
                        lease.ProjectId.Primitive.Value);
                    await heartbeatCts.CancelAsync().ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (heartbeatCts.IsCancellationRequested)
        {
        }
    }

    private SourceId NextSource(IReadOnlyList<SourceId> sources)
    {
        var cursor = Interlocked.Increment(ref _sourceCursor);
        return sources[(int)((uint)cursor % (uint)sources.Count)];
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "checkpoint failures are logged as Warning; lease expiry recovers the row")]
    private async Task TryFailAsync(
        WorkLease lease,
        DomainError error,
        PlainBool terminal,
        PlainBool missing,
        TimeSpan? retryDelay,
        CancellationToken cancellationToken)
    {
        try
        {
            await store.MarkFailureAsync(lease, error, terminal, missing, retryDelay, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Could not checkpoint ingestion failure for {Source}/{ProjectId}; lease expiry will recover it ({ErrorCode}).",
                lease.Source.ToString(),
                lease.ProjectId.Primitive.Value,
                error.Code.Value);
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "release failures are logged as Warning; lease expiry recovers the row")]
    private async Task TryReleaseAsync(
        WorkLease lease,
        DomainError error,
        TimeSpan retryDelay,
        CancellationToken cancellationToken)
    {
        try
        {
            await store.ReleaseLeaseAsync(lease, error, retryDelay, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Could not release ingestion lease for {Source}/{ProjectId}; lease expiry will recover it ({ErrorCode}).",
                lease.Source.ToString(),
                lease.ProjectId.Primitive.Value,
                error.Code.Value);
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "telemetry writes are best-effort and logged at Debug without failing ingestion commits")]
    private async Task TryRecordTelemetryAsync(
        SourceId source,
        NonEmptyString eventType,
        LowercaseString severity,
        PlainString payloadJson,
        CancellationToken cancellationToken)
    {
        try
        {
            await store.RecordTelemetryEventAsync(source, eventType, severity, payloadJson, cancellationToken);
        }
        catch (Exception exception)
        {
            // Telemetry logging is best-effort and must never fail ingestion commits.
            logger.LogDebug(exception, "Telemetry event write failed; continuing.");
        }
    }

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
