using Hangfire;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Jobs;
using MostaqlK.Admin.Security;
using MostaqlK.Core;

namespace MostaqlK.Admin.Services;

public interface IAnalyticsMaintenanceDispatcher
{
    public Task<Result<OperationReference>> RunNowAsync(string operation, CancellationToken cancellationToken = default);
}

public sealed class AnalyticsMaintenanceDispatcher(
    AdminIngestionStore store,
    IBackgroundJobClient jobs,
    IAdminAuditService audit,
    ILogger<AnalyticsMaintenanceDispatcher> logger) : IAnalyticsMaintenanceDispatcher
{
    private static readonly HashSet<string> Operations = new(StringComparer.Ordinal)
    {
        "rebuild", "archive", "maintain", "rollups",
    };

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<Result<OperationReference>> RunNowAsync(
        string operation,
        CancellationToken cancellationToken = default)
    {
        if (!Operations.TryGetValue(operation, out var normalized))
        {
            return Result<OperationReference>.Err(new DomainError(
                "ANALYTICS-JOB-001",
                "The requested analytics maintenance operation is not supported.",
                "The analytics maintenance operation is not supported."));
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var kind = $"analytics:{normalized}";
            var run = await store.CreateManualRunAsync(kind, null, cancellationToken);
            if (run.Status != "queued")
            {
                return Result<OperationReference>.Ok(new OperationReference(run.LogicalRunKey, run.Status, run.CreatedAtUtc));
            }

            try
            {
                await audit.RecordAsync("analytics.maintenance", normalized, "attempt", cancellationToken: cancellationToken);
            }
            catch (Exception exception)
            {
                var error = IngestionErrors.AuditFailed(exception);
                await store.MarkRunEnqueueFailedAsync(run.LogicalRunKey, error.Code, CancellationToken.None);
                return Result<OperationReference>.Err(error);
            }

            var queue = normalized is "maintain" ? "maintenance" : "analytics";
            var jobId = jobs.Enqueue<AnalyticsJobs>(
                queue,
                job => job.RunManualAsync(run.LogicalRunKey, normalized, CancellationToken.None));
            if (string.IsNullOrEmpty(jobId))
            {
                var error = IngestionErrors.EnqueueFailed(new InvalidOperationException("Hangfire returned no job id."));
                await store.MarkRunEnqueueFailedAsync(run.LogicalRunKey, error.Code, CancellationToken.None);
                return Result<OperationReference>.Err(error);
            }

            await store.BindHangfireJobAsync(run.LogicalRunKey, jobId, cancellationToken);
            var persisted = await store.GetRunAsync(run.LogicalRunKey, cancellationToken);
            try
            {
                await audit.RecordAsync("analytics.maintenance", normalized, "success", payload: new
                {
                    runId = run.LogicalRunKey,
                    hangfireJobId = jobId,
                }, cancellationToken: cancellationToken);
            }
            catch (Exception exception)
            {
                return Result<OperationReference>.Err(IngestionErrors.AuditFailed(exception));
            }

            logger.LogInformation("Queued analytics maintenance {Operation} as {RunId} ({JobId}).", normalized, run.LogicalRunKey, jobId);
            return Result<OperationReference>.Ok(new OperationReference(
                run.LogicalRunKey,
                persisted?.Status ?? "queued",
                run.CreatedAtUtc));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            var error = IngestionErrors.EnqueueFailed(exception);
            await audit.RecordSystemAsync("analytics.maintenance", normalized, "failure", error.Code, cancellationToken: cancellationToken);
            logger.LogWarning(exception, "Analytics maintenance enqueue failed with {ErrorCode}.", error.Code);
            return Result<OperationReference>.Err(error);
        }
        finally
        {
            _gate.Release();
        }
    }
}
