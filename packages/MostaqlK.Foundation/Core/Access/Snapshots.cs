using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>
/// Materialized plan entitlement for one subject, produced by an
/// <see cref="IEntitlementSnapshotSource"/> and consumed by the Tier-50 soul.
/// Immutable; refreshed out-of-band — never fetched synchronously inside
/// <c>AccessPipeline.Evaluate</c>.
/// </summary>
/// <param name="Subject">Account/install the snapshot belongs to.</param>
/// <param name="Plan">Resolved plan tier.</param>
/// <param name="FeatureGrants">Feature ids the plan grants (absence = denied).</param>
/// <param name="ConfigBounds">Per-setting numeric bounds the plan imposes (consumed by the bounds engine).</param>
/// <param name="CapturedAtUtc">When the snapshot was materialized.</param>
public sealed record EntitlementSnapshot(
    BucketSubjectKey Subject,
    PlanTierId Plan,
    IReadOnlySet<FeatureId> FeatureGrants,
    IReadOnlyDictionary<SettingKey, MostaqlK.Core.Configuration.NumericBound> ConfigBounds,
    UtcTimestamp CapturedAtUtc)
{
    /// <summary>Grants nothing — the fail-closed commercial posture for unknown plans.</summary>
    public static EntitlementSnapshot Empty(BucketSubjectKey subject, PlanTierId plan, UtcTimestamp capturedAtUtc) =>
        new(subject, plan, new HashSet<FeatureId>(), new Dictionary<SettingKey, MostaqlK.Core.Configuration.NumericBound>(), capturedAtUtc);
}

/// <summary>
/// Materialized usage-quota counters for one subject, produced by an
/// <see cref="IQuotaSnapshotSource"/> and consumed by the Tier-60 soul.
/// </summary>
/// <param name="Subject">Account/install the snapshot belongs to.</param>
/// <param name="WindowStartUtc">Start of the current metering window.</param>
/// <param name="ResetAtUtc">UTC instant the window resets.</param>
/// <param name="Usage">Consumed units per metric.</param>
/// <param name="Limits">Allowed units per metric for the window.</param>
public sealed record QuotaSnapshot(
    BucketSubjectKey Subject,
    UtcTimestamp WindowStartUtc,
    UtcTimestamp ResetAtUtc,
    IReadOnlyDictionary<QuotaMetricId, NonNegativeInt> Usage,
    IReadOnlyDictionary<QuotaMetricId, NonNegativeInt> Limits)
{
    /// <summary>Reads consumed units for <paramref name="metric"/> (0 when absent).</summary>
    public NonNegativeInt Used(QuotaMetricId metric) =>
        Usage.TryGetValue(metric, out var used) ? used : NonNegativeInt.From(new PlainInt(0));

    /// <summary>Reads the limit for <paramref name="metric"/> (0 = unmetered/deny-all when enforced).</summary>
    public NonNegativeInt Limit(QuotaMetricId metric) =>
        Limits.TryGetValue(metric, out var limit) ? limit : NonNegativeInt.From(new PlainInt(0));
}
