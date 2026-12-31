using System.Collections.Concurrent;
using Hangfire;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Jobs;
using MostaqlK.Admin.Security;
using MostaqlK.Core;
using MostaqlK.Core.Business;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Pipeline;
using MostaqlK.Services.Pipeline.DiffEngine;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using AdminPipelineStatus = MostaqlK.Admin.Contracts.PipelineStatus;
using AdminSourcePipelineStatus = MostaqlK.Admin.Contracts.SourcePipelineStatus;
using DiffEngine = MostaqlK.Services.Pipeline.DiffEngine.DiffEngine;

[assembly: HostingStartup(typeof(MostaqlK.Admin.Services.PipelineCoordinatorHostingStartup))]

namespace MostaqlK.Admin.Services;

public sealed class PipelineCoordinator : IPipelineCoordinator, IIngestionJobDispatcher, IHostedService
{
    private readonly AdminIngestionStore _store;
    private readonly SourceRegistry _registry;
    private readonly ISettingsRepository _settings;
    private readonly PlatformEnablement _enablement;
    private readonly SourceRuntimeCollection _runtimes;
    private readonly SourceAccessPolicy _access;
    private readonly IngestionWorkSignal _signal;
    private readonly IBackgroundJobClient _jobs;
    private readonly IAdminAuditService _audit;
    private readonly DiffEngine _diffEngine;
    private readonly Dictionary<SourceId, ISourceDiscovery> _discoveries;
    private readonly ILogger<PipelineCoordinator> _logger;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _manualRunGate = new(1, 1);
    private readonly ConcurrentDictionary<SourceId, DwrrScheduler> _lifecycleSchedulers = new();

    public PipelineCoordinator(
        AdminIngestionStore store,
        SourceRegistry registry,
        IProjectRepository projects,
        IEnumerable<ISourceDiscovery> discoveries,
        ISettingsRepository settings,
        PlatformEnablement enablement,
        SourceRuntimeCollection runtimes,
        SourceAccessPolicy access,
        IngestionWorkSignal signal,
        IBackgroundJobClient jobs,
        IAdminAuditService audit,
        ILogger<PipelineCoordinator> logger,
        TimeProvider? clock = null)
    {
        _store = store;
        _registry = registry;
        _settings = settings;
        _enablement = enablement;
        _runtimes = runtimes;
        _access = access;
        _signal = signal;
        _jobs = jobs;
        _audit = audit;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
        _diffEngine = new DiffEngine(
            new SqliteCommittedProvider(projects),
            new AdminWorkKnownStateProvider(store));
        _discoveries = discoveries.ToDictionary(service => service.Source, service => service);
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "persistence failures map to IngestionErrors.PersistenceFailed returned via Result")]
    public async Task<Result<AdminPipelineStatus>> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _runtimes.RefreshFromSettings();
            var snapshots = await _store.GetSourceSnapshotsAsync(cancellationToken);
            var bySource = snapshots.ToDictionary(snapshot => snapshot.Source);
            var isRunning = PlainBool.From(_signal.IsAcceptingWork.Value && _settings.GetGlobal(SettingsKeys.IsPollingActive, true));
            var sources = new List<AdminSourcePipelineStatus>();
            UtcTimestamp? lastSuccess = null;
            FailureCode? lastError = null;

