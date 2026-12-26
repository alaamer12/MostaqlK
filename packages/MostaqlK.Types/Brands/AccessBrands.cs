using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded identifier for an access-authority soul
/// (<c>ops.ff</c>, <c>sec.rbac</c>, <c>host.cap</c>, <c>cap.fc</c>,
/// <c>ent.plan</c>, <c>ent.quota</c>). Stable dotted-lowercase key used in
/// audit trails and pipeline registration validation.
/// </summary>
[JsonConverter(typeof(AccessSoulIdJsonConverter))]
public readonly partial record struct AccessSoulId
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("access soul id"));
    private readonly LowercaseString _primitive;

    private AccessSoulId(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="AccessSoulId"/> from <paramref name="input"/>.</summary>
    public static AccessSoulId From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into an <see cref="AccessSoulId"/>.</summary>
    public static bool TryFrom(PlainString input, out AccessSoulId id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new AccessSoulId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="AccessSoulId"/>.</summary>
public sealed class AccessSoulIdJsonConverter : CanonicalBrandJsonConverter<AccessSoulId>
{
    /// <inheritdoc />
    protected override AccessSoulId ParseFromJson(PlainString raw) => AccessSoulId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(AccessSoulId value) => value.AsPlain();
}

/// <summary>
/// Tier 2 branded identifier for a gated feature or capability
/// (<c>rel.features.sniper_scoring</c>, <c>cap.column.budget</c>). Domain-pure:
/// carries no pricing, plan, or rollout semantics — those live in the souls.
/// </summary>
[JsonConverter(typeof(FeatureIdJsonConverter))]
public readonly partial record struct FeatureId
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("feature id"));
    private readonly LowercaseString _primitive;

    private FeatureId(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="FeatureId"/> from <paramref name="input"/>.</summary>
    public static FeatureId From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="FeatureId"/>.</summary>
    public static bool TryFrom(PlainString input, out FeatureId id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new FeatureId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FeatureId"/>.</summary>
public sealed class FeatureIdJsonConverter : CanonicalBrandJsonConverter<FeatureId>
{
    /// <inheritdoc />
    protected override FeatureId ParseFromJson(PlainString raw) => FeatureId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FeatureId value) => value.AsPlain();
}

/// <summary>
/// Tier 2 branded identifier for a commercial plan tier
/// (<c>free</c>, <c>pro</c>, <c>team</c>). Entitlement-only: never evaluated
/// by ops flags or source capabilities.
/// </summary>
[JsonConverter(typeof(PlanTierIdJsonConverter))]
public readonly partial record struct PlanTierId
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("plan tier id"));
    private readonly LowercaseString _primitive;

    private PlanTierId(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="PlanTierId"/> from <paramref name="input"/>.</summary>
    public static PlanTierId From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="PlanTierId"/>.</summary>
    public static bool TryFrom(PlainString input, out PlanTierId id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new PlanTierId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="PlanTierId"/>.</summary>
public sealed class PlanTierIdJsonConverter : CanonicalBrandJsonConverter<PlanTierId>
{
    /// <inheritdoc />
    protected override PlanTierId ParseFromJson(PlainString raw) => PlanTierId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(PlanTierId value) => value.AsPlain();
}

/// <summary>
/// Tier 2 branded identifier for a usage-quota metric
/// (<c>requests_per_minute</c>, <c>detail_fetches_per_day</c>,
/// <c>saved_queries</c>). Periodic counters owned by the quota soul.
/// </summary>
[JsonConverter(typeof(QuotaMetricIdJsonConverter))]
public readonly partial record struct QuotaMetricId
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("quota metric id"));
    private readonly LowercaseString _primitive;

    private QuotaMetricId(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="QuotaMetricId"/> from <paramref name="input"/>.</summary>
    public static QuotaMetricId From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="QuotaMetricId"/>.</summary>
    public static bool TryFrom(PlainString input, out QuotaMetricId id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new QuotaMetricId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="QuotaMetricId"/>.</summary>
public sealed class QuotaMetricIdJsonConverter : CanonicalBrandJsonConverter<QuotaMetricId>
{
    /// <inheritdoc />
    protected override QuotaMetricId ParseFromJson(PlainString raw) => QuotaMetricId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(QuotaMetricId value) => value.AsPlain();
}

/// <summary>
/// Tier 2 branded identifier for a security/RBAC policy outcome
/// (<c>rbac.source.manage</c>, <c>auth.session.valid</c>). Produced by the
/// security soul; never a billing concept.
/// </summary>
[JsonConverter(typeof(PolicyCodeJsonConverter))]
public readonly partial record struct PolicyCode
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("policy code"));
    private readonly LowercaseString _primitive;

    private PolicyCode(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="PolicyCode"/> from <paramref name="input"/>.</summary>
    public static PolicyCode From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="PolicyCode"/>.</summary>
    public static bool TryFrom(PlainString input, out PolicyCode id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new PolicyCode(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="PolicyCode"/>.</summary>
public sealed class PolicyCodeJsonConverter : CanonicalBrandJsonConverter<PolicyCode>
{
    /// <inheritdoc />
    protected override PolicyCode ParseFromJson(PlainString raw) => PolicyCode.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(PolicyCode value) => value.AsPlain();
}

/// <summary>
/// Tier 2 branded identifier for a monetization action key
/// (<c>upgrade_to_pro</c>, <c>buy_connects</c>). Deep-link/telemetry key —
/// carries no price or entitlement semantics.
/// </summary>
[JsonConverter(typeof(UpgradeActionKeyJsonConverter))]
public readonly partial record struct UpgradeActionKey
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("upgrade action key"));
    private readonly LowercaseString _primitive;

    private UpgradeActionKey(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="UpgradeActionKey"/> from <paramref name="input"/>.</summary>
    public static UpgradeActionKey From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into an <see cref="UpgradeActionKey"/>.</summary>
    public static bool TryFrom(PlainString input, out UpgradeActionKey id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new UpgradeActionKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="UpgradeActionKey"/>.</summary>
public sealed class UpgradeActionKeyJsonConverter : CanonicalBrandJsonConverter<UpgradeActionKey>
{
    /// <inheritdoc />
    protected override UpgradeActionKey ParseFromJson(PlainString raw) => UpgradeActionKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(UpgradeActionKey value) => value.AsPlain();
}

/// <summary>
/// Tier 2 branded rank of an access-authority soul in the fixed ladder
/// (10 ops flag → 20 security → 30 host → 40 source capability → 50
/// entitlement → 60 quota → 99 terminal). Lower rank wins; ties are resolved
/// by registration order at pipeline build time.
/// </summary>
public readonly record struct AccessTierRank
{
    private const int MinValue = 1;
    private const int MaxValue = 999;
    private readonly PositiveInt _primitive;

    private AccessTierRank(PositiveInt primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveInt"/> primitive.</summary>
    public PositiveInt Primitive => _primitive;

    /// <summary>Creates a validated <see cref="AccessTierRank"/> from <paramref name="input"/>.</summary>
    /// <remarks><see cref="PositiveInt.From"/> throws on non-positive input; use <see cref="TryFrom"/> to probe.</remarks>
    public static AccessTierRank From(PlainInt input)
    {
        var parsed = PositiveInt.From(input);
        if (parsed.Value > MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(input), input, $"Access tier rank must be <= {MaxValue}.");
        }

        return new AccessTierRank(parsed);
    }

    /// <summary>Creates a validated <see cref="AccessTierRank"/> from an integer.</summary>
    public static AccessTierRank FromInt(int value) => From(PlainInt.From(value));

    /// <summary>Attempts to create a validated <see cref="AccessTierRank"/>.</summary>
    public static bool TryFrom(PlainInt input, out AccessTierRank rank)
    {
        if (input.Value <= 0 || input.Value > MaxValue)
        {
            rank = default;
            return false;
        }

        rank = new AccessTierRank(PositiveInt.From(input));
        return true;
    }

    /// <summary>Attempts to create a validated <see cref="AccessTierRank"/> from an integer.</summary>
    public static bool TryFromInt(int value, out AccessTierRank rank) => TryFrom(PlainInt.From(value), out rank);

    /// <summary>Numeric value for ordering comparisons.</summary>
    public int Value => _primitive.Value;

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Canonical tier ranks for the fixed access ladder.</summary>
public static class AccessTierRanks
{
    /// <summary>Tier 10 — ops feature flag soul (<c>/ff</c>).</summary>
    public static AccessTierRank FeatureFlag => AccessTierRank.FromInt(10);

    /// <summary>Tier 20 — security / RBAC soul.</summary>
    public static AccessTierRank SecurityPolicy => AccessTierRank.FromInt(20);

    /// <summary>Tier 30 — host capability soul.</summary>
    public static AccessTierRank HostCapability => AccessTierRank.FromInt(30);

    /// <summary>Tier 40 — source capability soul (<c>/fc</c>).</summary>
    public static AccessTierRank SourceCapability => AccessTierRank.FromInt(40);

    /// <summary>Tier 50 — entitlement plan soul.</summary>
    public static AccessTierRank EntitlementPlan => AccessTierRank.FromInt(50);

    /// <summary>Tier 60 — usage quota soul.</summary>
    public static AccessTierRank UsageQuota => AccessTierRank.FromInt(60);

    /// <summary>Tier 99 — terminal rung producing <c>Allowed</c>/<c>Degraded</c>.</summary>
    public static AccessTierRank Terminal => AccessTierRank.FromInt(99);
}
