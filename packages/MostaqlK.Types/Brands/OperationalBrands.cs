using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 positive persistent row identifier for a downloaded project attachment asset.
/// </summary>
[JsonConverter(typeof(AssetIdJsonConverter))]
public readonly record struct AssetId
{
    private readonly PositiveLong _primitive;
    private AssetId(PositiveLong primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveLong"/> value.</summary>
    public PositiveLong Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainLong"/>.</summary>
    public static AssetId From(PlainLong input) => new(PositiveLong.From(input));

    /// <summary>Attempts to construct a valid <see cref="AssetId"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainLong input, out AssetId id)
    {
        if (!PositiveLong.TryFrom(input, out PositiveLong parsed))
        {
            id = default;
            return false;
        }

        id = new AssetId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="AssetId"/> as a JSON integer.</summary>
public sealed class AssetIdJsonConverter : JsonConverter<AssetId>
{
    /// <inheritdoc />
    public override AssetId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        AssetId.From(PlainLong.From(reader.GetInt64()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, AssetId value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 positive persistent identifier for a stored profile read snapshot.
/// </summary>
[JsonConverter(typeof(SnapshotIdJsonConverter))]
public readonly record struct SnapshotId
{
    private readonly PositiveLong _primitive;
    private SnapshotId(PositiveLong primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveLong"/> value.</summary>
    public PositiveLong Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainLong"/>.</summary>
    public static SnapshotId From(PlainLong input) => new(PositiveLong.From(input));

    /// <summary>Attempts to construct a valid <see cref="SnapshotId"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainLong input, out SnapshotId id)
    {
        if (!PositiveLong.TryFrom(input, out PositiveLong parsed))
        {
            id = default;
            return false;
        }

        id = new SnapshotId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="SnapshotId"/> as a JSON integer.</summary>
public sealed class SnapshotIdJsonConverter : JsonConverter<SnapshotId>
{
    /// <inheritdoc />
    public override SnapshotId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        SnapshotId.From(PlainLong.From(reader.GetInt64()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SnapshotId value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 positive persistent identifier for an ingestion work-queue item.
/// </summary>
[JsonConverter(typeof(WorkItemIdJsonConverter))]
public readonly record struct WorkItemId
{
    private readonly PositiveLong _primitive;
    private WorkItemId(PositiveLong primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveLong"/> value.</summary>
    public PositiveLong Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainLong"/>.</summary>
    public static WorkItemId From(PlainLong input) => new(PositiveLong.From(input));

    /// <summary>Attempts to construct a valid <see cref="WorkItemId"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainLong input, out WorkItemId id)
    {
        if (!PositiveLong.TryFrom(input, out PositiveLong parsed))
        {
            id = default;
            return false;
        }

        id = new WorkItemId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="WorkItemId"/> as a JSON integer.</summary>
public sealed class WorkItemIdJsonConverter : JsonConverter<WorkItemId>
{
    /// <inheritdoc />
    public override WorkItemId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        WorkItemId.From(PlainLong.From(reader.GetInt64()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, WorkItemId value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 non-blank source-scoped performer (freelancer/bidder) key.
/// </summary>
[JsonConverter(typeof(PerformerKeyJsonConverter))]
public readonly record struct PerformerKey
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("performer key"));
    private readonly NonEmptyString _primitive;
    private PerformerKey(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="PerformerKey"/> from <paramref name="input"/>.</summary>
    public static PerformerKey From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="PerformerKey"/>.</summary>
    public static bool TryFrom(PlainString input, out PerformerKey key)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString parsed))
        {
            key = default;
            return false;
        }

        key = new PerformerKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="PerformerKey"/> as a flat JSON string.</summary>
public sealed class PerformerKeyJsonConverter : CanonicalBrandJsonConverter<PerformerKey>
{
    /// <inheritdoc />
    protected override PerformerKey ParseFromJson(PlainString raw) => PerformerKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(PerformerKey value) => value.AsPlain();
}

/// <summary>
/// Tier 2 lowercase storage key naming a protected secret row in the encrypted secrets table.
/// </summary>
[JsonConverter(typeof(SecretKeyJsonConverter))]
public readonly partial record struct SecretKey
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9._:-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Pattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("secret key"));
    private readonly LowercaseString _primitive;
    private SecretKey(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="SecretKey"/> from <paramref name="input"/>.</summary>
    public static SecretKey From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, Pattern(), BrandLabel));

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="SecretKey"/>.</summary>
    public static bool TryFrom(PlainString input, out SecretKey key)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, Pattern(), out LowercaseString parsed))
        {
            key = default;
            return false;
        }

        key = new SecretKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="SecretKey"/> as a flat JSON string.</summary>
public sealed class SecretKeyJsonConverter : CanonicalBrandJsonConverter<SecretKey>
{
    /// <inheritdoc />
    protected override SecretKey ParseFromJson(PlainString raw) => SecretKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(SecretKey value) => value.AsPlain();
}

/// <summary>
/// Tier 2 lowercase identifier naming a modular SQLite schema migration owner (<c>core</c>, <c>mostaql</c>, ...).
/// </summary>
[JsonConverter(typeof(SchemaModuleIdJsonConverter))]
public readonly partial record struct SchemaModuleId
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9._-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Pattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("schema module id"));
    private readonly LowercaseString _primitive;
    private SchemaModuleId(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="SchemaModuleId"/> from <paramref name="input"/>.</summary>
    public static SchemaModuleId From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, Pattern(), BrandLabel));

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="SchemaModuleId"/>.</summary>
    public static bool TryFrom(PlainString input, out SchemaModuleId id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, Pattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new SchemaModuleId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="SchemaModuleId"/> as a flat JSON string.</summary>
public sealed class SchemaModuleIdJsonConverter : CanonicalBrandJsonConverter<SchemaModuleId>
{
    /// <inheritdoc />
    protected override SchemaModuleId ParseFromJson(PlainString raw) => SchemaModuleId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(SchemaModuleId value) => value.AsPlain();
}

/// <summary>
/// Tier 2 non-blank operation / logical run correlation identifier.
/// </summary>
[JsonConverter(typeof(OperationIdJsonConverter))]
public readonly record struct OperationId
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("operation id"));
    private readonly NonEmptyString _primitive;
    private OperationId(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="OperationId"/> from <paramref name="input"/>.</summary>
    public static OperationId From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <summary>Attempts to parse <paramref name="input"/> into an <see cref="OperationId"/>.</summary>
    public static bool TryFrom(PlainString input, out OperationId id)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString parsed))
        {
            id = default;
            return false;
        }

        id = new OperationId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="OperationId"/> as a flat JSON string.</summary>
public sealed class OperationIdJsonConverter : CanonicalBrandJsonConverter<OperationId>
{
    /// <inheritdoc />
    protected override OperationId ParseFromJson(PlainString raw) => OperationId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(OperationId value) => value.AsPlain();
}

/// <summary>
/// Tier 2 non-blank monotonic lease fencing token preventing split-brain worker commits.
/// </summary>
[JsonConverter(typeof(FencingTokenJsonConverter))]
public readonly record struct FencingToken
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("fencing token"));
    private readonly NonEmptyString _primitive;
    private FencingToken(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="FencingToken"/> from <paramref name="input"/>.</summary>
    public static FencingToken From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="FencingToken"/>.</summary>
    public static bool TryFrom(PlainString input, out FencingToken token)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString parsed))
        {
            token = default;
            return false;
        }

        token = new FencingToken(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FencingToken"/> as a flat JSON string.</summary>
public sealed class FencingTokenJsonConverter : CanonicalBrandJsonConverter<FencingToken>
{
    /// <inheritdoc />
    protected override FencingToken ParseFromJson(PlainString raw) => FencingToken.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FencingToken value) => value.AsPlain();
}

/// <summary>
/// Tier 2 canonical lowercase key identifying a standard user/source profile facet in <c>ProfileCanon</c>.
/// </summary>
[JsonConverter(typeof(ProfileCanonKeyJsonConverter))]
public readonly partial record struct ProfileCanonKey
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Pattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("profile canon key"));
    private readonly LowercaseString _primitive;
    private ProfileCanonKey(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="ProfileCanonKey"/> from <paramref name="input"/>.</summary>
    public static ProfileCanonKey From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, Pattern(), BrandLabel));

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="ProfileCanonKey"/>.</summary>
    public static bool TryFrom(PlainString input, out ProfileCanonKey key)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, Pattern(), out LowercaseString parsed))
        {
            key = default;
            return false;
        }

        key = new ProfileCanonKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ProfileCanonKey"/> as a flat JSON string.</summary>
public sealed class ProfileCanonKeyJsonConverter : CanonicalBrandJsonConverter<ProfileCanonKey>
{
    /// <inheritdoc />
    protected override ProfileCanonKey ParseFromJson(PlainString raw) => ProfileCanonKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(ProfileCanonKey value) => value.AsPlain();
}

/// <summary>
/// Tier 2 validated 64-character lowercase SHA-256 hex digest.
/// </summary>
[JsonConverter(typeof(Sha256HexJsonConverter))]
public readonly partial record struct Sha256Hex
{
    [GeneratedRegex(@"^[0-9a-f]{64}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Pattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("SHA-256 hex digest"));
    private readonly LowercaseString _primitive;
    private Sha256Hex(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="Sha256Hex"/> from <paramref name="input"/>.</summary>
    public static Sha256Hex From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, Pattern(), BrandLabel));

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="Sha256Hex"/>.</summary>
    public static bool TryFrom(PlainString input, out Sha256Hex digest)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, Pattern(), out LowercaseString parsed))
        {
            digest = default;
            return false;
        }

        digest = new Sha256Hex(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="Sha256Hex"/> as a flat JSON string.</summary>
public sealed class Sha256HexJsonConverter : CanonicalBrandJsonConverter<Sha256Hex>
{
    /// <inheritdoc />
    protected override Sha256Hex ParseFromJson(PlainString raw) => Sha256Hex.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(Sha256Hex value) => value.AsPlain();
}

