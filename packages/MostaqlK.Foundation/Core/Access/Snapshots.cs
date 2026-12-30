using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>
/// One scoped plan config-bound row carried inside an <see cref="EntitlementSnapshot"/>.
/// Nullable <see cref="Surface"/> and <see cref="Source"/> act as wildcards.
/// </summary>
public sealed record PlanConfigBound(
    SettingKey Key,
    MostaqlK.Core.Configuration.NumericBound Bound,
    FeatureSurface? Surface = null,
    SourceId? Source = null,
    PlanTierId? RequiredPlan = null,
    UpgradeActionKey? UpgradeActionKey = null,
    NonEmptyString? Message = null);

/// <summary>
/// Materialized plan entitlement for one subject, produced by an
/// <see cref="IEntitlementSnapshotSource"/> and consumed by the Tier-50 soul.
/// Immutable; refreshed out-of-band — never fetched synchronously inside
/// <c>AccessPipeline.Evaluate</c>.
/// </summary>
/// <param name="Subject">Account/install the snapshot belongs to.</param>
/// <param name="Plan">Resolved plan tier.</param>
/// <param name="FeatureGrants">Feature ids the plan grants (absence = denied).</param>
/// <param name="ConfigBounds">Plan-global per-setting numeric bounds (consumed by the bounds engine).</param>
/// <param name="CapturedAtUtc">When the snapshot was materialized.</param>
/// <param name="ScopedConfigBounds">Optional scoped plan config-bound entries (including surface/source scopes and upgrade metadata).</param>
public sealed record EntitlementSnapshot(
    BucketSubjectKey Subject,
    PlanTierId Plan,
    IReadOnlySet<FeatureId> FeatureGrants,
    IReadOnlyDictionary<SettingKey, MostaqlK.Core.Configuration.NumericBound> ConfigBounds,
    UtcTimestamp CapturedAtUtc,
    IReadOnlyList<PlanConfigBound>? ScopedConfigBounds = null)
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
