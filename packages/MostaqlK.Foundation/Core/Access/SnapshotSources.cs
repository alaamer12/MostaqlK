using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>
/// Snapshot authority for Tier-50 entitlement decisions. Implementations live
/// in Runtime (SQLite store, remote sync) and Admin (billing authority); the
/// vessel consumes only the materialized <see cref="EntitlementSnapshot"/> via
/// <see cref="AccessContext"/>. All failures surface as
/// <see cref="Result{T}"/> with ACC-00x codes — never exceptions, never
/// synchronous billing I/O on hot paths.
/// </summary>
public interface IEntitlementSnapshotSource
{
    /// <summary>Materializes the entitlement snapshot for <paramref name="subject"/>.</summary>
    public Result<EntitlementSnapshot> GetSnapshot(BucketSubjectKey subject);
}

/// <summary>
/// Snapshot authority for Tier-60 quota decisions. Same contract shape as
/// <see cref="IEntitlementSnapshotSource"/>; quotas meter usage windows, not
/// plans.
/// </summary>
public interface IQuotaSnapshotSource
{
    /// <summary>Materializes the quota snapshot for <paramref name="subject"/>.</summary>
    public Result<QuotaSnapshot> GetSnapshot(BucketSubjectKey subject);
}
