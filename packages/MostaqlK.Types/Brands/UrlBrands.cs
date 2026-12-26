using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Shared shape rules for URL-path slug segments scraped from or generated for a source
/// site. Both monitored sites address projects as <c>/project/{numeric-id}-{slug}</c>
/// where the slug is a single path segment: percent-encoded UTF-8 (<c>%D8%AA</c>) or raw
/// Unicode letters, ASCII letters/digits, and the unreserved marks <c>-_.~</c>. Anything
/// else — a second slash, a query mark, whitespace, punctuation — means the capture is
/// not a slug and creation refuses it.
/// </summary>
internal static class UrlSlugRules
{
    /// <summary>
    /// Maximum slug length. Percent-encoding expands one non-ASCII letter to nine
    /// characters, and observed site slugs reach ~640 chars — 1024 leaves headroom
    /// while still bounding untrusted input.
    /// </summary>
    internal static readonly PositiveInt MaxLength = PositiveInt.From(PlainInt.From(1024));

    /// <summary>
    /// One slug character: a Unicode letter or number (raw-script slugs), an ASCII
    /// unreserved mark, or the start of a <c>%XX</c> percent triplet (validated by the
    /// caller's scan, which consumes all three characters at once).
    /// </summary>
    private static bool IsSlugChar(char c) =>
        char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or '~';

    /// <summary>
    /// Trimmed, length-capped, charset-checked slug creation. Requires at least one
    /// letter or digit so a run of separators («---») cannot pass as a slug.
    /// </summary>
    internal static bool TryParse(PlainString input, out NonEmptyString result)
    {
        result = default;
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString nonEmpty)
            || nonEmpty.Value.Length > MaxLength.Value
            || !HasSlugContent(nonEmpty.Value))
        {
            return false;
        }

        result = nonEmpty;
        return true;
    }

    /// <summary>
    /// Scans the candidate once: every character must be a slug character, and every
    /// <c>%</c> must head a well-formed <c>%XX</c> hex triplet. Returns false on the
    /// first violation — total over the input, never throws.
    /// </summary>
    private static bool HasSlugContent(string value)
    {
        var hasLetterOrDigit = false;
        var i = 0;
        while (i < value.Length)
        {
            var c = value[i];
            if (c == '%')
            {
                if (i + 2 >= value.Length
                    || !Uri.IsHexDigit(value[i + 1])
                    || !Uri.IsHexDigit(value[i + 2]))
                {
                    return false;
                }

                i += 3;
                hasLetterOrDigit = true;
                continue;
            }

            if (!IsSlugChar(c))
            {
                return false;
            }

            hasLetterOrDigit |= char.IsLetterOrDigit(c);
            i++;
        }

        return hasLetterOrDigit;
    }

    internal static NonEmptyString Parse(PlainString input, NonEmptyString label)
    {
        if (!TryParse(input, out NonEmptyString result))
        {
            throw new ArgumentException($"Invalid {label} '{input}'.", nameof(input));
        }

        return result;
    }
}

