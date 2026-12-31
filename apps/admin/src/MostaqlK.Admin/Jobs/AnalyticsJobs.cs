using Hangfire;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using static MostaqlK.Admin.Analytics.TypedArgs;

namespace MostaqlK.Admin.Jobs;

public sealed class AnalyticsJobs(
    IAnalyticsProjection projection,
    AnalyticsOperationLog operationLog,
    AdminIngestionStore store) : IAnalyticsMaintenanceService
{
    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    [AutomaticRetry(Attempts = 2)]
    [Queue("analytics")]
    public async Task ParquetArchiveAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunJobAsync(Text("parquet-archive"), () => projection.ArchiveAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        if (result.IsError.Value)
        {
            throw SafeJobFailure(Text("parquet-archive"), result.Error);
        }
    }

    [AutomaticRetry(Attempts = 2)]
    [Queue("maintenance")]
    public async Task<Result<PlainBool>> MaintainDatabaseAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunJobAsync(Text("database-maintenance"), () => projection.MaintainAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        if (result.IsError.Value)
        {
            throw SafeJobFailure(Text("database-maintenance"), result.Error);
        }

        await store.PruneRetentionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return result;
    }

    [AutomaticRetry(Attempts = 2)]
    [Queue("analytics")]
    public async Task<Result<PlainBool>> RefreshRollupsAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunJobAsync(Text("anomaly-and-rollup"), () => projection.RefreshRollupsAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        return result.IsError.Value ? throw SafeJobFailure(Text("anomaly-and-rollup"), result.Error) : result;
    }

    [AutomaticRetry(Attempts = 2)]
    [Queue("maintenance")]
    public async Task<Result<PlainBool>> CheckHealthAndDiskAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunJobAsync(Text("health-and-disk-guard"), () => projection.CheckHealthAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        return result.IsError.Value ? throw SafeJobFailure(Text("health-and-disk-guard"), result.Error) : result;
    }

    public async Task<Result<PlainBool>> RebuildProjectionAsync(CancellationToken cancellationToken = default) =>
        await projection.RebuildAsync(cancellationToken).ConfigureAwait(false);

    [AutomaticRetry(Attempts = 2)]
    [Queue("analytics")]
    public async Task<Result<PlainBool>> ArchiveAsync(CancellationToken cancellationToken = default)
    {
        await ParquetArchiveAsync(cancellationToken).ConfigureAwait(false);
        return Result<PlainBool>.Ok(PlainBool.True);
    }

    [AutomaticRetry(Attempts = 2)]
    [Queue("analytics")]
    public async Task RunManualAsync(
        string logicalRunKey,
        MaintenanceOperation operation,
        CancellationToken cancellationToken = default)
    {
        var runKey = NonEmptyString.From(PlainString.From(logicalRunKey));
        var separator = runKey.Value.IndexOf(":manual:", StringComparison.Ordinal);
        var kind = separator > 0 ? runKey.Value[..separator] : "analytics";
        var run = await store.StartRunAsync(Text(kind), OperationId.From(runKey), null, null, cancellationToken).ConfigureAwait(false);
        if (!run.CanExecute.Value)
        {
            return;
        }

        try
        {
            Result<PlainBool> result = operation switch
            {
                MaintenanceOperation.Rebuild => await RebuildProjectionAsync(cancellationToken).ConfigureAwait(false),
                MaintenanceOperation.Archive => await ArchiveAsync(cancellationToken).ConfigureAwait(false),
                MaintenanceOperation.Maintain => await MaintainDatabaseAsync(cancellationToken).ConfigureAwait(false),
                MaintenanceOperation.Rollups => await RefreshRollupsAsync(cancellationToken).ConfigureAwait(false),
                _ => throw new InvalidOperationException("Unsupported analytics maintenance operation."),
            };

            // A Result.Err must fail the run — discarding it would mark a failed
            // maintenance operation as Succeeded in the run store.
            if (result.IsError.Value)
            {
                throw SafeJobFailure(Text(kind), result.Error);
            }

            await store.CompleteRunAsync(run, JobRunStatus.Succeeded, null, NonNegativeInt.Zero, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await store.CompleteRunAsync(run, JobRunStatus.Cancelled, FailureCode.From(PlainString.From("ANALYTICS-JOB-CANCELLED")), NonNegativeInt.Zero, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (Exception)
        {
            await store.CompleteRunAsync(run, JobRunStatus.Failed, FailureCode.From(PlainString.From("ANALYTICS-JOB-002")), NonNegativeInt.Zero, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<Result<PlainBool>> RunJobAsync(
        NonEmptyString jobName,
        Func<Task<Result<PlainBool>>> operation,
        CancellationToken cancellationToken)
    {
        var startedAt = DateTimeOffset.UtcNow;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await operation().ConfigureAwait(false);
            var finishedAt = DateTimeOffset.UtcNow;
            await operationLog.WriteAsync(new AnalyticsOperationRecord(
                OperationId.From(PlainString.From(Guid.NewGuid().ToString("N"))),
                jobName,
                null,
                null,
                null,
                null,
                null,
                AnalyticsCohort.All,
                NonNegativeLong.Zero,
                NonNegativeLong.Zero,
                Text(result.IsOk.Value ? "ok" : "error"),
                result.IsError.Value ? FailureCode.From(result.Error.Code) : null,
                UtcTimestamp.From(UtcInstant.From(startedAt)),
                UtcTimestamp.From(UtcInstant.From(finishedAt)),
                NonNegativeLong.From(PlainLong.From(Math.Max(0L, (long)(finishedAt - startedAt).TotalMilliseconds)))), CancellationToken.None).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException)
        {
            var finishedAt = DateTimeOffset.UtcNow;
            await operationLog.WriteAsync(new AnalyticsOperationRecord(
                OperationId.From(PlainString.From(Guid.NewGuid().ToString("N"))),
                jobName,
                null,
                null,
                null,
                null,
                null,
                AnalyticsCohort.All,
                NonNegativeLong.Zero,
                NonNegativeLong.Zero,
                Text("cancelled"),
                FailureCode.From(PlainString.From("JOB_CANCELLED")),
                UtcTimestamp.From(UtcInstant.From(startedAt)),
                UtcTimestamp.From(UtcInstant.From(finishedAt)),
                NonNegativeLong.From(PlainLong.From(Math.Max(0L, (long)(finishedAt - startedAt).TotalMilliseconds)))), CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private static InvalidOperationException SafeJobFailure(NonEmptyString jobName, DomainError error) =>
        new($"Analytics job '{jobName}' failed with safe code '{error.Code}'.");
}
