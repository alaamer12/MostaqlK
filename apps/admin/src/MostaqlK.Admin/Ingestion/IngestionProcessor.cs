using MostaqlK.Admin.Infrastructure.Memory;
using MostaqlK.Core;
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
    TimeSpan? heartbeatInterval = null)
{
    public const int MaxBatchSize = 100;

    private readonly Dictionary<SourceId, ISourceEnrichment> _enrichments = BuildMap(enrichments);
    private int _sourceCursor = -1;

    public async Task<int> ProcessBatchAsync(int maxItems, CancellationToken cancellationToken)
    {
        var limit = Math.Clamp(maxItems, 1, MaxBatchSize);
        var processed = 0;
        while (processed < limit)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var claimed = await ProcessOneAsync(cancellationToken);
            if (claimed == 0)
            {
                break;
            }

            processed++;
        }

        return processed;
    }

    public async Task<int> ProcessOneAsync(CancellationToken cancellationToken)
    {
        if (!signal.IsAcceptingWork.Value || !settings.GetGlobal(SettingsKeys.IsPollingActive, true))
        {
            return 0;
        }

        var sources = registry.All.Select(descriptor => descriptor.Id).ToArray();
        if (sources.Length == 0)
        {
            return 0;
        }

        for (var attempt = 0; attempt < sources.Length; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = NextSource(sources);
            if (!enablement.IsEnabled(source))
            {
                continue;
            }

            if (governor?.Snapshot().HardPressure == true)
            {
                continue;
            }

            var runtime = runtimes.For(source);
            runtime.Rate.MaybeRecover(DateTimeOffset.UtcNow);
            var now = DateTimeOffset.UtcNow;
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
                    return 1;
                }

                if (!enablement.IsEnabled(source))
                {
                    await TryReleaseAsync(lease, IngestionErrors.Disabled(), TimeSpan.FromSeconds(30), cancellationToken);
                    return 1;
                }

                if (runtime.Rate.IsBackingOff)
                {
                    var error = IngestionErrors.RateBudgetExhausted();
                    runtime.MarkError(error.Code);
                    await TryReleaseAsync(lease, error, runtime.Rate.Backoff, cancellationToken);
                    return 1;
                }

                if (!_enrichments.TryGetValue(source, out var enrichment))
                {
                    var error = IngestionErrors.SourceUnknown(source.ToString());
                    runtime.MarkError(error.Code);
                    await TryReleaseAsync(lease, error, TimeSpan.FromMinutes(10), cancellationToken);
                    return 1;
                }

                var accessResult = await access.PrepareAsync(source, PlainBool.True, cancellationToken);
                if (accessResult.IsError)
                {
                    runtime.MarkError(accessResult.Error.Code);
                    await TryReleaseAsync(
                        lease,
                        accessResult.Error,
                        TimeSpan.FromMinutes(10),
                        cancellationToken);
                    return 1;
                }

                if (!runtime.Rate.HasWorkBudget)
                {
                    var error = IngestionErrors.RateBudgetExhausted();
                    runtime.MarkError(error.Code);
                    await TryReleaseAsync(lease, error, TimeSpan.FromMinutes(1), cancellationToken);
                    return 1;
                }

                await runtime.Rate.WaitForWorkAsync(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (!enablement.IsEnabled(source))
                {
                    await TryReleaseAsync(lease, IngestionErrors.Disabled(), TimeSpan.FromSeconds(30), cancellationToken);
                    return 1;
                }

                if (!signal.IsAcceptingWork.Value || !settings.GetGlobal(SettingsKeys.IsPollingActive, true))
                {
                    await TryReleaseAsync(lease, IngestionErrors.Paused(), TimeSpan.FromSeconds(30), cancellationToken);
                    return 1;
                }

                accessResult = await access.PrepareAsync(source, PlainBool.True, cancellationToken);
                if (accessResult.IsError)
                {
                    runtime.MarkError(accessResult.Error.Code);
                    await TryReleaseAsync(
                        lease,
                        accessResult.Error,
                        TimeSpan.FromMinutes(10),
                        cancellationToken);
                    return 1;
                }

                executionLease = await store.StartWorkExecutionAsync(lease, cancellationToken);
                if (executionLease is null)
                {
                    logger.LogWarning(
                        "Discarded stale ingestion lease for {Source}/{ProjectId} before network access.",
                        source.ToString(),
                        lease.ProjectId);
                    return 1;
                }

                heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                heartbeatTask = RenewLeaseHeartbeatAsync(executionLease, heartbeatCts);
                var startedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                var result = await enrichment.EnrichAsync(
                    new SourceProjectId(source, executionLease.ProjectId),
                    heartbeatCts.Token);
                var latencyMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(startedTicks).TotalMilliseconds;
                if (result.IsError)
                {
                    var (rateLimited, missing) = HttpFailureClassifier.Classify(result.Error);
                    await TryRecordTelemetryAsync(
                        source,
                        "enrichment_http",
                        rateLimited ? "warn" : "error",
                        System.Text.Json.JsonSerializer.Serialize(new
                        {
                            status = rateLimited ? 429 : (missing ? 404 : 500),
                            latency_ms = latencyMs,
                            error_code = result.Error.Code
                        }),
                        cancellationToken);
                    if (rateLimited)
                    {
                        runtime.Rate.OnRateLimited();
                        runtime.Scheduler.FreezeColdLane(runtime.Rate.Backoff);
                        await store.UpdateSourcePolicyAsync(
                            source,
                            runtime.Rate.EffectiveRpm,
                            runtime.Rate.RateLimitedUntilUtc
                                ?? DateTimeOffset.UtcNow.Add(runtime.Rate.Backoff),
                            cancellationToken);
                    }

                    runtime.MarkError(result.Error.Code);
                    await TryFailAsync(
                        executionLease,
                        result.Error,
                        terminal: false,
                        missing,
                        rateLimited ? runtime.Rate.Backoff : null,
                        cancellationToken);
                    return 1;
                }

                runtime.Rate.OnSuccess(DateTimeOffset.UtcNow);
                var details = result.Value;
                if (details.Source != source || details.ProjectId != executionLease.ProjectId)
                {
                    var error = IngestionErrors.SourceIdentityMismatch(source, details.Source);
                    runtime.MarkError(error.Code);
                    await TryFailAsync(executionLease, error, terminal: true, missing: false, null, cancellationToken);
                    return 1;
                }

                details.Source = source;
                details.Owner.Source = source;
                if (details.DiscoveredAt == default)
                {
                    details.DiscoveredAt = executionLease.FirstObservedAtUtc;
                }

                var dueCount = await store.GetDueLifecycleCountAsync(source, DateTimeOffset.UtcNow, cancellationToken);
                var decision = LifecyclePolicy.Compute(
                    runtime.Descriptor,
                    executionLease,
                    details,
                    DateTimeOffset.UtcNow,
                    dueCount,
                    runtime.Settings);
                var commit = await store.CommitAsync(executionLease, details, decision, accessResult.Value.Value, cancellationToken);
                if (commit.Fenced)
                {
                    logger.LogWarning(
                        "Discarded stale ingestion result for {Source}/{ProjectId}; fencing token no longer matches.",
                        source.ToString(),
                        lease.ProjectId);
                    return 1;
                }

                if (commit.EnrichmentFailed)
                {
                    var error = IngestionErrors.DetailsIncomplete();
                    runtime.MarkError(error.Code);
                    await store.UpdateSourceErrorAsync(source, error.Code, cancellationToken);
                }
                else
                {
                    runtime.MarkSuccess(DateTimeOffset.UtcNow, discovery: false);
                    await store.UpdateSourceErrorAsync(source, null, cancellationToken);
                }

                await TryRecordTelemetryAsync(
                    source,
                    "enrichment_http",
                    commit.EnrichmentFailed ? "warn" : "info",
                    System.Text.Json.JsonSerializer.Serialize(new
                    {
                        status = 200,
                        latency_ms = latencyMs,
                        title_missing = string.IsNullOrWhiteSpace(details.Title),
                        budget_missing = string.IsNullOrWhiteSpace(details.Budget),
                        skills_missing = details.Skills.Count == 0,
                        proposals_missing = details.ProposalCount <= 0 && string.IsNullOrWhiteSpace(details.ProposalCountText)
                    }),
                    cancellationToken);

                signal.Pulse();
                return 1;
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
                        terminal: false,
                        missing: false,
                        TimeSpan.FromSeconds(5),
                        CancellationToken.None);
                }

                throw;
            }
            catch (Exception ex)
            {
                var error = IngestionErrors.EnrichmentFailed(ex);
                runtime.MarkError(error.Code);
                logger.LogWarning(
                    "Ingestion worker retained {Source}/{ProjectId} as retryable after {ErrorCode}.",
                    source.ToString(),
                    lease.ProjectId,
                    error.Code);
                if (executionLease is null)
                {
                    await TryReleaseAsync(lease, error, TimeSpan.FromMinutes(1), CancellationToken.None);
                }
                else
                {
                    await TryFailAsync(executionLease, error, terminal: false, missing: false, null, CancellationToken.None);
                }

                return 1;
            }
            finally
            {
                if (heartbeatCts is not null)
                {
                    heartbeatCts.Cancel();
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

        return 0;
    }

    private async Task RenewLeaseHeartbeatAsync(
        WorkLease lease,
        CancellationTokenSource heartbeatCts)
    {
        using var timer = new PeriodicTimer(heartbeatInterval ?? TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(heartbeatCts.Token))
            {
                if (!await store.RenewWorkLeaseAsync(lease, heartbeatCts.Token))
                {
                    logger.LogWarning(
                        "Ingestion lease for {Source}/{ProjectId} could not be renewed; cancelling execution before commit.",
                        lease.Source.ToString(),
                        lease.ProjectId);
                    heartbeatCts.Cancel();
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

    private async Task TryFailAsync(
        WorkLease lease,
        DomainError error,
        bool terminal,
        bool missing,
        TimeSpan? retryDelay,
        CancellationToken cancellationToken)
    {
        try
        {
            await store.MarkFailureAsync(lease, error, terminal, missing, retryDelay, cancellationToken);
        }
        catch (Exception)
        {
            logger.LogWarning(
                "Could not checkpoint ingestion failure for {Source}/{ProjectId}; lease expiry will recover it ({ErrorCode}).",
                lease.Source.ToString(),
                lease.ProjectId,
                error.Code);
        }
    }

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
        catch (Exception)
        {
            logger.LogWarning(
                "Could not release ingestion lease for {Source}/{ProjectId}; lease expiry will recover it ({ErrorCode}).",
                lease.Source.ToString(),
                lease.ProjectId,
                error.Code);
        }
    }

    private async Task TryRecordTelemetryAsync(
        SourceId source,
        string eventType,
        string severity,
        string payloadJson,
        CancellationToken cancellationToken)
    {
        try
        {
            await store.RecordTelemetryEventAsync(source, eventType, severity, payloadJson, cancellationToken);
        }
        catch (Exception)
        {
            // Telemetry logging is best-effort and must never fail ingestion commits.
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
