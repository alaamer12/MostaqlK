using MostaqlK.Admin.Contracts;
using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Services;

public interface IPipelineCoordinator
{
    public Task<Result<PipelineStatus>> GetStatusAsync(CancellationToken cancellationToken = default);
    public Task<Result<OperationReference>> RunNowAsync(SourceId? source, CancellationToken cancellationToken = default);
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
