using System.Globalization;
using MostaqlK.Core;
using MostaqlK.Core.Access;
using MostaqlK.Core.Configuration;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Fakes;

/// <summary>
/// In-memory <see cref="IEntitlementSnapshotSource"/> +
/// <see cref="IQuotaSnapshotSource"/> + <see cref="IEntitlementPolicy"/>
/// mirroring <c>SqliteEntitlementRepository</c> read semantics: active
/// non-expired subscriptions resolve the plan (default <c>free</c>), feature
/// grants come from included entitlement rows, plan-global bounds intersect
/// (max of mins / min of maxes), quota windows derive from each metric's
/// window kind, and <see cref="IEntitlementPolicy.RequirementFor"/> anchors on
/// the lowest-rank active plan granting the feature.
/// Contract-verified against the SQLite authority by
/// <c>EntitlementAuthorityContractTests</c>.
/// </summary>
public sealed class InMemoryEntitlementAuthority :
    IEntitlementSnapshotSource,
    IQuotaSnapshotSource,
    IEntitlementPolicy
{
    /// <summary>Plan id applied to subjects with no active subscription (mirrors the SQLite seed).</summary>
    public const string FreePlanId = "free";

    private sealed record Plan(string PlanId, int Rank, bool IsActive);
    private sealed record EntitlementRow(bool IsIncluded, string PresentationMode, string? ActionKey);
    private sealed record QuotaRow(int MaxLimit, string WindowKind, string? ActionKey);
    private sealed record BoundRow(int? Min, int? Max);
    private sealed record Subscription(string PlanId, string Status, DateTimeOffset? ExpiresAtUtc);

    private readonly Dictionary<string, Plan> _plans = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Plan, string Feature), EntitlementRow> _entitlements = new();
    private readonly Dictionary<(string Plan, string Metric), QuotaRow> _quotaLimits = new();
    private readonly Dictionary<(string Plan, string Key), List<BoundRow>> _bounds = new();
    private readonly Dictionary<string, Subscription> _subscriptions = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Subject, string Metric, string Window), long> _usage = new();
    private readonly TimeProvider _clock;

    /// <summary>Creates the authority over <paramref name="clock"/> (default system).</summary>
    public InMemoryEntitlementAuthority(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        SeedPlan(FreePlanId, "Free", 0);
        SeedPlan("pro", "Pro", 10);
        SeedPlan("enterprise", "Enterprise", 20);
    }

    // ---------- Seed surface (mirrors admin CRUD) ----------

    /// <summary>Seeds or replaces a plan row.</summary>
    public void SeedPlan(string planId, string displayName, int rank, bool isActive = true) =>
        _plans[planId] = new Plan(planId, rank, isActive);

    /// <summary>Seeds one feature-entitlement row.</summary>
    public void SeedEntitlement(
        string planId, string featureId, bool isIncluded,
        string presentationMode = "locked_badge", string? actionKey = null) =>
        _entitlements[(planId, featureId)] = new EntitlementRow(isIncluded, presentationMode, actionKey);

    /// <summary>Seeds one quota-limit row.</summary>
    public void SeedQuotaLimit(string planId, string metricId, int maxLimit, string windowKind, string? actionKey = null) =>
        _quotaLimits[(planId, metricId)] = new QuotaRow(maxLimit, windowKind, actionKey);

    /// <summary>Seeds one plan-global config bound (null surface/source only — scoped rows never fold into snapshots).</summary>
    public void SeedPlanBound(string planId, string settingKey, int? min, int? max)
    {
        if (!_bounds.TryGetValue((planId, settingKey), out var rows))
        {
            rows = [];
            _bounds[(planId, settingKey)] = rows;
        }

        rows.Add(new BoundRow(min, max));
    }

    /// <summary>Seeds a subject subscription.</summary>
    public void SeedSubscription(
        string subjectId, string planId, string status = "active", DateTimeOffset? expiresAtUtc = null) =>
        _subscriptions[subjectId] = new Subscription(planId, status, expiresAtUtc);

    /// <summary>Seeds consumed quota units for a subject/metric/window.</summary>
    public void SeedUsage(string subjectId, string metricId, string windowKey, long usedCount) =>
        _usage[(subjectId, metricId, windowKey)] = usedCount;

    // ---------- IEntitlementSnapshotSource ----------

    /// <inheritdoc />
    public Result<EntitlementSnapshot> GetSnapshot(BucketSubjectKey subject)
    {
        var planId = ResolvePlanId(subject.ToString());
        var grants = new HashSet<FeatureId>();
        foreach (var ((plan, feature), row) in _entitlements)
        {
            if (string.Equals(plan, planId, StringComparison.Ordinal) && row.IsIncluded && FeatureId.TryFrom(PlainString.From(feature), out var id))
            {
                grants.Add(id);
            }
        }

        var bounds = new Dictionary<SettingKey, NumericBound>();
        foreach (var ((plan, key), rows) in _bounds)
        {
            if (!string.Equals(plan, planId, StringComparison.Ordinal))
            {
                continue;
            }

            var mins = rows.Where(r => r.Min.HasValue).Select(r => r.Min!.Value).ToList();
            var maxs = rows.Where(r => r.Max.HasValue).Select(r => r.Max!.Value).ToList();
            if (!SettingKey.TryFrom(PlainString.From(key), out var setting))
            {
                continue;
            }

            if (mins.Count > 0 || maxs.Count > 0)
            {
                bounds[setting] = new NumericBound(
                    mins.Count > 0 ? PlainInt.From(mins.Max()) : null,
                    maxs.Count > 0 ? PlainInt.From(maxs.Min()) : null);
            }
        }

        return Result<EntitlementSnapshot>.Ok(new EntitlementSnapshot(
            subject,
            PlanTierId.From(PlainString.From(planId)),
            grants,
            bounds,
            UtcTimestamp.Now(_clock)));
    }

    // ---------- IQuotaSnapshotSource ----------

    // Explicit: both snapshot interfaces expose GetSnapshot — C# cannot
    // overload on return type (mirrors SqliteEntitlementRepository).
    Result<QuotaSnapshot> IQuotaSnapshotSource.GetSnapshot(BucketSubjectKey subject) =>
        GetQuotaSnapshot(subject);

    /// <summary>Materializes the quota snapshot (public named entry).</summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "invalid window mapped to error result")]
    public Result<QuotaSnapshot> GetQuotaSnapshot(BucketSubjectKey subject)
    {
        var planId = ResolvePlanId(subject.ToString());
        var now = _clock.GetUtcNow();
        var limits = new Dictionary<QuotaMetricId, NonNegativeInt>();
        var windowKinds = new Dictionary<QuotaMetricId, string>();
        foreach (var ((plan, metric), row) in _quotaLimits)
        {
            if (string.Equals(plan, planId, StringComparison.Ordinal) && QuotaMetricId.TryFrom(PlainString.From(metric), out var id))
            {
                limits[id] = NonNegativeInt.From(PlainInt.From(row.MaxLimit));
                windowKinds[id] = row.WindowKind;
            }
        }

        var usage = new Dictionary<QuotaMetricId, NonNegativeInt>();
        var windowStart = DateTimeOffset.MaxValue;
        var resetAt = DateTimeOffset.MaxValue;
        foreach (var (metric, kind) in windowKinds)
        {
            var (key, start, reset) = WindowFor(kind, now);
            if (start < windowStart)
            {
                windowStart = start;
            }

            if (reset < resetAt)
            {
                resetAt = reset;
            }

            _usage.TryGetValue((subject.ToString(), metric.ToString(), key), out var used);
            usage[metric] = NonNegativeInt.From(PlainInt.From((int)Math.Min(used, int.MaxValue)));
        }

        if (windowKinds.Count == 0)
        {
            windowStart = now;
            resetAt = now.AddDays(1);
        }
        else if (windowStart >= resetAt)
        {
            return Result<QuotaSnapshot>.Err(AccessErrors.QuotaWindowInvalid());
        }

        return Result<QuotaSnapshot>.Ok(new QuotaSnapshot(
            subject,
            UtcTimestamp.From(UtcInstant.From(windowStart)),
            UtcTimestamp.From(UtcInstant.From(resetAt)),
            usage,
            limits));
    }

    // ---------- IEntitlementPolicy ----------

    /// <inheritdoc />
    public EntitlementRequirement? RequirementFor(FeatureId feature)
    {
        EntitlementRequirement? best = null;
        var bestRank = int.MaxValue;
        foreach (var ((planId, featureId), row) in _entitlements)
        {
            if (!row.IsIncluded || !string.Equals(featureId, feature.ToString(), StringComparison.Ordinal))
            {
                continue;
            }

            if (!_plans.TryGetValue(planId, out var plan) || !plan.IsActive)
            {
                continue;
            }

            if (plan.Rank >= bestRank)
            {
                continue;
            }

            bestRank = plan.Rank;
            best = new EntitlementRequirement(
                PlanTierId.From(PlainString.From(planId)),
                ParsePresentation(row.PresentationMode),
                row.ActionKey is { } key
                    ? UpgradeActionKey.From(PlainString.From(key))
                    : UpgradeActionKey.From(PlainString.From("upgrade_plan")));
        }

        return best;
    }

    // ---------- internals (mirrors SqliteEntitlementRepository) ----------

    private string ResolvePlanId(string subjectId)
    {
        if (_subscriptions.TryGetValue(subjectId, out var subscription)
            && subscription.Status is "active" or "trialing"
            && (subscription.ExpiresAtUtc is null || subscription.ExpiresAtUtc > _clock.GetUtcNow())
            && _plans.TryGetValue(subscription.PlanId, out var plan)
            && plan.IsActive)
        {
            return subscription.PlanId;
        }

        return FreePlanId;
    }

    private static (string Key, DateTimeOffset Start, DateTimeOffset Reset) WindowFor(string kind, DateTimeOffset now)
    {
        var utc = now.UtcDateTime;
        return kind switch
        {
            "weekly" => (
                $"w:{ISOWeek.GetYear(utc)}-W{ISOWeek.GetWeekOfYear(utc):00}",
                new DateTimeOffset(utc.Date.AddDays(-(int)utc.DayOfWeek + (utc.DayOfWeek == DayOfWeek.Sunday ? -6 : 1))),
                NextMonday(utc)),
            "monthly" => (
                $"m:{utc.Year:D4}-{utc.Month:D2}",
                new DateTimeOffset(utc.Year, utc.Month, 1, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(utc.Year, utc.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1)),
            "none" => ("all", DateTimeOffset.UnixEpoch, new DateTimeOffset(9999, 12, 31, 0, 0, 0, TimeSpan.Zero)),
            _ => ($"d:{utc.Year:D4}-{utc.Month:D2}-{utc.Day:D2}",
                new DateTimeOffset(utc.Date, TimeSpan.Zero),
                new DateTimeOffset(utc.Date, TimeSpan.Zero).AddDays(1)),
        };
    }

    private static DateTimeOffset NextMonday(DateTime utc)
    {
        var daysUntilMonday = ((int)DayOfWeek.Monday - (int)utc.DayOfWeek + 7) % 7;
        if (daysUntilMonday == 0)
        {
            daysUntilMonday = 7;
        }

        return new DateTimeOffset(utc.Date.AddDays(daysUntilMonday), TimeSpan.Zero);
    }

    private static UpgradePresentationMode ParsePresentation(string raw) =>
        raw switch
        {
            "locked_badge" => UpgradePresentationMode.LockedBadge,
            "interactive_preview" => UpgradePresentationMode.InteractivePreview,
            "blurred_overlay" => UpgradePresentationMode.BlurredOverlay,
            "hard_redirect" => UpgradePresentationMode.HardRedirect,
            _ => UpgradePresentationMode.LockedBadge,
        };
}
