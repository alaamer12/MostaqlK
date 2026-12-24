using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 validated absolute HTTP/HTTPS URI (distinct from <see cref="ProjectUrl"/>), built on <see cref="NonEmptyString"/>.
/// </summary>
[JsonConverter(typeof(HttpUrlJsonConverter))]
public readonly record struct HttpUrl
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("HTTP URL"));
    private readonly NonEmptyString _primitive;
    private HttpUrl(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creation point from <see cref="PlainString"/> requiring an absolute HTTP/HTTPS URI.</summary>
    public static HttpUrl From(PlainString input)
    {
        if (!TryFrom(input, out HttpUrl url))
        {
            throw new ArgumentException($"Invalid absolute HTTP/HTTPS {BrandLabel} '{input}'.", nameof(input));
        }

        return url;
    }

    /// <summary>Attempts to parse a valid absolute HTTP/HTTPS URI.</summary>
    public static bool TryFrom(PlainString input, out HttpUrl url)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString nonEmpty)
            || !BrandCreationHelper.IsWellFormedUtf16(nonEmpty.AsPlain()).Value
            || !Uri.TryCreate(nonEmpty.Value, UriKind.Absolute, out Uri? uri)
            || (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal) && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)))
        {
            url = default;
            return false;
        }

        url = new HttpUrl(nonEmpty);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="HttpUrl"/> as a flat JSON string.</summary>
public sealed class HttpUrlJsonConverter : CanonicalBrandJsonConverter<HttpUrl>
{
    /// <inheritdoc />
    protected override HttpUrl ParseFromJson(PlainString raw) => HttpUrl.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(HttpUrl value) => value.AsPlain();
}

