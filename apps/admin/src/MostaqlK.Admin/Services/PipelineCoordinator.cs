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
    private readonly SemaphoreSlim _manualRunGate = new(1, 1);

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
        ILogger<PipelineCoordinator> logger)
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
        _diffEngine = new DiffEngine(
            new SqliteCommittedProvider(projects),
            new AdminWorkKnownStateProvider(store));
        _discoveries = discoveries.ToDictionary(service => service.Source, service => service);
    }

    public async Task<Result<AdminPipelineStatus>> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            _runtimes.RefreshFromSettings();
            var snapshots = await _store.GetSourceSnapshotsAsync(cancellationToken);
            var bySource = snapshots.ToDictionary(snapshot => snapshot.Source);
            var isRunning = _signal.IsAcceptingWork.Value && _settings.GetGlobal(SettingsKeys.IsPollingActive, true);
            var sources = new List<AdminSourcePipelineStatus>();
            DateTimeOffset? lastSuccess = null;
            string? lastError = null;

            foreach (var descriptor in _registry.All)
            {
                var runtime = _runtimes.For(descriptor.Id);
                bySource.TryGetValue(descriptor.Id, out var snapshot);
                var enabled = _enablement.IsEnabled(descriptor.Id);
                var activeWorkers = runtime.ActiveWorkers;
                var discoveryActive = snapshot?.DiscoveryLeaseUntilUtc is { } leaseUntil && leaseUntil > DateTimeOffset.UtcNow;
                var sourceSuccess = runtime.LastSuccessUtc ?? snapshot?.LastSuccessAtUtc;
                var sourceError = runtime.LastErrorCode ?? snapshot?.LastErrorCode;
                sources.Add(new AdminSourcePipelineStatus(
                    Source: descriptor.Id.ToString(),
                    Enabled: enabled,
                    IsPolling: activeWorkers > 0 || discoveryActive,
                    QueueDepth: snapshot?.QueueDepth ?? 0,
                    ActiveWorkers: activeWorkers,
                    RequestsPerMinute: runtime.Rate.EffectiveRpm,
                    LastScanUtc: runtime.LastDiscoveryUtc ?? snapshot?.LastDiscoveryAtUtc,
                    LastErrorCode: sourceError));

                if (sourceSuccess is { } success && (lastSuccess is null || success > lastSuccess))
                {
                    lastSuccess = success;
                }

                lastError ??= sourceError;
            }

            return Result<AdminPipelineStatus>.Ok(new AdminPipelineStatus(
                isRunning,
                _runtimes.ConfiguredWorkers,
                sources.Sum(source => source.ActiveWorkers),
                sources.Sum(source => source.QueueDepth),
                sources.Where(source => source.Enabled).Sum(source => source.RequestsPerMinute),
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

    public async Task StartAsync(CancellationToken cancellationToken = default)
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
                "Startup manual-run recovery did not complete; durable runs remain queued for retry ({ErrorType}).",
                exception.GetType().Name);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public async Task<bool> RecoverManualRunsAsync(CancellationToken cancellationToken = default)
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
                if (result.IsError)
                {
                    recovered = false;
                    _logger.LogWarning(
                        "Manual pipeline run {LogicalRunKey} remains queued after recovery with {ErrorCode}.",
                        run.LogicalRunKey,
                        result.Error.Code);
                }
            }

            return recovered;
        }
        finally
        {
            _manualRunGate.Release();
        }
    }

    public async Task<Result<OperationReference>> RunNowAsync(
        string source,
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

    private async Task<Result<OperationReference>> RunNowCoreAsync(
        string source,
        CancellationToken cancellationToken)
    {
        var resolved = ResolveSources(source);
        if (resolved.IsError)
        {
            return Result<OperationReference>.Err(resolved.Error);
        }

        var sourceValue = resolved.Value.Count == 1 ? resolved.Value[0].ToString() : null;
        JobRunSnapshot? manualRun = null;
        try
        {
            var run = await _store.CreateManualRunAsync("pipeline", sourceValue, cancellationToken);
            manualRun = run;
            if (run.Status != "queued")
            {
                return Result<OperationReference>.Ok(
                    new OperationReference(run.LogicalRunKey, run.Status, run.CreatedAtUtc));
            }

            var scheduled = await EnsureManualRunScheduledAsync(run, sourceValue, cancellationToken);
            if (scheduled.IsError)
            {
                return Result<OperationReference>.Err(scheduled.Error);
            }

            var persisted = await _store.GetRunAsync(run.LogicalRunKey, cancellationToken);
            return Result<OperationReference>.Ok(new OperationReference(
                run.LogicalRunKey,
                persisted?.Status ?? "queued",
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
                await _store.MarkRunEnqueueFailedAsync(manualRun.LogicalRunKey, error.Code, CancellationToken.None);
            }

            _logger.LogWarning("Manual pipeline enqueue failed with {ErrorCode}.", error.Code);
            return Result<OperationReference>.Err(error);
        }
    }

    private async Task<Result<bool>> EnsureManualRunScheduledAsync(
        JobRunSnapshot run,
        string? source,
        CancellationToken cancellationToken)
    {
        try
        {
            await _audit.RecordAsync(
                "pipeline.run",
                run.LogicalRunKey,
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
            await _store.MarkRunEnqueueFailedAsync(run.LogicalRunKey, error.Code, CancellationToken.None);
            return Result<bool>.Err(error);
        }

        try
        {
            if (string.IsNullOrEmpty(run.HangfireJobId))
            {
                // Hangfire and SQLite cannot share a transaction. A crash after enqueue can leave
                // the durable row unbound, so recovery may create a duplicate physical job. The
                // queued -> running transition in StartRunAsync is the idempotency fence that lets
                // only one of those jobs perform the effective pipeline execution.
                var jobId = _jobs.Enqueue<PipelineJobs>(
                    "pipeline",
                    job => job.PipelineDispatcher(null!, run.LogicalRunKey, source, CancellationToken.None));
                if (string.IsNullOrEmpty(jobId))
                {
                    var error = IngestionErrors.EnqueueFailed(
                        new InvalidOperationException("Hangfire returned no job id."));
                    await _store.MarkRunEnqueueFailedAsync(run.LogicalRunKey, error.Code, cancellationToken);
                    return Result<bool>.Err(error);
                }

                await _store.BindHangfireJobAsync(run.LogicalRunKey, jobId, cancellationToken);
            }

            var persisted = await _store.GetRunAsync(run.LogicalRunKey, cancellationToken);
            try
            {
                await _audit.RecordAsync(
                    "pipeline.run",
                    run.LogicalRunKey,
                    "success",
                    payload: new
                    {
                        source,
                        hangfireJobId = persisted?.HangfireJobId,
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
            await _store.MarkRunEnqueueFailedAsync(run.LogicalRunKey, error.Code, CancellationToken.None);
            return Result<bool>.Err(error);
        }
    }

    public async Task<Result<bool>> SetRunningAsync(bool isRunning, CancellationToken cancellationToken = default)
    {
        try
        {
            await _audit.RecordAsync("pipeline.running", "global", "attempt", payload: new { isRunning }, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
        {
            return Result<bool>.Err(IngestionErrors.AuditFailed(exception));
        }

        try
        {
            _settings.SetGlobal(SettingsKeys.IsPollingActive, isRunning);
            if (isRunning)
            {
                _signal.StartAccepting();
                _signal.Pulse(PositiveInt.From(PlainInt.From(_runtimes.ConfiguredWorkers)));
            }
            else
            {
                _signal.StopAccepting();
            }

            try
            {
                await _audit.RecordAsync("pipeline.running", "global", "success", payload: new { isRunning }, cancellationToken: cancellationToken);
            }
            catch (Exception exception)
            {
                return Result<bool>.Err(IngestionErrors.AuditFailed(exception));
            }

            return Result<bool>.Ok(true);
        }
        catch (Exception ex)
        {
            var error = IngestionErrors.PersistenceFailed(ex);
            await _audit.RecordSystemAsync("pipeline.running", "global", "failure", error.Code, cancellationToken: cancellationToken);
            return Result<bool>.Err(error);
        }
    }

    public async Task<Result<bool>> SetSourceEnabledAsync(
        string source,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        if (!SourceId.TryFrom(PlainString.From(source), out var sourceId) || !_registry.Contains(sourceId))
        {
            return Result<bool>.Err(IngestionErrors.SourceUnknown(source));
        }

        try
        {
            await _audit.RecordAsync("pipeline.source", sourceId.ToString(), "attempt", payload: new { enabled }, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
        {
            return Result<bool>.Err(IngestionErrors.AuditFailed(exception));
        }

        try
        {
            var result = _enablement.TrySetEnabled(sourceId, PlainBool.From(enabled));
            if (!result.Applied.Value)
            {
                await _audit.RecordSystemAsync("pipeline.source", sourceId.ToString(), "failure", IngestionErrors.LastEnabledSource().Code, cancellationToken: cancellationToken);
                return Result<bool>.Err(IngestionErrors.LastEnabledSource());
            }

            if (enabled)
            {
                _signal.Pulse(PositiveInt.From(PlainInt.From(_runtimes.ConfiguredWorkers)));
            }

            try
            {
                await _audit.RecordAsync("pipeline.source", sourceId.ToString(), "success", payload: new { enabled }, cancellationToken: cancellationToken);
            }
            catch (Exception exception)
            {
                return Result<bool>.Err(IngestionErrors.AuditFailed(exception));
            }

            return Result<bool>.Ok(true);
        }
        catch (Exception ex)
        {
            var error = IngestionErrors.PersistenceFailed(ex);
            await _audit.RecordSystemAsync("pipeline.source", sourceId.ToString(), "failure", error.Code, cancellationToken: cancellationToken);
            return Result<bool>.Err(error);
        }
    }

    public async Task ExecutePipelineAsync(
        string logicalRunKey,
        string? source,
        string? hangfireJobId,
        CancellationToken cancellationToken)
    {
        JobRunLease? run = null;
        try
        {
            if (logicalRunKey.StartsWith("pipeline:manual:", StringComparison.Ordinal))
            {
                await _store.RecoverInterruptedRunsAsync(cancellationToken);
            }
            else
            {
                await RecoverManualRunsAsync(cancellationToken);
            }

            var resolved = ResolveSources(source);
            if (resolved.IsError)
            {
                _logger.LogWarning("Pipeline job rejected source with {ErrorCode}.", resolved.Error.Code);
                return;
            }

            run = await _store.StartRunAsync("pipeline", logicalRunKey, source, hangfireJobId, cancellationToken);
            if (!run.CanExecute)
            {
                return;
            }

            if (!_settings.GetGlobal(SettingsKeys.IsPollingActive, true))
            {
                await _store.CompleteRunAsync(run, "skipped", null, 0, cancellationToken);
                return;
            }

            var force = logicalRunKey.StartsWith("pipeline:manual:", StringComparison.Ordinal);
            _runtimes.RefreshFromSettings();
            var attempted = 0;
            var skipped = 0;
            var errors = 0;
            var seen = 0;
            foreach (var sourceId in resolved.Value)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!_enablement.IsEnabled(sourceId))
                {
                    continue;
                }

                var outcome = await DiscoverOnceAsync(sourceId, force, cancellationToken);
                if (outcome.Skipped)
                {
                    skipped++;
                    continue;
                }

                attempted++;
                seen += outcome.Seen;
                if (outcome.ErrorCode is not null)
                {
                    errors++;
                }
            }

            var status = errors > 0
                ? attempted == errors ? "failed" : "partial"
                : attempted > 0
                    ? skipped > 0 ? "partial" : "succeeded"
                    : "skipped";
            await _store.CompleteRunAsync(run, status, errors > 0 ? "INGEST-DISCOVERY-001" : null, seen, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (run is { CanExecute: true })
            {
                await _store.CompleteRunAsync(run, "cancelled", IngestionErrors.Cancelled().Code, 0, CancellationToken.None);
            }

            throw;
        }
        catch (Exception ex)
        {
            var error = IngestionErrors.PersistenceFailed(ex);
            _logger.LogWarning("Pipeline dispatcher failed with {ErrorCode}; durable work was retained.", error.Code);
            if (run is { CanExecute: true })
            {
                await _store.CompleteRunAsync(run, "failed", error.Code, 0, CancellationToken.None);
            }
        }
    }

    public async Task ExecuteLifecycleAsync(
        string logicalRunKey,
        string? source,
        string? hangfireJobId,
        CancellationToken cancellationToken)
    {
        JobRunLease? run = null;
        try
        {
            await _store.RecoverInterruptedRunsAsync(cancellationToken);
            var resolved = ResolveSources(source);
            if (resolved.IsError)
            {
                _logger.LogWarning("Lifecycle job rejected source with {ErrorCode}.", resolved.Error.Code);
                return;
            }

            run = await _store.StartRunAsync("lifecycle", logicalRunKey, source, hangfireJobId, cancellationToken);
            if (!run.CanExecute)
            {
                return;
            }

            if (!_settings.GetGlobal(SettingsKeys.IsPollingActive, true))
            {
                await _store.CompleteRunAsync(run, "skipped", null, 0, cancellationToken);
                return;
            }

            _runtimes.RefreshFromSettings();
            var enqueued = 0;
            foreach (var sourceId in resolved.Value)
            {
                if (!_enablement.IsEnabled(sourceId))
                {
                    continue;
                }

                var runtime = _runtimes.For(sourceId);
                var sourceBudget = AdminIngestionStore.MaxLifecycleBatch;
                while (sourceBudget > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var now = DateTimeOffset.UtcNow;
                    var lanes = await _store.GetDueLifecycleLanesAsync(sourceId, now, cancellationToken);
                    var lane = runtime.Scheduler.SelectLane(lanes, now);
                    if (lane is null)
                    {
                        break;
                    }

                    var count = await _store.EnqueueDueLifecycleBatchAsync(
                        sourceId,
                        lane.Value,
                        Math.Min(25, sourceBudget),
                        cancellationToken);
                    if (count == 0)
                    {
                        runtime.Scheduler.NoteLaneEmpty(lane.Value);
                        break;
                    }

                    sourceBudget -= count;
                    enqueued += count;
                }
            }

            if (enqueued > 0)
            {
                _signal.Pulse(PositiveInt.From(PlainInt.From(_runtimes.ConfiguredWorkers)));
            }

            await _store.CompleteRunAsync(run, enqueued > 0 ? "succeeded" : "skipped", null, enqueued, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (run is { CanExecute: true })
            {
                await _store.CompleteRunAsync(run, "cancelled", IngestionErrors.Cancelled().Code, 0, CancellationToken.None);
            }

            throw;
        }
        catch (Exception ex)
        {
            var error = IngestionErrors.PersistenceFailed(ex);
            _logger.LogWarning("Lifecycle dispatcher failed with {ErrorCode}; durable work was retained.", error.Code);
            if (run is { CanExecute: true })
            {
                await _store.CompleteRunAsync(run, "failed", error.Code, 0, CancellationToken.None);
            }
        }
    }

    private async Task<DiscoveryAttempt> DiscoverOnceAsync(
        SourceId source,
        bool force,
        CancellationToken cancellationToken)
    {
        var runtime = _runtimes.For(source);
        var lease = await _store.ReserveDiscoveryAsync(source, force, cancellationToken);
        if (lease is null)
        {
            return new DiscoveryAttempt(0, true, null);
        }

        try
        {
            if (!_discoveries.TryGetValue(source, out var discovery))
            {
                var error = IngestionErrors.SourceUnknown(source.ToString());
                runtime.MarkError(error.Code);
                await _store.ReleaseDiscoveryAsync(lease, error, cancellationToken);
                return new DiscoveryAttempt(0, false, error.Code);
            }

            var access = await _access.PrepareAsync(source, PlainBool.False, cancellationToken);
            if (access.IsError)
            {
                runtime.MarkError(access.Error.Code);
                await _store.ReleaseDiscoveryAsync(lease, access.Error, cancellationToken);
                return new DiscoveryAttempt(0, false, access.Error.Code);
            }

            runtime.Rate.MaybeRecover(DateTimeOffset.UtcNow);
            await runtime.Rate.WaitForDiscoveryAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!_enablement.IsEnabled(source))
            {
                var error = IngestionErrors.Disabled();
                await _store.ReleaseDiscoveryAsync(lease, error, cancellationToken);
                return new DiscoveryAttempt(0, false, error.Code);
            }

            if (!_settings.GetGlobal(SettingsKeys.IsPollingActive, true))
            {
                var error = IngestionErrors.Paused();
                await _store.ReleaseDiscoveryAsync(lease, error, cancellationToken);
                return new DiscoveryAttempt(0, false, error.Code);
            }

            access = await _access.PrepareAsync(source, PlainBool.False, cancellationToken);
            if (access.IsError)
            {
                runtime.MarkError(access.Error.Code);
                await _store.ReleaseDiscoveryAsync(lease, access.Error, cancellationToken);
                return new DiscoveryAttempt(0, false, access.Error.Code);
            }

            var query = _settings.Get(source, SettingsKeys.QueryParams, string.Empty);
            var result = await discovery.DiscoverAsync(query, cancellationToken);
            if (result.IsError)
            {
                var (rateLimited, _) = HttpFailureClassifier.Classify(result.Error);
                if (rateLimited)
                {
                    runtime.Rate.OnRateLimited();
                    runtime.Scheduler.FreezeColdLane(runtime.Rate.Backoff);
                    await _store.UpdateSourcePolicyAsync(
                        source,
                        runtime.Rate.EffectiveRpm,
                        runtime.Rate.RateLimitedUntilUtc,
                        cancellationToken);
                }

                runtime.MarkError(result.Error.Code);
                await _store.UpdateSourceErrorAsync(source, result.Error.Code, cancellationToken);
                await _store.ReleaseDiscoveryAsync(lease, result.Error, cancellationToken);
                return new DiscoveryAttempt(0, false, result.Error.Code);
            }

            var summaries = result.Value
                .Where(summary => summary.Source == source && summary.ProjectId > 0)
                .GroupBy(summary => summary.ProjectId)
                .Select(group => group.First())
                .Take(AdminIngestionStore.MaxDiscoveryRows)
                .ToArray();
            var diff = await _diffEngine.DiffAsync(summaries, cancellationToken);
            if (diff.IsError)
            {
                runtime.MarkError(diff.Error.Code);
                await _store.ReleaseDiscoveryAsync(lease, diff.Error, cancellationToken);
                return new DiscoveryAttempt(0, false, diff.Error.Code);
            }

            var batch = await _store.SaveDiscoveryBatchAsync(
                source,
                summaries,
                diff.Value.NewProjectIds.ToHashSet(),
                access.Value.Value,
                cancellationToken,
                lease.FencingToken);
            if (batch.Fenced)
            {
                var error = IngestionErrors.DiscoveryLeaseLost();
                runtime.MarkError(error.Code);
                return new DiscoveryAttempt(0, false, error.Code);
            }

            runtime.Rate.OnSuccess(DateTimeOffset.UtcNow);
            runtime.MarkSuccess(DateTimeOffset.UtcNow, discovery: true);
            await _store.UpdateSourceErrorAsync(source, null, cancellationToken);
            await _store.UpdateSourcePolicyAsync(
                source,
                runtime.Rate.EffectiveRpm,
                runtime.Rate.RateLimitedUntilUtc,
                cancellationToken);
            await _store.ReleaseDiscoveryAsync(lease, null, cancellationToken);
            if (batch.New > 0 || batch.Reopened > 0)
            {
                _signal.Pulse(PositiveInt.From(PlainInt.From(_runtimes.ConfiguredWorkers)));
            }

            return new DiscoveryAttempt(batch.Seen, false, null);
        }
        catch (OperationCanceledException)
        {
            await _store.ReleaseDiscoveryAsync(lease, IngestionErrors.Cancelled(), CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            var error = IngestionErrors.DiscoveryFailed(ex);
            runtime.MarkError(error.Code);
            _logger.LogWarning("Discovery for {Source} failed with {ErrorCode}; prior data was retained.", source.ToString(), error.Code);
            await _store.ReleaseDiscoveryAsync(lease, error, CancellationToken.None);
            return new DiscoveryAttempt(0, false, error.Code);
        }
    }

    private Result<IReadOnlyList<SourceId>> ResolveSources(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return Result<IReadOnlyList<SourceId>>.Ok(_registry.All.Select(descriptor => descriptor.Id).ToArray());
        }

        if (!SourceId.TryFrom(PlainString.From(source), out var sourceId) || !_registry.Contains(sourceId))
        {
            return Result<IReadOnlyList<SourceId>>.Err(IngestionErrors.SourceUnknown(source));
        }

        return Result<IReadOnlyList<SourceId>>.Ok([sourceId]);
    }

    private sealed record DiscoveryAttempt(int Seen, bool Skipped, string? ErrorCode);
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
    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