#pragma warning disable S3267 // The loop accumulates three outputs (rows, lastSuccess, lastError) that no single LINQ pass expresses.
            foreach (var descriptor in _registry.All)
            {
                var runtime = _runtimes.For(descriptor.Id);
                bySource.TryGetValue(descriptor.Id, out var snapshot);
                var enabled = _enablement.IsEnabled(descriptor.Id);
                var activeWorkers = runtime.ActiveWorkers;
                var discoveryActive = snapshot?.DiscoveryLeaseUntilUtc is { } leaseUntil && leaseUntil.Primitive.Value > _clock.GetUtcNow();
                var sourceSuccess = runtime.LastSuccessUtc ?? snapshot?.LastSuccessAtUtc;
                var sourceError = runtime.LastErrorCode ?? snapshot?.LastErrorCode;
                sources.Add(new AdminSourcePipelineStatus(
                    Source: descriptor.Id,
                    Enabled: enabled,
                    IsPolling: PlainBool.From(activeWorkers.Value > 0 || discoveryActive),
                    QueueDepth: snapshot?.QueueDepth ?? NonNegativeInt.Zero,
                    ActiveWorkers: activeWorkers,
                    RequestsPerMinute: runtime.Rate.EffectiveRpm,
                    LastScanUtc: runtime.LastDiscoveryUtc ?? snapshot?.LastDiscoveryAtUtc,
                    LastErrorCode: sourceError));

                if (sourceSuccess is { } success && (lastSuccess is null || success.Primitive.Value > lastSuccess.Value.Primitive.Value))
                {
                    lastSuccess = success;
                }

                lastError ??= sourceError;
            }