/// <summary>
/// Tier 2 URL-path slug segment (<c>project/1298644-توزيع-انارة-مكتبي</c> →
/// <c>%D8%AA%D9%88%D8%B2%D9%8A%D8%B9-...</c>), built on <see cref="NonEmptyString"/>.
/// Language-agnostic by design: percent-encoded UTF-8 and raw Unicode letters are both
/// accepted because the two monitored sites emit either form depending on the capture.
/// </summary>
[JsonConverter(typeof(UrlSlugJsonConverter))]
public readonly record struct UrlSlug
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("URL slug"));
    private readonly NonEmptyString _primitive;
    private UrlSlug(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Plain-string view for formatting/persistence boundaries.</summary>
    public PlainString AsPlain() => _primitive.AsPlain();

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static UrlSlug From(PlainString input) =>
        new(UrlSlugRules.Parse(input, BrandLabel));

    /// <summary>Try creation point from <see cref="PlainString"/>.</summary>
    public static bool TryFrom(PlainString input, out UrlSlug slug)
    {
        if (!UrlSlugRules.TryParse(input, out NonEmptyString nonEmpty))
        {
            slug = default;
            return false;
        }

        slug = new UrlSlug(nonEmpty);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 canonical project-path pattern: the regular-expression source a source module
/// declares for the ONE URL shape its site serves as a project detail page, with a named
/// <c>slug</c> group isolating the slug segment (e.g. Mostaql/Nafezly
/// <c>^/project/(?:\d+)-(?<slug>[^/?#]+)/?$</c>, Upwork
/// <c>^/jobs/(?&lt;slug&gt;[^/?#]+?)_~\d+/?$</c>). The pattern is module data carried on
/// <c>ISourceDescriptor</c> and projected through the Platform API, so consumers that hold
/// no source assemblies (Telegram) can still verify a stored URL is the site's canonical
/// address rather than a slugless fetch shortcut. The default is the
/// <c>/project/{id}-{slug}</c> grammar both original sources share.
/// </summary>
[JsonConverter(typeof(CanonicalProjectUrlPatternJsonConverter))]
public readonly record struct CanonicalProjectUrlPattern
{
    private const string DefaultPatternSource = @"^/project/(?:\d+)-(?<slug>[^/?#]+)/?$";

    private static readonly NonEmptyString BrandLabel =
        NonEmptyString.From(PlainString.From("canonical project URL pattern"));

    private readonly NonEmptyString _primitive;
    private CanonicalProjectUrlPattern(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive (the regex source).</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Plain-string view for boundary output (the regex source itself).</summary>
    public PlainString AsPlain() => _primitive.AsPlain();

    /// <summary>The <c>/project/{id}-{slug}</c> grammar shared by the original sources.</summary>
    public static CanonicalProjectUrlPattern Default { get; } =
        new(NonEmptyString.From(PlainString.From(DefaultPatternSource)));

    /// <summary>Regex source of <see cref="Default"/>, for wire projection.</summary>
    public static PlainString DefaultSource => PlainString.From(DefaultPatternSource);

    /// <summary>Creation point from <see cref="PlainString"/>; refuses empty or non-compiling patterns.</summary>
    public static CanonicalProjectUrlPattern From(PlainString input)
    {
        if (!TryFrom(input, out var pattern))
        {
            throw new ArgumentException($"Invalid {BrandLabel} '{input}'.", nameof(input));
        }

        return pattern;
    }

    /// <summary>
    /// Attempts to parse <paramref name="input"/> into a usable path pattern: non-blank,
    /// compilable as a regular expression, and carrying a named <c>slug</c> capture group.
    /// </summary>
    public static bool TryFrom(PlainString input, out CanonicalProjectUrlPattern pattern)
    {
        pattern = default;
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString nonEmpty)
            || !nonEmpty.Value.Contains("(?<slug", StringComparison.Ordinal)
            || !TryCompile(nonEmpty.Value, out _))
        {
            return false;
        }

        pattern = new CanonicalProjectUrlPattern(nonEmpty);
        return true;
    }

    /// <summary>
    /// Matches <paramref name="absolutePath"/> against this pattern and returns the captured
    /// <c>slug</c> segment, or <see langword="false"/> when the path is not canonical for
    /// the declaring source. Total over the input.
    /// </summary>
    internal bool TryExtractSlug(PlainString absolutePath, out PlainString slug)
    {
        slug = PlainString.From(string.Empty);
        if (!TryCompile(_primitive.Value, out var regex))
        {
            return false;
        }

        var match = regex.Match(absolutePath.Value);
        if (!match.Success)
        {
            return false;
        }

        slug = PlainString.From(match.Groups["slug"].Value);
        return slug.Value.Length > 0;
    }

    private static bool TryCompile(string source, out Regex regex)
    {
        try
        {
            regex = new Regex(source, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            return true;
        }
        catch (ArgumentException) // RegexParseException derives from ArgumentException
        {
            regex = null!;
            return false;
        }
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 canonical project-page URL: an absolute HTTP/HTTPS URI whose path matches the
/// canonical-path pattern of the source it belongs to — <c>/project/{numeric-id}-{slug}</c>
/// for the original sources, a per-source grammar (e.g. Upwork <c>/jobs/{slug}_~{id}</c>)
/// carried on <c>ISourceDescriptor.CanonicalProjectUrlPattern</c>. A slugless fetch shortcut
/// is never the canonical address, so creation refuses it. Host-agnostic: which site a URL
/// belongs to is the source descriptor's business, not this brand's.
/// </summary>
[JsonConverter(typeof(CanonicalProjectUrlJsonConverter))]
public readonly record struct CanonicalProjectUrl
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("canonical project URL"));

    private readonly NonEmptyString _primitive;
    private CanonicalProjectUrl(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Plain-string view for formatting/persistence boundaries.</summary>
    public PlainString AsPlain() => _primitive.AsPlain();

    /// <summary>Creation point from <see cref="PlainString"/> under the default path pattern.</summary>
    public static CanonicalProjectUrl From(PlainString input) =>
        From(input, CanonicalProjectUrlPattern.Default);

    /// <summary>
    /// Creation point from <see cref="PlainString"/> validated against
    /// <paramref name="pattern"/> — the declaring source's canonical path grammar.
    /// </summary>
    public static CanonicalProjectUrl From(PlainString input, CanonicalProjectUrlPattern pattern)
    {
        if (!TryFrom(input, pattern, out CanonicalProjectUrl url))
        {
            throw new ArgumentException($"Invalid {BrandLabel} '{input}'.", nameof(input));
        }

        return url;
    }

    /// <summary>
    /// Attempts to parse an absolute HTTP/HTTPS URL in canonical project shape under the
    /// default <c>/project/{id}-{slug}</c> pattern. Total over the input: malformed URIs,
    /// non-http schemes, unpaired surrogates, and slugless or mistyped paths all return
    /// false.
    /// </summary>
    public static bool TryFrom(PlainString input, out CanonicalProjectUrl url) =>
        TryFrom(input, CanonicalProjectUrlPattern.Default, out url);

    /// <summary>
    /// Attempts to parse an absolute HTTP/HTTPS URL whose path matches
    /// <paramref name="pattern"/> and whose captured <c>slug</c> segment satisfies the
    /// shared slug charset rules. Total over the input.
    /// </summary>
    public static bool TryFrom(PlainString input, CanonicalProjectUrlPattern pattern, out CanonicalProjectUrl url)
    {
        url = default;
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString nonEmpty)
            || !BrandCreationHelper.IsWellFormedUtf16(nonEmpty.AsPlain()).Value
            || !Uri.TryCreate(nonEmpty.Value, UriKind.Absolute, out Uri? uri)
            || (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)
                && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
            || !pattern.TryExtractSlug(PlainString.From(uri.AbsolutePath), out var slug)
            || !UrlSlugRules.TryParse(slug, out _))
        {
            return false;
        }

        url = new CanonicalProjectUrl(nonEmpty);
        return true;
    }

    /// <summary>
    /// Builds the canonical URL for a project from its parts under the default
    /// <c>/project/{id}-{slug}</c> grammar: <c>{siteRoot}/project/{id}-{slug}</c>.
    /// Sources with a different canonical shape build theirs inside their own module.
    /// </summary>
    public static CanonicalProjectUrl FromParts(PlainString siteRoot, SiteProjectId siteProjectId, UrlSlug slug)
    {
        var root = siteRoot.Value.TrimEnd('/');
        return From(PlainString.From($"{root}/project/{siteProjectId.Primitive.Value}-{slug.Primitive.Value}"));
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="UrlSlug"/> as a JSON string.</summary>
public sealed class UrlSlugJsonConverter : CanonicalBrandJsonConverter<UrlSlug>
{
    protected override UrlSlug ParseFromJson(PlainString raw) => UrlSlug.From(raw);
    protected override PlainString ToWire(UrlSlug value) => value.Primitive.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="CanonicalProjectUrlPattern"/> as a JSON string.</summary>
public sealed class CanonicalProjectUrlPatternJsonConverter : CanonicalBrandJsonConverter<CanonicalProjectUrlPattern>
{
    protected override CanonicalProjectUrlPattern ParseFromJson(PlainString raw) => CanonicalProjectUrlPattern.From(raw);
    protected override PlainString ToWire(CanonicalProjectUrlPattern value) => value.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="CanonicalProjectUrl"/> as a JSON string.</summary>
public sealed class CanonicalProjectUrlJsonConverter : CanonicalBrandJsonConverter<CanonicalProjectUrl>
{
    protected override CanonicalProjectUrl ParseFromJson(PlainString raw) => CanonicalProjectUrl.From(raw);
    protected override PlainString ToWire(CanonicalProjectUrl value) => value.Primitive.AsPlain();
}
