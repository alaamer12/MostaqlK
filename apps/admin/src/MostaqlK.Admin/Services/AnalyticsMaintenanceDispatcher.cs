using Hangfire;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Jobs;
using MostaqlK.Admin.Security;
using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Services;

public interface IAnalyticsMaintenanceDispatcher
{
    public Task<Result<OperationReference>> RunNowAsync(MaintenanceOperation operation, CancellationToken cancellationToken = default);
}

public sealed class AnalyticsMaintenanceDispatcher(
    AdminIngestionStore store,
    IBackgroundJobClient jobs,
    IAdminAuditService audit,
    ILogger<AnalyticsMaintenanceDispatcher> logger) : IAnalyticsMaintenanceDispatcher
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    [ErrorOutcome(ErrorOutcome.Handled, Label = "unsupported operations, audit failures, and enqueue failures return explicit DomainError via Result")]
    public async Task<Result<OperationReference>> RunNowAsync(
        MaintenanceOperation operation,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(operation))
        {
            return Result<OperationReference>.Err(new DomainError(
                NonEmptyString.From(PlainString.From("ANALYTICS-JOB-001")),
                NonEmptyString.From(PlainString.From("The requested analytics maintenance operation is not supported.")),
                NonEmptyString.From(PlainString.From("The analytics maintenance operation is not supported."))));
        }

        var normalized = operation.ToWire().Value;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var kind = $"analytics:{normalized}";
            var run = await store.CreateManualRunAsync(NonEmptyString.From(PlainString.From(kind)), null, cancellationToken);
            if (run.Status != JobRunStatus.Queued)
            {
                return Result<OperationReference>.Ok(new OperationReference(
                    run.LogicalRunKey,
                    run.Status,
                    run.CreatedAtUtc));
            }

            try
            {
                await audit.RecordAsync("analytics.maintenance", normalized, "attempt", cancellationToken: cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                var error = IngestionErrors.AuditFailed(exception);
                await store.MarkRunEnqueueFailedAsync(run.LogicalRunKey, error.Code.AsPlain().Value is { } codeStr ? FailureCode.From(PlainString.From(codeStr)) : FailureCode.From(error.Code.AsPlain()), CancellationToken.None);
                return Result<OperationReference>.Err(error);
            }

            var queue = operation == MaintenanceOperation.Maintain ? "maintenance" : "analytics";
            var jobId = jobs.Enqueue<AnalyticsJobs>(
                queue,
                job => job.RunManualAsync(run.LogicalRunKey.Primitive.Value, operation, CancellationToken.None));
            if (string.IsNullOrEmpty(jobId))
            {
                var error = IngestionErrors.EnqueueFailed(new InvalidOperationException("Hangfire returned no job id."));
                await store.MarkRunEnqueueFailedAsync(run.LogicalRunKey, error.Code.AsPlain().Value is { } codeStr ? FailureCode.From(PlainString.From(codeStr)) : FailureCode.From(error.Code.AsPlain()), CancellationToken.None);
                return Result<OperationReference>.Err(error);
            }

            await store.BindHangfireJobAsync(run.LogicalRunKey, NonEmptyString.From(PlainString.From(jobId)), cancellationToken);
            var persisted = await store.GetRunAsync(run.LogicalRunKey, cancellationToken);
            try
            {
                await audit.RecordAsync("analytics.maintenance", normalized, "success", payload: new
                {
                    runId = run.LogicalRunKey.Primitive.Value,
                    hangfireJobId = jobId,
                }, cancellationToken: cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Result<OperationReference>.Err(IngestionErrors.AuditFailed(exception));
            }

            logger.LogInformation("Queued analytics maintenance {Operation} as {RunId} ({JobId}).", normalized, run.LogicalRunKey, jobId);
            return Result<OperationReference>.Ok(new OperationReference(
                run.LogicalRunKey,
                persisted?.Status ?? JobRunStatus.Queued,
                run.CreatedAtUtc));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            var error = IngestionErrors.EnqueueFailed(exception);
            await audit.RecordSystemAsync("analytics.maintenance", normalized, "failure", error.Code.Value, cancellationToken: cancellationToken);
            logger.LogWarning(exception, "Analytics maintenance enqueue failed with {ErrorCode}.", error.Code.Value);
            return Result<OperationReference>.Err(error);
        }
        finally
        {
            _gate.Release();
        }
    }
}
