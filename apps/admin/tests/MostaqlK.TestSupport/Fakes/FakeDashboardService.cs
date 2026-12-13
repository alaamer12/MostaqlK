using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Services;
using MostaqlK.Core;

namespace MostaqlK.TestSupport.Fakes;

/// <summary>
/// <see cref="IDashboardQueryService"/> fake that records every query into
/// <see cref="Queries"/> and delegates to the supplied handler.
/// </summary>
public sealed class FakeDashboardService(
    Func<DashboardQuery, CancellationToken, Task<Result<QueryEnvelope<DashboardPayload>>>> handler)
    : IDashboardQueryService
{
    /// <summary>Every query received, in order.</summary>
    public List<DashboardQuery> Queries { get; } = [];

    public Task<Result<QueryEnvelope<DashboardPayload>>> QueryAsync(
        DashboardQuery query,
        CancellationToken cancellationToken = default)
    {
        Queries.Add(query);
        return handler(query, cancellationToken);
    }
}
