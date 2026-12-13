using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Fakes;

/// <summary>
/// <see cref="IPipelineCoordinator"/> fake with settable handlers and recording lists.
/// Defaults answer every call successfully; override a handler to script a result.
/// </summary>
public sealed class FakePipelineCoordinator : IPipelineCoordinator
{
    /// <summary>Handler for <see cref="IPipelineCoordinator.GetStatusAsync"/>.</summary>
    public Func<CancellationToken, Task<Result<PipelineStatus>>> StatusHandler { get; set; } = _ =>
        Task.FromResult(Result<PipelineStatus>.Ok(new PipelineStatus(
            PlainBool.True,
            PositiveInt.From(PlainInt.From(2)),
            NonNegativeInt.Zero,
            NonNegativeInt.Zero,
            NonNegativeDouble.Zero,
            null,
            null,
            [])));

    /// <summary>Handler for <see cref="IPipelineCoordinator.RunNowAsync"/>.</summary>
    public Func<SourceId?, CancellationToken, Task<Result<OperationReference>>> RunHandler { get; set; } = (source, _) =>
        Task.FromResult(Result<OperationReference>.Ok(new OperationReference(
            OperationId.From(PlainString.From($"op-{source}")),
            JobRunStatus.Queued,
            UtcTimestamp.Now())));

    /// <summary>Handler for <see cref="IPipelineCoordinator.RequestProjectEnrichmentAsync"/>.</summary>
    public Func<SourceId, SiteProjectId, CancellationToken, Task<Result<EnrichmentRequestOutcome>>> EnrichmentHandler { get; set; } = (_, _, _) =>
        Task.FromResult(Result<EnrichmentRequestOutcome>.Ok(EnrichmentRequestOutcome.ProjectUnknown));

    /// <summary>Every <see cref="IPipelineCoordinator.SetRunningAsync"/> argument, in order.</summary>
    public List<PlainBool> SetRunningCalls { get; } = [];

    /// <summary>Every <see cref="IPipelineCoordinator.SetSourceEnabledAsync"/> call, in order.</summary>
    public List<(SourceId Source, PlainBool Enabled)> SetSourceEnabledCalls { get; } = [];

    /// <summary>Every <see cref="IPipelineCoordinator.RunNowAsync"/> source argument, in order.</summary>
    public List<SourceId?> RunNowCalls { get; } = [];

    public Task<Result<PipelineStatus>> GetStatusAsync(CancellationToken cancellationToken = default) =>
        StatusHandler(cancellationToken);

    public Task<Result<OperationReference>> RunNowAsync(SourceId? source, CancellationToken cancellationToken = default)
    {
        RunNowCalls.Add(source);
        return RunHandler(source, cancellationToken);
    }

    public Task<Result<EnrichmentRequestOutcome>> RequestProjectEnrichmentAsync(
        SourceId source,
        SiteProjectId siteProjectId,
        CancellationToken cancellationToken = default) =>
        EnrichmentHandler(source, siteProjectId, cancellationToken);

    public Task<Result<PlainBool>> SetRunningAsync(PlainBool isRunning, CancellationToken cancellationToken = default)
    {
        SetRunningCalls.Add(isRunning);
        return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
    }

    public Task<Result<PlainBool>> SetSourceEnabledAsync(SourceId source, PlainBool enabled, CancellationToken cancellationToken = default)
    {
        SetSourceEnabledCalls.Add((source, enabled));
        return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
    }
}
