using System.Globalization;
using Hangfire.Server;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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
        var runKey = OperationId.From(PlainString.From(
            string.IsNullOrWhiteSpace(logicalRunKey)
                ? $"pipeline:recurring:{DateTimeOffset.UtcNow.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}:{(string.IsNullOrEmpty(source) ? "all" : source)}"
                : logicalRunKey));
        SourceId? sourceId = source is { Length: > 0 } sourceText
            && SourceId.TryFrom(PlainString.From(sourceText), out var parsedSource)
                ? parsedSource
                : null;
        NonEmptyString? jobId = context?.BackgroundJob.Id is { Length: > 0 } id
            ? NonEmptyString.From(PlainString.From(id))
            : null;
        return dispatcher.ExecutePipelineAsync(runKey, sourceId, jobId, cancellationToken);
    }

    public Task LifecycleRePollerDispatcher(
        PerformContext? context,
        string? logicalRunKey,
        string? source,
        CancellationToken cancellationToken)
    {
        var runKey = OperationId.From(PlainString.From(
            string.IsNullOrWhiteSpace(logicalRunKey)
                ? $"lifecycle:recurring:{DateTimeOffset.UtcNow.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}:{(string.IsNullOrEmpty(source) ? "all" : source)}"
                : logicalRunKey));
        SourceId? sourceId = source is { Length: > 0 } sourceText
            && SourceId.TryFrom(PlainString.From(sourceText), out var parsedSource)
                ? parsedSource
                : null;
        NonEmptyString? jobId = context?.BackgroundJob.Id is { Length: > 0 } id
            ? NonEmptyString.From(PlainString.From(id))
            : null;
        return dispatcher.ExecuteLifecycleAsync(runKey, sourceId, jobId, cancellationToken);
    }
}
