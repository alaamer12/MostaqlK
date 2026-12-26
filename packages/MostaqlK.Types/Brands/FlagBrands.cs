using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded identifier for a declarative flag targeting rule
/// (<c>^[a-z0-9][a-z0-9_.:-]*$</c>), built on Tier 1 <see cref="LowercaseString"/>.
/// Stable across config reloads so overrides and audits can reference a rule
/// deterministically.
/// </summary>
[JsonConverter(typeof(FlagRuleIdJsonConverter))]
public readonly partial record struct FlagRuleId
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.:-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("flag rule id"));
    private readonly LowercaseString _primitive;

    private FlagRuleId(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="FlagRuleId"/> from <paramref name="input"/>.</summary>
    public static FlagRuleId From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="FlagRuleId"/>.</summary>
    public static bool TryFrom(PlainString input, out FlagRuleId id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new FlagRuleId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 branded opaque subject key used for sticky percentage bucketing
/// (install id, account id, consumer id). Trimmed non-blank, bounded length;
/// carries no semantics beyond stable identity within a rollout.
/// </summary>
[JsonConverter(typeof(BucketSubjectKeyJsonConverter))]
public readonly record struct BucketSubjectKey
{
    private const int MaxLength = 200;
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("bucket subject key"));
    private readonly NonEmptyString _primitive;

    private BucketSubjectKey(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="BucketSubjectKey"/> from <paramref name="input"/>.</summary>
    public static BucketSubjectKey From(PlainString input)
    {
        var parsed = BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel);
        if (parsed.Value.Length > MaxLength)
        {
            throw new ArgumentException($"Bucket subject key exceeds {MaxLength} characters.", nameof(input));
        }

        return new BucketSubjectKey(parsed);
    }

    /// <summary>Attempts to parse and trim <paramref name="input"/> into a <see cref="BucketSubjectKey"/>.</summary>
    public static bool TryFrom(PlainString input, out BucketSubjectKey key)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString parsed)
            || parsed.Value.Length > MaxLength)
        {
            key = default;
            return false;
        }

        key = new BucketSubjectKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FlagRuleId"/>.</summary>
public sealed class FlagRuleIdJsonConverter : CanonicalBrandJsonConverter<FlagRuleId>
{
    /// <inheritdoc />
    protected override FlagRuleId ParseFromJson(PlainString raw) => FlagRuleId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FlagRuleId value) => value.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="BucketSubjectKey"/>.</summary>
public sealed class BucketSubjectKeyJsonConverter : CanonicalBrandJsonConverter<BucketSubjectKey>
{
    /// <inheritdoc />
    protected override BucketSubjectKey ParseFromJson(PlainString raw) => BucketSubjectKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(BucketSubjectKey value) => value.AsPlain();
}