/// <summary>
/// Tier 2 validated HTTP status code in the closed interval <c>[100, 599]</c>.
/// </summary>
[JsonConverter(typeof(HttpStatusCodeValueJsonConverter))]
public readonly record struct HttpStatusCodeValue
{
    private readonly PositiveInt _primitive;
    private HttpStatusCodeValue(PositiveInt primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveInt"/> value.</summary>
    public PositiveInt Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainInt"/> requiring <c>100 &lt;= value &lt;= 599</c>.</summary>
    public static HttpStatusCodeValue From(PlainInt input)
    {
        if (!TryFrom(input, out HttpStatusCodeValue code))
        {
            throw new ArgumentOutOfRangeException(nameof(input), input.Value, "HTTP status code must be in [100, 599].");
        }

        return code;
    }

    /// <summary>Attempts to parse an HTTP status code in <c>[100, 599]</c>.</summary>
    public static bool TryFrom(PlainInt input, out HttpStatusCodeValue code)
    {
        if (!PositiveInt.TryFrom(input, out PositiveInt positive) || positive.Value is < 100 or > 599)
        {
            code = default;
            return false;
        }

        code = new HttpStatusCodeValue(positive);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="HttpStatusCodeValue"/> as a JSON integer.</summary>
public sealed class HttpStatusCodeValueJsonConverter : JsonConverter<HttpStatusCodeValue>
{
    /// <inheritdoc />
    public override HttpStatusCodeValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        HttpStatusCodeValue.From(PlainInt.From(reader.GetInt32()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, HttpStatusCodeValue value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 non-negative byte count built on <see cref="NonNegativeLong"/>.
/// </summary>
[JsonConverter(typeof(ByteSizeJsonConverter))]
public readonly record struct ByteSize
{
    private readonly NonNegativeLong _primitive;
    private ByteSize(NonNegativeLong primitive) => _primitive = primitive;

    /// <summary>Zero bytes.</summary>
    public static ByteSize Zero { get; } = new(NonNegativeLong.From(PlainLong.From(0L)));

    /// <summary>Underlying Tier 1 <see cref="NonNegativeLong"/> value.</summary>
    public NonNegativeLong Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainLong"/>.</summary>
    public static ByteSize From(PlainLong input) => new(NonNegativeLong.From(input));

    /// <summary>Attempts to construct a <see cref="ByteSize"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainLong input, out ByteSize size)
    {
        if (!NonNegativeLong.TryFrom(input, out NonNegativeLong nonNegative))
        {
            size = default;
            return false;
        }

        size = new ByteSize(nonNegative);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ByteSize"/> as a JSON integer.</summary>
public sealed class ByteSizeJsonConverter : JsonConverter<ByteSize>
{
    /// <inheritdoc />
    public override ByteSize Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        ByteSize.From(PlainLong.From(reader.GetInt64()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, ByteSize value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 bounded star rating in the closed interval <c>[0.0, 5.0]</c>, built on <see cref="NonNegativeDouble"/>.
/// </summary>
[JsonConverter(typeof(RatingScoreJsonConverter))]
public readonly record struct RatingScore
{
    private readonly NonNegativeDouble _primitive;
    private RatingScore(NonNegativeDouble primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonNegativeDouble"/> value.</summary>
    public NonNegativeDouble Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainDouble"/> requiring <c>0.0 &lt;= value &lt;= 5.0</c>.</summary>
    public static RatingScore From(PlainDouble input)
    {
        if (!TryFrom(input, out RatingScore rating))
        {
            throw new ArgumentOutOfRangeException(nameof(input), input.Value, "Rating score must be in [0.0, 5.0].");
        }

        return rating;
    }

    /// <summary>Attempts to parse a rating score in <c>[0.0, 5.0]</c>.</summary>
    public static bool TryFrom(PlainDouble input, out RatingScore rating)
    {
        if (!NonNegativeDouble.TryFrom(input, out NonNegativeDouble nonNegative) || nonNegative.Value > 5.0d)
        {
            rating = default;
            return false;
        }

        rating = new RatingScore(nonNegative);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="RatingScore"/> as a JSON number.</summary>
public sealed class RatingScoreJsonConverter : JsonConverter<RatingScore>
{
    /// <inheritdoc />
    public override RatingScore Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        RatingScore.From(PlainDouble.From(reader.GetDouble()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, RatingScore value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 normalized lowercase file extension without leading dot (e.g. <c>pdf</c>, <c>docx</c>).
/// </summary>
[JsonConverter(typeof(FileExtensionJsonConverter))]
public readonly partial record struct FileExtension
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Pattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("file extension"));
    private readonly LowercaseString _primitive;
    private FileExtension(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="FileExtension"/> from <paramref name="input"/>.</summary>
    public static FileExtension From(PlainString input)
    {
        if (!TryFrom(input, out FileExtension ext))
        {
            throw new ArgumentException($"Invalid {BrandLabel} '{input}'.", nameof(input));
        }

        return ext;
    }

    /// <summary>Attempts to normalize and parse <paramref name="input"/> into a <see cref="FileExtension"/>.</summary>
    public static bool TryFrom(PlainString input, out FileExtension ext)
    {
        string trimmed = input.Trim().Value.TrimStart('.');
        if (!BrandCreationHelper.TryParseLowercasePattern(PlainString.From(trimmed), Pattern(), out LowercaseString parsed))
        {
            ext = default;
            return false;
        }

        ext = new FileExtension(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FileExtension"/> as a flat JSON string.</summary>
public sealed class FileExtensionJsonConverter : CanonicalBrandJsonConverter<FileExtension>
{
    /// <inheritdoc />
    protected override FileExtension ParseFromJson(PlainString raw) => FileExtension.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FileExtension value) => value.AsPlain();
}

/// <summary>
/// Tier 2 validated hex color literal (<c>#RGB</c>, <c>#RRGGBB</c>, or <c>#AARRGGBB</c>).
/// </summary>
[JsonConverter(typeof(HexColorJsonConverter))]
public readonly partial record struct HexColor
{
    [GeneratedRegex(@"^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Pattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("hex color"));
    private readonly NonEmptyString _primitive;
    private HexColor(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="HexColor"/> from <paramref name="input"/>.</summary>
    public static HexColor From(PlainString input)
    {
        if (!TryFrom(input, out HexColor color))
        {
            throw new ArgumentException($"Invalid {BrandLabel} '{input}'.", nameof(input));
        }

        return color;
    }

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="HexColor"/>.</summary>
    public static bool TryFrom(PlainString input, out HexColor color)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString nonEmpty)
            || !Pattern().IsMatch(nonEmpty.Value))
        {
            color = default;
            return false;
        }

        color = new HexColor(nonEmpty);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="HexColor"/> as a flat JSON string.</summary>
public sealed class HexColorJsonConverter : CanonicalBrandJsonConverter<HexColor>
{
    /// <inheritdoc />
    protected override HexColor ParseFromJson(PlainString raw) => HexColor.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(HexColor value) => value.AsPlain();
}

/// <summary>
/// Tier 2 lowercase hostname / domain identifier (<c>mostaql.com</c>, <c>nafezly.com</c>, ...).
/// </summary>
[JsonConverter(typeof(DomainNameJsonConverter))]
public readonly partial record struct DomainName
{
    [GeneratedRegex(@"^[a-z0-9-]+(?:\.[a-z0-9-]+)*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Pattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("domain name"));
    private readonly LowercaseString _primitive;
    private DomainName(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="DomainName"/> from <paramref name="input"/>.</summary>
    public static DomainName From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, Pattern(), BrandLabel));

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="DomainName"/>.</summary>
    public static bool TryFrom(PlainString input, out DomainName domain)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, Pattern(), out LowercaseString parsed))
        {
            domain = default;
            return false;
        }

        domain = new DomainName(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="DomainName"/> as a flat JSON string.</summary>
public sealed class DomainNameJsonConverter : CanonicalBrandJsonConverter<DomainName>
{
    /// <inheritdoc />
    protected override DomainName ParseFromJson(PlainString raw) => DomainName.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(DomainName value) => value.AsPlain();
}

/// <summary>
/// Tier 2 non-blank HTTP cookie name.
/// </summary>
[JsonConverter(typeof(CookieNameJsonConverter))]
public readonly record struct CookieName
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("cookie name"));
    private readonly NonEmptyString _primitive;
    private CookieName(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="CookieName"/> from <paramref name="input"/>.</summary>
    public static CookieName From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="CookieName"/>.</summary>
    public static bool TryFrom(PlainString input, out CookieName name)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString parsed))
        {
            name = default;
            return false;
        }

        name = new CookieName(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="CookieName"/> as a flat JSON string.</summary>
public sealed class CookieNameJsonConverter : CanonicalBrandJsonConverter<CookieName>
{
    /// <inheritdoc />
    protected override CookieName ParseFromJson(PlainString raw) => CookieName.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(CookieName value) => value.AsPlain();
}

/// <summary>
/// Tier 2 query-string / URL parameter fragment (normalized empty when null).
/// </summary>
[JsonConverter(typeof(QueryStringJsonConverter))]
public readonly record struct QueryString
{
    private readonly PlainString _primitive;
    private QueryString(PlainString primitive) => _primitive = primitive;

    /// <summary>Empty query string.</summary>
    public static QueryString Empty { get; } = new(PlainString.Empty);

    /// <summary>Underlying Tier 1 <see cref="PlainString"/> primitive.</summary>
    public PlainString Primitive => _primitive;

    /// <summary>Indicates whether the query string contains no characters after trimming.</summary>
    public PlainBool IsEmpty => PlainBool.From(_primitive.IsNullOrWhiteSpace);

    /// <summary>Creates a <see cref="QueryString"/> from <paramref name="input"/>.</summary>
    public static QueryString From(PlainString input) => new(input.Trim());

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="QueryString"/> as a flat JSON string.</summary>
public sealed class QueryStringJsonConverter : CanonicalBrandJsonConverter<QueryString>
{
    /// <inheritdoc />
    protected override QueryString ParseFromJson(PlainString raw) => QueryString.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(QueryString value) => value.Primitive;
}

/// <summary>
/// Tier 2 non-blank source filter facet key (e.g. category or sort facet parameter name).
/// </summary>
[JsonConverter(typeof(FilterFacetKeyJsonConverter))]
public readonly record struct FilterFacetKey
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("filter facet key"));
    private readonly NonEmptyString _primitive;
    private FilterFacetKey(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="FilterFacetKey"/> from <paramref name="input"/>.</summary>
    public static FilterFacetKey From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="FilterFacetKey"/>.</summary>
    public static bool TryFrom(PlainString input, out FilterFacetKey key)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString parsed))
        {
            key = default;
            return false;
        }

        key = new FilterFacetKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FilterFacetKey"/> as a flat JSON string.</summary>
public sealed class FilterFacetKeyJsonConverter : CanonicalBrandJsonConverter<FilterFacetKey>
{
    /// <inheritdoc />
    protected override FilterFacetKey ParseFromJson(PlainString raw) => FilterFacetKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FilterFacetKey value) => value.AsPlain();
}

/// <summary>
/// Tier 2 non-blank source filter facet option value.
/// </summary>
[JsonConverter(typeof(FilterFacetValueJsonConverter))]
public readonly record struct FilterFacetValue
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("filter facet value"));
    private readonly NonEmptyString _primitive;
    private FilterFacetValue(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="FilterFacetValue"/> from <paramref name="input"/>.</summary>
    public static FilterFacetValue From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="FilterFacetValue"/>.</summary>
    public static bool TryFrom(PlainString input, out FilterFacetValue val)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString parsed))
        {
            val = default;
            return false;
        }

        val = new FilterFacetValue(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FilterFacetValue"/> as a flat JSON string.</summary>
public sealed class FilterFacetValueJsonConverter : CanonicalBrandJsonConverter<FilterFacetValue>
{
    /// <inheritdoc />
    protected override FilterFacetValue ParseFromJson(PlainString raw) => FilterFacetValue.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FilterFacetValue value) => value.AsPlain();
}

/// <summary>
/// Tier 2 closed allowlist of Admin analytics query filter keys (16 documented keys).
/// </summary>
[JsonConverter(typeof(FilterKeyJsonConverter))]
public readonly record struct FilterKey
{
    private readonly LowercaseString _primitive;
    private FilterKey(LowercaseString primitive) => _primitive = primitive;

    private static FilterKey Known(PlainString literal) =>
        new(LowercaseString.FromNormalized(literal));

    /// <summary>Project lifecycle status filter key (<c>status</c>).</summary>
    public static FilterKey Status { get; } = Known(PlainString.From("status"));

    /// <summary>Enrichment state filter key (<c>enrichment</c>).</summary>
    public static FilterKey Enrichment { get; } = Known(PlainString.From("enrichment"));

    /// <summary>Required skill filter key (<c>skill</c>).</summary>
    public static FilterKey Skill { get; } = Known(PlainString.From("skill"));

    /// <summary>Owner key filter key (<c>owner_key</c>).</summary>
    public static FilterKey OwnerKey { get; } = Known(PlainString.From("owner_key"));

    /// <summary>Budget band filter key (<c>budget_band</c>).</summary>
    public static FilterKey BudgetBand { get; } = Known(PlainString.From("budget_band"));

    /// <summary>Minimum proposal count filter key (<c>min_proposals</c>).</summary>
    public static FilterKey MinProposals { get; } = Known(PlainString.From("min_proposals"));

    /// <summary>Maximum proposal count filter key (<c>max_proposals</c>).</summary>
    public static FilterKey MaxProposals { get; } = Known(PlainString.From("max_proposals"));

    /// <summary>Minimum budget filter key (<c>min_budget</c>).</summary>
    public static FilterKey MinBudget { get; } = Known(PlainString.From("min_budget"));

    /// <summary>Maximum budget filter key (<c>max_budget</c>).</summary>
    public static FilterKey MaxBudget { get; } = Known(PlainString.From("max_budget"));

    /// <summary>Minimum delivery days filter key (<c>min_delivery_days</c>).</summary>
    public static FilterKey MinDeliveryDays { get; } = Known(PlainString.From("min_delivery_days"));

    /// <summary>Maximum delivery days filter key (<c>max_delivery_days</c>).</summary>
    public static FilterKey MaxDeliveryDays { get; } = Known(PlainString.From("max_delivery_days"));

    /// <summary>Minimum skill count filter key (<c>min_skills</c>).</summary>
    public static FilterKey MinSkills { get; } = Known(PlainString.From("min_skills"));

    /// <summary>Attachment presence filter key (<c>has_assets</c>).</summary>
    public static FilterKey HasAssets { get; } = Known(PlainString.From("has_assets"));

    /// <summary>Description presence filter key (<c>has_description</c>).</summary>
    public static FilterKey HasDescription { get; } = Known(PlainString.From("has_description"));

    /// <summary>UTC discovery hour filter key (<c>hour</c>).</summary>
    public static FilterKey Hour { get; } = Known(PlainString.From("hour"));

    /// <summary>UTC day-of-week filter key (<c>weekday</c>).</summary>
    public static FilterKey Weekday { get; } = Known(PlainString.From("weekday"));

    /// <summary>All 16 allowlisted Admin analytics filter keys.</summary>
    public static IReadOnlyList<FilterKey> All { get; } =
    [
        Status, Enrichment, Skill, OwnerKey, BudgetBand,
        MinProposals, MaxProposals, MinBudget, MaxBudget,
        MinDeliveryDays, MaxDeliveryDays, MinSkills,
        HasAssets, HasDescription, Hour, Weekday,
    ];

    private static readonly Dictionary<LowercaseString, FilterKey> Lookup =
        All.ToDictionary(static k => k._primitive, static k => k);

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Parses a validated allowlisted <see cref="FilterKey"/>.</summary>
    public static FilterKey From(PlainString input)
    {
        if (!TryFrom(input, out FilterKey key))
        {
            throw new ArgumentException($"Unsupported analytics filter key '{input}'.", nameof(input));
        }

        return key;
    }

    /// <summary>Attempts to resolve <paramref name="input"/> against the allowlisted Admin filter keys.</summary>
    public static bool TryFrom(PlainString input, out FilterKey key)
    {
        if (!LowercaseString.TryFromNormalized(input.Trim(), out LowercaseString lowered)
            || !Lookup.TryGetValue(lowered, out key))
        {
            key = default;
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FilterKey"/> as a flat JSON string.</summary>
public sealed class FilterKeyJsonConverter : CanonicalBrandJsonConverter<FilterKey>
{
    /// <inheritdoc />
    protected override FilterKey ParseFromJson(PlainString raw) => FilterKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FilterKey value) => value.AsPlain();
}

/// <summary>
/// Tier 2 non-blank Shell navigation route path with explicit wire extraction and zero implicit string conversion.
/// </summary>
[JsonConverter(typeof(AppRoutePathJsonConverter))]
public readonly record struct AppRoutePath
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("app route path"));
    private readonly NonEmptyString _primitive;
    private AppRoutePath(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Extracts the non-empty route wire text for <c>Shell.GoToAsync</c>.</summary>
    public NonEmptyString ToWire() => _primitive;

    /// <summary>Creates a validated <see cref="AppRoutePath"/> from <paramref name="input"/>.</summary>
    public static AppRoutePath From(PlainString input) =>
        new(BrandCreationHelper.ParseTrimmedNonEmpty(input, BrandLabel));

    /// <summary>Attempts to parse <paramref name="input"/> into an <see cref="AppRoutePath"/>.</summary>
    public static bool TryFrom(PlainString input, out AppRoutePath path)
    {
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString parsed))
        {
            path = default;
            return false;
        }

        path = new AppRoutePath(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="AppRoutePath"/> as a flat JSON string.</summary>
public sealed class AppRoutePathJsonConverter : CanonicalBrandJsonConverter<AppRoutePath>
{
    /// <inheritdoc />
    protected override AppRoutePath ParseFromJson(PlainString raw) => AppRoutePath.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(AppRoutePath value) => value.ToWire();
}

