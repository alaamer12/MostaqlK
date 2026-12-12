using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded identifier for a monitored website (<c>mostaql</c>, <c>nafezly</c>, ...),
/// built on Tier 1 <see cref="LowercaseString"/>. Maps directly onto the DB <c>source_id</c> column,
/// preferences container, secrets key, and source registry without enum-to-string lookup tables.
/// </summary>
[JsonConverter(typeof(SourceIdJsonConverter))]
public readonly partial record struct SourceId
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("source id"));
    private readonly LowercaseString _primitive;

    private SourceId(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    private static SourceId Known(PlainString literal) =>
        new(LowercaseString.FromNormalized(literal));

    /// <summary>The first registered source; also the identity legacy pre-source rows belong to.</summary>
    public static SourceId Mostaql { get; } = Known(PlainString.From("mostaql"));

    /// <summary>Compatibility owner for rows predating multi-source storage.</summary>
    public static SourceId LegacyDefaultSource { get; } = Mostaql;

    /// <summary>Creates a validated <see cref="SourceId"/> from <paramref name="input"/>.</summary>
    public static SourceId From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="SourceId"/>.</summary>
    public static bool TryFrom(PlainString input, out SourceId id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new SourceId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 canonical dot-delimited identifier for a platform capability at any hierarchy depth
/// (<c>^[a-z0-9_]+(?:\.[a-z0-9_]+)*$</c>), built on Tier 1 <see cref="LowercaseString"/>.
/// </summary>
[JsonConverter(typeof(CapabilityIdJsonConverter))]
public readonly partial record struct CapabilityId
{
    [GeneratedRegex(@"^[a-z0-9_]+(?:\.[a-z0-9_]+)*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PathPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("capability id"));
    private readonly LowercaseString _primitive;

    private CapabilityId(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="CapabilityId"/> from <paramref name="input"/>.</summary>
    public static CapabilityId From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, PathPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="CapabilityId"/>.</summary>
    public static bool TryFrom(PlainString input, out CapabilityId id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, PathPattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new CapabilityId(parsed);
        return true;
    }

    /// <summary>Immediate parent capability (before the last <c>'.'</c>), or <see langword="null"/> for roots.</summary>
    public CapabilityId? Parent =>
        _primitive != default && _primitive.TrySliceBeforeLast('.', out LowercaseString parent)
            ? new CapabilityId(parent)
            : null;

    /// <summary>Returns <see langword="true"/> when this capability sits strictly below <paramref name="ancestor"/>.</summary>
    public PlainBool IsChildOf(CapabilityId ancestor)
    {
        if (_primitive == default || ancestor._primitive == default)
        {
            return PlainBool.False;
        }

        CapabilityId? cursor = Parent;
        while (cursor is { } parent)
        {
            if (parent == ancestor)
            {
                return PlainBool.True;
            }

            cursor = parent.Parent;
        }

        return PlainBool.False;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 branded feature-flag identifier (<c>^[a-z][a-z0-9_.-]*$</c>),
/// built on Tier 1 <see cref="LowercaseString"/>.
/// </summary>
[JsonConverter(typeof(FeatureFlagKeyJsonConverter))]
public readonly partial record struct FeatureFlagKey
{
    [GeneratedRegex(@"^[a-z][a-z0-9_.-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("feature flag key"));
    private readonly LowercaseString _primitive;

    private FeatureFlagKey(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="FeatureFlagKey"/> from <paramref name="input"/>.</summary>
    public static FeatureFlagKey From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="FeatureFlagKey"/>.</summary>
    public static bool TryFrom(PlainString input, out FeatureFlagKey key)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            key = default;
            return false;
        }

        key = new FeatureFlagKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 branded persisted settings key (<c>preferences.dat</c>), built on Tier 1
/// <see cref="NonEmptyString"/>.
/// </summary>
[JsonConverter(typeof(SettingKeyJsonConverter))]
public readonly record struct SettingKey
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("setting key"));
    private readonly NonEmptyString _primitive;

    private SettingKey(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="SettingKey"/> from <paramref name="input"/>.</summary>
    public static SettingKey From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <summary>Attempts to parse and trim <paramref name="input"/> into a <see cref="SettingKey"/>.</summary>
    public static bool TryFrom(PlainString input, out SettingKey key)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString parsed))
        {
            key = default;
            return false;
        }

        key = new SettingKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="SourceId"/>.</summary>
public sealed class SourceIdJsonConverter : CanonicalBrandJsonConverter<SourceId>
{
    /// <inheritdoc />
    protected override SourceId ParseFromJson(PlainString raw) => SourceId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(SourceId value) => value.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="CapabilityId"/>.</summary>
public sealed class CapabilityIdJsonConverter : CanonicalBrandJsonConverter<CapabilityId>
{
    /// <inheritdoc />
    protected override CapabilityId ParseFromJson(PlainString raw) => CapabilityId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(CapabilityId value) => value.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FeatureFlagKey"/>.</summary>
public sealed class FeatureFlagKeyJsonConverter : CanonicalBrandJsonConverter<FeatureFlagKey>
{
    /// <inheritdoc />
    protected override FeatureFlagKey ParseFromJson(PlainString raw) => FeatureFlagKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FeatureFlagKey value) => value.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="SettingKey"/>.</summary>
public sealed class SettingKeyJsonConverter : CanonicalBrandJsonConverter<SettingKey>
{
    /// <inheritdoc />
    protected override SettingKey ParseFromJson(PlainString raw) => SettingKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(SettingKey value) => value.AsPlain();
}
