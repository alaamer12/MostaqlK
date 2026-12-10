using System.Text.Json.Serialization;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>Tier 2 site-scoped positive project ID built on <see cref="PositiveLong"/>.</summary>
public readonly record struct SiteProjectId
{
    private readonly PositiveLong _primitive;
    private SiteProjectId(PositiveLong primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveLong"/> primitive.</summary>
    public PositiveLong Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainLong"/>.</summary>
    public static SiteProjectId From(PlainLong input) => new(PositiveLong.From(input));

    /// <summary>Try creation point from <see cref="PlainLong"/>.</summary>
    public static bool TryFrom(PlainLong input, out SiteProjectId id)
    {
        if (!PositiveLong.TryFrom(input, out PositiveLong parsed))
        {
            id = default;
            return false;
        }

        id = new SiteProjectId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 internal positive database project ID built on <see cref="PositiveLong"/>.</summary>
public readonly record struct InternalProjectId
{
    private readonly PositiveLong _primitive;
    private InternalProjectId(PositiveLong primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveLong"/> primitive.</summary>
    public PositiveLong Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainLong"/>.</summary>
    public static InternalProjectId From(PlainLong input) => new(PositiveLong.From(input));

    /// <summary>Try creation point from <see cref="PlainLong"/>.</summary>
    public static bool TryFrom(PlainLong input, out InternalProjectId id)
    {
        if (!PositiveLong.TryFrom(input, out PositiveLong parsed))
        {
            id = default;
            return false;
        }

        id = new InternalProjectId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 positive owner identifier built on <see cref="PositiveLong"/>.</summary>
public readonly record struct OwnerId
{
    private readonly PositiveLong _primitive;
    private OwnerId(PositiveLong primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveLong"/> primitive.</summary>
    public PositiveLong Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainLong"/>.</summary>
    public static OwnerId From(PlainLong input) => new(PositiveLong.From(input));

    /// <summary>Try creation point from <see cref="PlainLong"/>.</summary>
    public static bool TryFrom(PlainLong input, out OwnerId id)
    {
        if (!PositiveLong.TryFrom(input, out PositiveLong parsed))
        {
            id = default;
            return false;
        }

        id = new OwnerId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 composite entity identity (<c>{source}:project:{id}</c>) built on <see cref="NonEmptyString"/>.</summary>
[JsonConverter(typeof(EntityCompositeKeyJsonConverter))]
public readonly record struct EntityCompositeKey
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("entity composite key"));
    private readonly NonEmptyString _primitive;
    private EntityCompositeKey(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to <see cref="PlainString"/>.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static EntityCompositeKey From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 opaque session cookie secret brand built on <see cref="NonEmptyString"/>.
/// Redacts <see cref="ToString"/> so accidental logging never leaks secret material.
/// </summary>
public readonly record struct SecretCookie
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("secret cookie"));
    private readonly NonEmptyString _primitive;
    private SecretCookie(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Explicit boundary accessor for HTTP/storage encryption boundaries only.</summary>
    public NonEmptyString ExposeSecretForBoundary() => _primitive;

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static SecretCookie From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <summary>Attempts to parse a non-blank cookie secret from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainString input, out SecretCookie secret)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString parsed))
        {
            secret = default;
            return false;
        }

        secret = new SecretCookie(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => "[REDACTED]";
}

/// <summary>
/// Tier 2 opaque auth token brand built on <see cref="NonEmptyString"/>.
/// Redacts <see cref="ToString"/> so accidental logging never leaks credentials.
/// </summary>
public readonly record struct AuthToken
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("auth token"));
    private readonly NonEmptyString _primitive;
    private AuthToken(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Explicit boundary accessor for credential transport boundaries only.</summary>
    public NonEmptyString ExposeTokenForBoundary() => _primitive;

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static AuthToken From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <inheritdoc />
    public override string ToString() => "[REDACTED]";
}

/// <summary>Tier 2 positive duration day count built on <see cref="PositiveInt"/>.</summary>
public readonly record struct DurationDays
{
    private readonly PositiveInt _primitive;
    private DurationDays(PositiveInt primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveInt"/> primitive.</summary>
    public PositiveInt Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainInt"/>.</summary>
    public static DurationDays From(PlainInt input) => new(PositiveInt.From(input));

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 non-negative proposal count built on <see cref="NonNegativeInt"/>.</summary>
public readonly record struct ProposalCount
{
    private readonly NonNegativeInt _primitive;
    private ProposalCount(NonNegativeInt primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonNegativeInt"/> primitive.</summary>
    public NonNegativeInt Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainInt"/>.</summary>
    public static ProposalCount From(PlainInt input) => new(NonNegativeInt.From(input));

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 positive per-source requests-per-minute ceiling built on <see cref="PositiveInt"/>.</summary>
public readonly record struct RateLimitRpm
{
    private readonly PositiveInt _primitive;
    private RateLimitRpm(PositiveInt primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveInt"/> primitive.</summary>
    public PositiveInt Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainInt"/>.</summary>
    public static RateLimitRpm From(PlainInt input) => new(PositiveInt.From(input));

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 positive poll interval in seconds built on <see cref="PositiveInt"/>.</summary>
public readonly record struct PollIntervalSeconds
{
    private readonly PositiveInt _primitive;
    private PollIntervalSeconds(PositiveInt primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveInt"/> primitive.</summary>
    public PositiveInt Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainInt"/>.</summary>
    public static PollIntervalSeconds From(PlainInt input) => new(PositiveInt.From(input));

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 non-blank project title built on <see cref="NonEmptyString"/>.</summary>
public readonly record struct ProjectTitle
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("project title"));
    private readonly NonEmptyString _primitive;
    private ProjectTitle(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static ProjectTitle From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 validated absolute HTTP/HTTPS project URL built on <see cref="NonEmptyString"/>.</summary>
public readonly record struct ProjectUrl
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("project URL"));
    private readonly NonEmptyString _primitive;
    private ProjectUrl(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainString"/> requiring an absolute HTTP/HTTPS URI.</summary>
    public static ProjectUrl From(PlainString input)
    {
        if (!TryFrom(input, out ProjectUrl url))
        {
            throw new ArgumentException($"Invalid absolute HTTP/HTTPS {BrandLabel} '{input}'.", nameof(input));
        }

        return url;
    }

    /// <summary>Attempts to parse a valid absolute HTTP/HTTPS URL.</summary>
    public static bool TryFrom(PlainString input, out ProjectUrl url)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString nonEmpty)
            || !Uri.TryCreate(nonEmpty.Value, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            url = default;
            return false;
        }

        url = new ProjectUrl(nonEmpty);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 non-blank skill display name built on <see cref="NonEmptyString"/>.</summary>
public readonly record struct SkillName
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("skill name"));
    private readonly NonEmptyString _primitive;
    private SkillName(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static SkillName From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 non-blank version tag built on <see cref="NonEmptyString"/>.</summary>
public readonly record struct VersionTag
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("version tag"));
    private readonly NonEmptyString _primitive;
    private VersionTag(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static VersionTag From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 non-blank filesystem path brand built on <see cref="NonEmptyString"/>.</summary>
public readonly record struct FilePathBrand
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("file path"));
    private readonly NonEmptyString _primitive;
    private FilePathBrand(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static FilePathBrand From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 canonical UTC timestamp brand built on Tier 1 <see cref="UtcInstant"/>.</summary>
public readonly record struct UtcTimestamp
{
    private readonly UtcInstant _primitive;
    private UtcTimestamp(UtcInstant primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="UtcInstant"/> primitive.</summary>
    public UtcInstant Primitive => _primitive;

    /// <summary>Creation point from a <see cref="UtcInstant"/>.</summary>
    public static UtcTimestamp From(UtcInstant instant) => new(instant);

    /// <summary>Captures the current UTC instant from <paramref name="clock"/>.</summary>
    public static UtcTimestamp Now(TimeProvider? clock = null) => new(UtcInstant.Now(clock));

    /// <summary>Attempts to parse a wire timestamp from <paramref name="input"/>.</summary>
    public static bool TryParse(PlainString input, out UtcTimestamp timestamp)
    {
        if (!UtcInstant.TryParse(input, out UtcInstant parsed))
        {
            timestamp = default;
            return false;
        }

        timestamp = new UtcTimestamp(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>Tier 2 non-blank diagnostic or UI reason message built on Tier 1 <see cref="NonEmptyString"/>.</summary>
public readonly record struct DiagnosticMessage
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("diagnostic message"));
    private readonly NonEmptyString _primitive;
    private DiagnosticMessage(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static DiagnosticMessage From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <summary>Attempts to parse a non-blank message from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainString input, out DiagnosticMessage message)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString parsed))
        {
            message = default;
            return false;
        }

        message = new DiagnosticMessage(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="EntityCompositeKey"/>.</summary>
public sealed class EntityCompositeKeyJsonConverter : CanonicalBrandJsonConverter<EntityCompositeKey>
{
    /// <inheritdoc />
    protected override EntityCompositeKey ParseFromJson(PlainString raw) => EntityCompositeKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(EntityCompositeKey value) => value.AsPlain();
}
