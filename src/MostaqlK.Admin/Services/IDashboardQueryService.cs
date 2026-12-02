using MostaqlK.Admin.Contracts;
using MostaqlK.Core;

namespace MostaqlK.Admin.Services;

public interface IDashboardQueryService
{
    public Task<Result<QueryEnvelope<DashboardPayload>>> QueryAsync(DashboardQuery query, CancellationToken cancellationToken = default);
}