#pragma warning restore S3267

            return Result<AdminPipelineStatus>.Ok(new AdminPipelineStatus(
                isRunning,
                _runtimes.ConfiguredWorkers,
                NonNegativeInt.From(PlainInt.From(sources.Sum(source => source.ActiveWorkers.Value))),
                NonNegativeInt.From(PlainInt.From(sources.Sum(source => source.QueueDepth.Value))),
                NonNegativeDouble.From(PlainDouble.From(sources.Where(source => source.Enabled.Value).Sum(source => source.RequestsPerMinute.Value))),
                lastSuccess,
                lastError,
                sources));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result<AdminPipelineStatus>.Err(IngestionErrors.PersistenceFailed(ex));
        }
    }

    public Task<IReadOnlyList<SourceOperationalSnapshot>> GetSourceOperationalSnapshotsAsync(
        CancellationToken cancellationToken = default) =>
        _store.GetSourceSnapshotsAsync(cancellationToken);

    [ErrorOutcome(ErrorOutcome.Handled, Label = "startup recovery failures are logged as Warning; durable runs remain queued for retry")]
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RecoverManualRunsAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Startup manual-run recovery did not complete; durable runs remain queued for retry ({ErrorType}).",
                exception.GetType().Name);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task<PlainBool> RecoverManualRunsAsync(CancellationToken cancellationToken = default)
    {
        await _manualRunGate.WaitAsync(cancellationToken);
        try
        {
            await _store.RecoverInterruptedRunsAsync(cancellationToken);
            var pendingRuns = await _store.GetQueuedManualPipelineRunsAsync(cancellationToken);
            var recovered = true;
            foreach (var run in pendingRuns)
            {
                var result = await EnsureManualRunScheduledAsync(run, run.Source, cancellationToken);
                if (result.IsError.Value)
                {
                    recovered = false;
                    _logger.LogWarning(
                        "Manual pipeline run {LogicalRunKey} remains queued after recovery with {ErrorCode}.",
                        run.LogicalRunKey,
                        result.Error.Code.Value);
                }
            }

            return PlainBool.From(recovered);
        }
        finally
        {
            _manualRunGate.Release();
        }
    }

    public async Task<Result<OperationReference>> RunNowAsync(
        SourceId? source,
        CancellationToken cancellationToken = default)
    {
        await _manualRunGate.WaitAsync(cancellationToken);
        try
        {
            return await RunNowCoreAsync(source, cancellationToken);
        }
        finally
        {
            _manualRunGate.Release();
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "enqueue failures are logged, marked failed on the durable run, and returned via Result")]
    private async Task<Result<OperationReference>> RunNowCoreAsync(
        SourceId? source,
        CancellationToken cancellationToken)
    {
        if (source is { } requested && !_registry.Contains(requested).Value)
        {
            return Result<OperationReference>.Err(IngestionErrors.SourceUnknown(PlainString.From(requested.ToString())));
        }

        JobRunSnapshot? manualRun = null;
        try
        {
            var run = await _store.CreateManualRunAsync(NonEmptyString.From(PlainString.From("pipeline")), source, cancellationToken);
            manualRun = run;
            if (run.Status != JobRunStatus.Queued)
            {
                return Result<OperationReference>.Ok(new OperationReference(run.LogicalRunKey, run.Status, run.CreatedAtUtc));
            }

            var scheduled = await EnsureManualRunScheduledAsync(run, source, cancellationToken);
            if (scheduled.IsError.Value)
            {
                return Result<OperationReference>.Err(scheduled.Error);
            }

            var persisted = await _store.GetRunAsync(run.LogicalRunKey, cancellationToken);
            return Result<OperationReference>.Ok(new OperationReference(
                run.LogicalRunKey,
                persisted?.Status ?? JobRunStatus.Queued,
                run.CreatedAtUtc));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var error = IngestionErrors.EnqueueFailed(ex);
            if (manualRun is not null)
            {
                await _store.MarkRunEnqueueFailedAsync(
                    manualRun.LogicalRunKey,
                    ToFailureCode(error) ?? FailureCode.From(PlainString.From("ENQUEUE_FAILED")),
                    CancellationToken.None);
            }

            _logger.LogWarning(ex, "Manual pipeline enqueue failed with {ErrorCode}.", error.Code.Value);
            return Result<OperationReference>.Err(error);
        }
    }

    /// <summary>
    /// Operator seam: request expedited enrichment for one known project. The request only
    /// re-orders existing queue state — lane scheduling, rate budgets, enablement, and lease
    /// fencing all still apply, so "now" means the next available slot, never a bypass.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "unknown or disabled sources return explicit IngestionErrors via Result")]
    public async Task<Result<EnrichmentRequestOutcome>> RequestProjectEnrichmentAsync(
        SourceId source,
        SiteProjectId siteProjectId,
        CancellationToken cancellationToken = default)
    {
        if (!_registry.Contains(source).Value)
        {
            return Result<EnrichmentRequestOutcome>.Err(IngestionErrors.SourceUnknown(PlainString.From(source.ToString())));
        }

        if (!_enablement.IsEnabled(source).Value)
        {
            return Result<EnrichmentRequestOutcome>.Err(IngestionErrors.Disabled());
        }

        var key = new SourceProjectId(source, siteProjectId);
        var outcome = await _store.RequestEnrichmentAsync(key, WorkPriority.Expedited, cancellationToken);
        if (outcome == EnrichmentRequestOutcome.Requested)
        {
            _signal.Pulse(_runtimes.ConfiguredWorkers);
            await _audit.RecordAsync(
                "enrichment.request",
                key.ToString(),
                "success",
                payload: new { source = source.ToString(), siteProjectId = siteProjectId.Primitive.Value, priority = nameof(WorkPriority.Expedited) },
                cancellationToken: cancellationToken);
        }

        return Result<EnrichmentRequestOutcome>.Ok(outcome);
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "audit and enqueue failures mark the durable run failed and return IngestionErrors via Result")]
    private async Task<Result<bool>> EnsureManualRunScheduledAsync(
        JobRunSnapshot run,
        SourceId? source,
        CancellationToken cancellationToken)
    {
        try
        {
            await _audit.RecordAsync(
                "pipeline.run",
                run.LogicalRunKey.ToString(),
                "attempt",
                payload: new { source },
                cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            var error = IngestionErrors.AuditFailed(exception);
            await _store.MarkRunEnqueueFailedAsync(
                run.LogicalRunKey,
                ToFailureCode(error) ?? FailureCode.From(PlainString.From("AUDIT_FAILED")),
                CancellationToken.None);
            return Result<bool>.Err(error);
        }

        try
        {
            if (run.HangfireJobId is null || string.IsNullOrEmpty(run.HangfireJobId.Value.Value))
            {
                // Hangfire and SQLite cannot share a transaction. A crash after enqueue can leave
                // the durable row unbound, so recovery may create a duplicate physical job. The
                // queued -> running transition in StartRunAsync is the idempotency fence that lets
                // only one of those jobs perform the effective pipeline execution.
                var sourceArg = source?.ToString();
                var jobId = _jobs.Enqueue<PipelineJobs>(
                    "pipeline",
                    job => job.PipelineDispatcher(null!, run.LogicalRunKey.Primitive.Value, sourceArg, CancellationToken.None));
                if (string.IsNullOrEmpty(jobId))
                {
                    var error = IngestionErrors.EnqueueFailed(
                        new InvalidOperationException("Hangfire returned no job id."));
                    await _store.MarkRunEnqueueFailedAsync(
                        run.LogicalRunKey,
                        ToFailureCode(error) ?? FailureCode.From(PlainString.From("ENQUEUE_FAILED")),
                        cancellationToken);
                    return Result<bool>.Err(error);
                }

                await _store.BindHangfireJobAsync(run.LogicalRunKey, NonEmptyString.From(PlainString.From(jobId)), cancellationToken);
            }

            var persisted = await _store.GetRunAsync(run.LogicalRunKey, cancellationToken);
            try
            {
                await _audit.RecordAsync(
                    "pipeline.run",
                    run.LogicalRunKey.ToString(),
                    "success",
                    payload: new
                    {
                        source,
                        hangfireJobId = persisted?.HangfireJobId?.Value,
                    },
                    cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                return Result<bool>.Err(IngestionErrors.AuditFailed(exception));
            }

            return Result<bool>.Ok(true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            var error = IngestionErrors.EnqueueFailed(exception);
            await _store.MarkRunEnqueueFailedAsync(
                run.LogicalRunKey,
                ToFailureCode(error) ?? FailureCode.From(PlainString.From("ENQUEUE_FAILED")),
                CancellationToken.None);
            return Result<bool>.Err(error);
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "audit and persistence failures are recorded and returned via Result")]
    public async Task<Result<PlainBool>> SetRunningAsync(PlainBool isRunning, CancellationToken cancellationToken = default)
    {
        try
        {
            await _audit.RecordAsync("pipeline.running", "global", "attempt", payload: new { isRunning = isRunning.Value }, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Result<PlainBool>.Err(IngestionErrors.AuditFailed(exception));
        }

        try
        {
            _settings.SetGlobal(SettingsKeys.IsPollingActive, isRunning.Value);
            if (isRunning.Value)
            {
                _signal.StartAccepting();
                _signal.Pulse(_runtimes.ConfiguredWorkers);
            }
            else
            {
                _signal.StopAccepting();
            }

            try
            {
                await _audit.RecordAsync("pipeline.running", "global", "success", payload: new { isRunning = isRunning.Value }, cancellationToken: cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Result<PlainBool>.Err(IngestionErrors.AuditFailed(exception));
            }

            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var error = IngestionErrors.PersistenceFailed(ex);
            await _audit.RecordSystemAsync("pipeline.running", "global", "failure", error.Code.Value, cancellationToken: cancellationToken);
            return Result<PlainBool>.Err(error);
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "audit, last-enabled-source, and persistence failures are recorded and returned via Result")]
    public async Task<Result<PlainBool>> SetSourceEnabledAsync(
        SourceId source,
        PlainBool enabled,
        CancellationToken cancellationToken = default)
    {
        if (!_registry.Contains(source).Value)
        {
            return Result<PlainBool>.Err(IngestionErrors.SourceUnknown(PlainString.From(source.ToString())));
        }

        try
        {
            await _audit.RecordAsync("pipeline.source", source.ToString(), "attempt", payload: new { enabled = enabled.Value }, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Result<PlainBool>.Err(IngestionErrors.AuditFailed(exception));
        }

        try
        {
            var result = _enablement.TrySetEnabled(source, enabled);
            if (!result.Applied.Value)
            {
                await _audit.RecordSystemAsync("pipeline.source", source.ToString(), "failure", IngestionErrors.LastEnabledSource().Code.Value, cancellationToken: cancellationToken);
                return Result<PlainBool>.Err(IngestionErrors.LastEnabledSource());
            }

            if (enabled.Value)
            {
                _signal.Pulse(_runtimes.ConfiguredWorkers);
            }

            try
            {
                await _audit.RecordAsync("pipeline.source", source.ToString(), "success", payload: new { enabled = enabled.Value }, cancellationToken: cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Result<PlainBool>.Err(IngestionErrors.AuditFailed(exception));
            }

            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var error = IngestionErrors.PersistenceFailed(ex);
            await _audit.RecordSystemAsync("pipeline.source", source.ToString(), "failure", error.Code.Value, cancellationToken: cancellationToken);
            return Result<PlainBool>.Err(error);
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "pipeline dispatcher logs failures and marks the durable job run Failed or Cancelled")]
    public async Task ExecutePipelineAsync(
        OperationId logicalRunKey,
        SourceId? source,
        NonEmptyString? hangfireJobId,
        CancellationToken cancellationToken)
    {
        JobRunLease? run = null;
        try
        {
            if (logicalRunKey.Primitive.Value.StartsWith("pipeline:manual:", StringComparison.Ordinal))
            {
                await _store.RecoverInterruptedRunsAsync(cancellationToken);
            }
            else
            {
                await RecoverManualRunsAsync(cancellationToken);
            }

            var resolved = ResolveSources(source);
            if (resolved.IsError.Value)
            {
                _logger.LogWarning("Pipeline job rejected source with {ErrorCode}.", resolved.Error.Code.Value);
                return;
            }

            run = await _store.StartRunAsync(NonEmptyString.From(PlainString.From("pipeline")), logicalRunKey, source, hangfireJobId, cancellationToken);
            if (!run.CanExecute.Value)
            {
                return;
            }

            if (!_settings.GetGlobal(SettingsKeys.IsPollingActive, true))
            {
                await _store.CompleteRunAsync(run, JobRunStatus.Skipped, null, NonNegativeInt.Zero, cancellationToken);
                return;
            }

            var force = logicalRunKey.Primitive.Value.StartsWith("pipeline:manual:", StringComparison.Ordinal);
            _runtimes.RefreshFromSettings();
            var attempted = 0;
            var skipped = 0;
            var errors = 0;
            var seen = 0;
            var enabledSources = resolved.Value
                .Where(sourceId => _enablement.IsEnabled(sourceId).Value)
                .ToArray();
            if (enabledSources.Length > 1)
            {
                // Fan out across distinct sources in parallel bounded by ConfiguredIoConcurrency;
                // each source keeps its own isolated GCRA valves and discovery lease.
                using var fanOutGate = new SemaphoreSlim(Math.Max(1, _runtimes.ConfiguredIoConcurrency.Value));
                var tasks = enabledSources.Select(async sourceId =>
                {
                    await fanOutGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        var outcome = await DiscoverOnceAsync(sourceId, PlainBool.From(force), cancellationToken).ConfigureAwait(false);
                        if (outcome.Skipped.Value)
                        {
                            Interlocked.Increment(ref skipped);
                            return;
                        }

                        Interlocked.Increment(ref attempted);
                        Interlocked.Add(ref seen, outcome.Seen.Value);
                        if (outcome.ErrorCode is not null)
                        {
                            Interlocked.Increment(ref errors);
                        }
                    }
                    finally
                    {
                        fanOutGate.Release();
                    }
                }).ToArray();

                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            else if (enabledSources.Length == 1)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var outcome = await DiscoverOnceAsync(enabledSources[0], PlainBool.From(force), cancellationToken);
                if (outcome.Skipped.Value)
                {
                    skipped++;
                }
                else
                {
                    attempted++;
                    seen += outcome.Seen.Value;
                    if (outcome.ErrorCode is not null)
                    {
                        errors++;
                    }
                }
            }

            var status = errors > 0
                ? attempted == errors ? JobRunStatus.Failed : JobRunStatus.Partial
                : attempted > 0
                    ? skipped > 0 ? JobRunStatus.Partial : JobRunStatus.Succeeded
                    : JobRunStatus.Skipped;
            await _store.CompleteRunAsync(run, status, errors > 0 ? FailureCode.From(PlainString.From("INGEST-DISCOVERY-001")) : null, NonNegativeInt.From(PlainInt.From(seen)), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (run is { CanExecute: { Value: true } })
            {
                await _store.CompleteRunAsync(run, JobRunStatus.Cancelled, ToFailureCode(IngestionErrors.Cancelled()), NonNegativeInt.Zero, CancellationToken.None);
            }

            throw;
        }
        catch (Exception ex)
        {
            var error = IngestionErrors.PersistenceFailed(ex);
            _logger.LogWarning(ex, "Pipeline dispatcher failed with {ErrorCode}; durable work was retained.", error.Code.Value);
            if (run is { CanExecute: { Value: true } })
            {
                await _store.CompleteRunAsync(run, JobRunStatus.Failed, ToFailureCode(error), NonNegativeInt.Zero, CancellationToken.None);
            }
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "lifecycle dispatcher logs failures and marks the durable job run Failed or Cancelled")]
    public async Task ExecuteLifecycleAsync(
        OperationId logicalRunKey,
        SourceId? source,
        NonEmptyString? hangfireJobId,
        CancellationToken cancellationToken)
    {
        JobRunLease? run = null;
        try
        {
            await _store.RecoverInterruptedRunsAsync(cancellationToken);
            var resolved = ResolveSources(source);
            if (resolved.IsError.Value)
            {
                _logger.LogWarning("Lifecycle job rejected source with {ErrorCode}.", resolved.Error.Code.Value);
                return;
            }

            run = await _store.StartRunAsync(NonEmptyString.From(PlainString.From("lifecycle")), logicalRunKey, source, hangfireJobId, cancellationToken);
            if (!run.CanExecute.Value)
            {
                return;
            }

            if (!_settings.GetGlobal(SettingsKeys.IsPollingActive, true))
            {
                await _store.CompleteRunAsync(run, JobRunStatus.Skipped, null, NonNegativeInt.Zero, cancellationToken);
                return;
            }

            _runtimes.RefreshFromSettings();
            var enqueued = 0;
            foreach (var sourceId in resolved.Value)
            {
                if (!_enablement.IsEnabled(sourceId).Value)
                {
                    continue;
                }

                var runtime = _runtimes.For(sourceId);
                // Dedicated per-source DWRR instance so lifecycle never corrupts ingestion worker deficits.
                var lifecycleScheduler = _lifecycleSchedulers.GetOrAdd(
                    sourceId,
                    _ => new DwrrScheduler(
                        rateLimitFreezeDuration: TimeSpan.FromMinutes(runtime.Settings.BackoffMinutes),
                        clock: _clock));
                var sourceBudget = AdminIngestionStore.MaxLifecycleBatch;
                while (sourceBudget > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var now = UtcTimestamp.Now(_clock);
                    var lanes = await _store.GetDueLifecycleLanesAsync(sourceId, now, cancellationToken);
                    var lane = lifecycleScheduler.SelectLane(lanes, now);
                    if (lane is null)
                    {
                        break;
                    }

                    var count = (await _store.EnqueueDueLifecycleBatchAsync(
                        sourceId,
                        lane.Value,
                        PositiveInt.From(PlainInt.From(Math.Min(25, sourceBudget))),
                        cancellationToken)).Value;
                    if (count == 0)
                    {
                        lifecycleScheduler.NoteLaneEmpty(lane.Value);
                        break;
                    }

                    sourceBudget -= count;
                    enqueued += count;
                }
            }

            if (enqueued > 0)
            {
                _signal.Pulse(_runtimes.ConfiguredWorkers);
            }

            await _store.CompleteRunAsync(run, enqueued > 0 ? JobRunStatus.Succeeded : JobRunStatus.Skipped, null, NonNegativeInt.From(PlainInt.From(enqueued)), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (run is { CanExecute: { Value: true } })
            {
                await _store.CompleteRunAsync(run, JobRunStatus.Cancelled, ToFailureCode(IngestionErrors.Cancelled()), NonNegativeInt.Zero, CancellationToken.None);
            }

            throw;
        }
        catch (Exception ex)
        {
            var error = IngestionErrors.PersistenceFailed(ex);
            _logger.LogWarning(ex, "Lifecycle dispatcher failed with {ErrorCode}; durable work was retained.", error.Code.Value);
            if (run is { CanExecute: { Value: true } })
            {
                await _store.CompleteRunAsync(run, JobRunStatus.Failed, ToFailureCode(error), NonNegativeInt.Zero, CancellationToken.None);
            }
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "discovery failures are logged, released on the lease, and recorded on runtime status")]
    private async Task<DiscoveryAttempt> DiscoverOnceAsync(
        SourceId source,
        PlainBool force,
        CancellationToken cancellationToken)
    {
        var runtime = _runtimes.For(source);
        var lease = await _store.ReserveDiscoveryAsync(source, force, cancellationToken);
        if (lease is null)
        {
            return new DiscoveryAttempt(NonNegativeInt.Zero, PlainBool.True, null);
        }

        try
        {
            if (!_discoveries.TryGetValue(source, out var discovery))
            {
                var error = IngestionErrors.SourceUnknown(source.AsPlain());
                var code = ToFailureCode(error);
                runtime.MarkError(code);
                await _store.ReleaseDiscoveryAsync(lease, error, cancellationToken);
                return new DiscoveryAttempt(NonNegativeInt.Zero, PlainBool.False, code);
            }

            var access = await _access.PrepareAsync(source, cancellationToken);
            if (access.IsError.Value)
            {
                var code = ToFailureCode(access.Error);
                runtime.MarkError(code);
                await _store.ReleaseDiscoveryAsync(lease, access.Error, cancellationToken);
                return new DiscoveryAttempt(NonNegativeInt.Zero, PlainBool.False, code);
            }

            runtime.Rate.MaybeRecover(UtcTimestamp.Now(_clock));
            await runtime.Rate.WaitForDiscoveryAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!_enablement.IsEnabled(source).Value)
            {
                var error = IngestionErrors.Disabled();
                await _store.ReleaseDiscoveryAsync(lease, error, cancellationToken);
                return new DiscoveryAttempt(NonNegativeInt.Zero, PlainBool.False, ToFailureCode(error));
            }

            if (!_settings.GetGlobal(SettingsKeys.IsPollingActive, true))
            {
                var error = IngestionErrors.Paused();
                await _store.ReleaseDiscoveryAsync(lease, error, cancellationToken);
                return new DiscoveryAttempt(NonNegativeInt.Zero, PlainBool.False, ToFailureCode(error));
            }

            access = await _access.PrepareAsync(source, cancellationToken);
            if (access.IsError.Value)
            {
                var code = ToFailureCode(access.Error);
                runtime.MarkError(code);
                await _store.ReleaseDiscoveryAsync(lease, access.Error, cancellationToken);
                return new DiscoveryAttempt(NonNegativeInt.Zero, PlainBool.False, code);
            }

            var query = _settings.Get(source, SettingsKeys.QueryParams, string.Empty);
            var result = await discovery.DiscoverAsync(MostaqlK.Types.Brands.QueryString.From(PlainString.From(query)), cancellationToken);
            if (result.IsError.Value)
            {
                var assessment = HttpFailurePolicy.ClassifyTransport(result.Error);
                if (assessment.Signal == TransportSignalKind.RateLimited429)
                {
                    runtime.Rate.OnRateLimited();
                    runtime.Scheduler.FreezeColdLane(runtime.Rate.Backoff);
                    await _store.UpdateSourcePolicyAsync(
                        source,
                        runtime.Rate.EffectiveRpm,
                        runtime.Rate.RateLimitedUntilUtc,
                        cancellationToken);
                }

                var code = ToFailureCode(result.Error);
                runtime.MarkError(code);
                await _store.UpdateSourceErrorAsync(source, code, cancellationToken);
                await _store.ReleaseDiscoveryAsync(lease, result.Error, cancellationToken);
                return new DiscoveryAttempt(NonNegativeInt.Zero, PlainBool.False, code);
            }

            var summaries = result.Value
                .Where(summary => summary.Source == source && summary.ProjectId.Primitive.Value > 0)
                .GroupBy(summary => summary.ProjectId)
                .Select(group => group.First())
                .Take(AdminIngestionStore.MaxDiscoveryRows)
                .ToArray();
            var diff = await _diffEngine.DiffAsync(summaries, cancellationToken);
            if (diff.IsError.Value)
            {
                var code = ToFailureCode(diff.Error);
                runtime.MarkError(code);
                await _store.ReleaseDiscoveryAsync(lease, diff.Error, cancellationToken);
                return new DiscoveryAttempt(NonNegativeInt.Zero, PlainBool.False, code);
            }

            var batch = await _store.SaveDiscoveryBatchAsync(
                source,
                summaries,
                diff.Value.NewProjectIds.ToHashSet(),
                access.Value,
                cancellationToken,
                lease.FencingToken);
            if (batch.Fenced.Value)
            {
                var error = IngestionErrors.DiscoveryLeaseLost();
                var code = ToFailureCode(error);
                runtime.MarkError(code);
                return new DiscoveryAttempt(NonNegativeInt.Zero, PlainBool.False, code);
            }

            runtime.Rate.OnSuccess(UtcTimestamp.Now(_clock));
            runtime.MarkSuccess(UtcTimestamp.Now(_clock), discovery: PlainBool.True);
            await _store.UpdateSourceErrorAsync(source, null, cancellationToken);
            await _store.UpdateSourcePolicyAsync(
                source,
                runtime.Rate.EffectiveRpm,
                runtime.Rate.RateLimitedUntilUtc,
                cancellationToken);
            await _store.ReleaseDiscoveryAsync(lease, null, cancellationToken);
            if (batch.New.Value > 0 || batch.Reopened.Value > 0)
            {
                _signal.Pulse(_runtimes.ConfiguredWorkers);
            }

            return new DiscoveryAttempt(batch.Seen, PlainBool.False, null);
        }
        catch (OperationCanceledException)
        {
            await _store.ReleaseDiscoveryAsync(lease, IngestionErrors.Cancelled(), CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            var error = IngestionErrors.DiscoveryFailed(ex);
            var code = ToFailureCode(error);
            runtime.MarkError(code);
            _logger.LogWarning(ex, "Discovery for {Source} failed with {ErrorCode}; prior data was retained.", source.ToString(), error.Code.Value);
            await _store.ReleaseDiscoveryAsync(lease, error, CancellationToken.None);
            return new DiscoveryAttempt(NonNegativeInt.Zero, PlainBool.False, code);
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "unregistered source returns IngestionErrors.SourceUnknown via Result")]
    private Result<IReadOnlyList<SourceId>> ResolveSources(SourceId? source)
    {
        if (source is not { } sourceId)
        {
            return Result<IReadOnlyList<SourceId>>.Ok(_registry.All.Select(descriptor => descriptor.Id).ToArray());
        }

        if (!_registry.Contains(sourceId).Value)
        {
            return Result<IReadOnlyList<SourceId>>.Err(IngestionErrors.SourceUnknown(sourceId.AsPlain()));
        }

        return Result<IReadOnlyList<SourceId>>.Ok([sourceId]);
    }

    private static FailureCode? ToFailureCode(DomainError error) =>
        FailureCode.TryFrom(error.Code, out var parsed) ? parsed : null;

    private sealed record DiscoveryAttempt(NonNegativeInt Seen, PlainBool Skipped, FailureCode? ErrorCode);
}

public sealed class PipelineCoordinatorHostingStartup : IHostingStartup
{
    public void Configure(IWebHostBuilder builder)
    {
        builder.ConfigureServices((_, services) =>
        {
            // Hosted-service registration guarantees recovery even when no HTTP request arrives.
            services.AddSingleton<IHostedService>(provider =>
                provider.GetService<PipelineCoordinator>() as IHostedService
                ?? new NoopPipelineRecoveryHostedService());
        });
    }
}

internal sealed class NoopPipelineRecoveryHostedService : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
