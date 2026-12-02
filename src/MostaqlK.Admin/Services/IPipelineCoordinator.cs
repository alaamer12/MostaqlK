using MostaqlK.Admin.Contracts;
using MostaqlK.Core;

namespace MostaqlK.Admin.Services;

public interface IPipelineCoordinator
{
    public Task<Result<PipelineStatus>> GetStatusAsync(CancellationToken cancellationToken = default);
    public Task<Result<OperationReference>> RunNowAsync(string source, CancellationToken cancellationToken = default);
    public Task<Result<bool>> SetRunningAsync(bool isRunning, CancellationToken cancellationToken = default);
    public Task<Result<bool>> SetSourceEnabledAsync(string source, bool enabled, CancellationToken cancellationToken = default);
}

public interface IAnalyticsMaintenanceService
{
    public Task<Result<bool>> RebuildProjectionAsync(CancellationToken cancellationToken = default);
    public Task<Result<bool>> ArchiveAsync(CancellationToken cancellationToken = default);
    public Task<Result<bool>> MaintainDatabaseAsync(CancellationToken cancellationToken = default);
    public Task<Result<bool>> RefreshRollupsAsync(CancellationToken cancellationToken = default);
    public Task<Result<bool>> CheckHealthAndDiskAsync(CancellationToken cancellationToken = default);
}
