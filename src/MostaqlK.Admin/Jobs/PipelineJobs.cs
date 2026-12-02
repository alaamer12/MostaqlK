using System.Globalization;
using Hangfire.Server;
using MostaqlK.Admin.Ingestion;

namespace MostaqlK.Admin.Jobs;

public sealed class PipelineJobs(IIngestionJobDispatcher dispatcher)
{
    public Task PipelineDispatcher(
        PerformContext? context,
        string? logicalRunKey,
        string? source,
        CancellationToken cancellationToken)
    {
        // The recurring key carries the source because every source now has its own dispatcher job:
        // two per-source ticks in the same minute would otherwise share one logical key, and the
        // loser of the durable-run insert would be skipped.
        var runKey = logicalRunKey
            ?? $"pipeline:recurring:{DateTimeOffset.UtcNow.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}:{source ?? "all"}";
        return dispatcher.ExecutePipelineAsync(runKey, source, context?.BackgroundJob.Id, cancellationToken);
    }

    public Task LifecycleRePollerDispatcher(
        PerformContext? context,
        string? logicalRunKey,
        string? source,
        CancellationToken cancellationToken)
    {
        var runKey = logicalRunKey
            ?? $"lifecycle:recurring:{DateTimeOffset.UtcNow.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}:{source ?? "all"}";
        return dispatcher.ExecuteLifecycleAsync(runKey, source, context?.BackgroundJob.Id, cancellationToken);
    }
}
