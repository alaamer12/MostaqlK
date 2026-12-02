using MostaqlK.Admin.Contracts;
using MostaqlK.Core;

namespace MostaqlK.Admin.Services;

public interface IExportService
{
    public Task<Result<ExportFile>> ExportAsync(ExportRequest request, CancellationToken cancellationToken = default);
}
