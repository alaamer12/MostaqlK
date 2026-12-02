using Hangfire;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Services;
using MostaqlK.Core;

namespace MostaqlK.Admin.Jobs;

public sealed class AnalyticsJobs(
    IAnalyticsProjection projection,
    AnalyticsOperationLog operationLog,
    AdminIngestionStore store) : IAnalyticsMaintenanceService
{
    [AutomaticRetry(Attempts = 2)]
    [Queue("analytics")]
    public async Task ParquetArchiveAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunJobAsync("parquet-archive", () => projection.ArchiveAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        if (result.IsError)
        {
            throw SafeJobFailure("parquet-archive", result.Error);
        }
    }

    [AutomaticRetry(Attempts = 2)]
    [Queue("maintenance")]
    public async Task<Result<bool>> MaintainDatabaseAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunJobAsync("database-maintenance", () => projection.MaintainAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        return result.IsError ? throw SafeJobFailure("database-maintenance", result.Error) : result;
    }

    [AutomaticRetry(Attempts = 2)]
    [Queue("analytics")]
    public async Task<Result<bool>> RefreshRollupsAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunJobAsync("anomaly-and-rollup", () => projection.RefreshRollupsAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        return result.IsError ? throw SafeJobFailure("anomaly-and-rollup", result.Error) : result;
    }

    [AutomaticRetry(Attempts = 2)]
    [Queue("maintenance")]
    public async Task<Result<bool>> CheckHealthAndDiskAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunJobAsync("health-and-disk-guard", () => projection.CheckHealthAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        return result.IsError ? throw SafeJobFailure("health-and-disk-guard", result.Error) : result;
    }

    public Task<Result<bool>> RebuildProjectionAsync(CancellationToken cancellationToken = default) =>
        projection.RebuildAsync(cancellationToken);

    [AutomaticRetry(Attempts = 2)]
    [Queue("analytics")]
    public async Task<Result<bool>> ArchiveAsync(CancellationToken cancellationToken = default)
    {
        await ParquetArchiveAsync(cancellationToken).ConfigureAwait(false);
        return Result<bool>.Ok(true);
    }

    [AutomaticRetry(Attempts = 2)]
    [Queue("analytics")]
    public async Task RunManualAsync(
        string logicalRunKey,
        string operation,
        CancellationToken cancellationToken = default)
    {
        var separator = logicalRunKey.IndexOf(":manual:", StringComparison.Ordinal);
        var kind = separator > 0 ? logicalRunKey[..separator] : "analytics";
        var run = await store.StartRunAsync(kind, logicalRunKey, null, null, cancellationToken).ConfigureAwait(false);
        if (!run.CanExecute)
        {
            return;
        }

        try
        {
            switch (operation)
            {
                case "rebuild":
                    await RebuildProjectionAsync(cancellationToken).ConfigureAwait(false);
                    break;
                case "archive":
                    await ArchiveAsync(cancellationToken).ConfigureAwait(false);
                    break;
                case "maintain":
                    await MaintainDatabaseAsync(cancellationToken).ConfigureAwait(false);
                    break;
                case "rollups":
                    await RefreshRollupsAsync(cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    throw new InvalidOperationException("Unsupported analytics maintenance operation.");
            }

            await store.CompleteRunAsync(run, "succeeded", null, 0, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await store.CompleteRunAsync(run, "cancelled", "ANALYTICS-JOB-CANCELLED", 0, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (Exception)
        {
            await store.CompleteRunAsync(run, "failed", "ANALYTICS-JOB-002", 0, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<Result<bool>> RunJobAsync(
        string jobName,
        Func<Task<Result<bool>>> operation,
        CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.UtcNow;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await operation().ConfigureAwait(false);
            var finishedAt = DateTimeOffset.UtcNow;
            await operationLog.WriteAsync(new AnalyticsOperationRecord(
                Guid.NewGuid().ToString("N"), jobName, null, null, null, null, null, "all",
                0, 0, result.IsOk ? "ok" : "error", result.IsError ? result.Error.Code : null,
                startedAt, finishedAt, (long)(finishedAt - startedAt).TotalMilliseconds), CancellationToken.None).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException)
        {
            var finishedAt = DateTimeOffset.UtcNow;
            await operationLog.WriteAsync(new AnalyticsOperationRecord(
                Guid.NewGuid().ToString("N"), jobName, null, null, null, null, null, "all",
                0, 0, "cancelled", "job_cancelled", startedAt, finishedAt,
                (long)(finishedAt - startedAt).TotalMilliseconds), CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private static InvalidOperationException SafeJobFailure(string jobName, DomainError error) =>
        new($"Analytics job '{jobName}' failed with safe code '{error.Code}'.");
}
