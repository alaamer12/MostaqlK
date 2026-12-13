using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Services;

public interface IPipelineCoordinator
{
    public Task<Result<PipelineStatus>> GetStatusAsync(CancellationToken cancellationToken = default);
    public Task<Result<OperationReference>> RunNowAsync(SourceId? source, CancellationToken cancellationToken = default);
    /// <summary>
    /// Queue expedited enrichment for one known project. Returns the store-level
    /// <see cref="EnrichmentRequestOutcome"/> so callers can distinguish a queued
    /// request from an in-flight lease or an undiscovered project.
    /// </summary>
    public Task<Result<EnrichmentRequestOutcome>> RequestProjectEnrichmentAsync(
        SourceId source,
        SiteProjectId siteProjectId,
        CancellationToken cancellationToken = default);
    public Task<Result<PlainBool>> SetRunningAsync(PlainBool isRunning, CancellationToken cancellationToken = default);
    public Task<Result<PlainBool>> SetSourceEnabledAsync(SourceId source, PlainBool enabled, CancellationToken cancellationToken = default);
}

public interface IAnalyticsMaintenanceService
{
    public Task<Result<PlainBool>> RebuildProjectionAsync(CancellationToken cancellationToken = default);
    public Task<Result<PlainBool>> ArchiveAsync(CancellationToken cancellationToken = default);
    public Task<Result<PlainBool>> MaintainDatabaseAsync(CancellationToken cancellationToken = default);
    public Task<Result<PlainBool>> RefreshRollupsAsync(CancellationToken cancellationToken = default);
    public Task<Result<PlainBool>> CheckHealthAndDiskAsync(CancellationToken cancellationToken = default);
}
