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
/// Tier 2 canonical project-page URL: an absolute HTTP/HTTPS URI whose path is
/// <c>/project/{numeric-id}-{slug}</c> — the only shape both monitored sites serve for a
/// project detail page. A slugless <c>/project/{id}</c> is a fetch shortcut the sites
/// redirect, never the canonical address, so creation refuses it. Host-agnostic: which
/// site a URL belongs to is the source descriptor's business, not this brand's.
/// </summary>
[JsonConverter(typeof(CanonicalProjectUrlJsonConverter))]
public readonly record struct CanonicalProjectUrl
{
    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("canonical project URL"));

    // /project/{digits}-{slug}[/][?query][#fragment] — the slug group is validated by
    // UrlSlugRules after the regex isolates the segment, so charset rules live once.
    private static readonly Regex CanonicalPath = new(
        @"^/project/(?:\d+)-(?<slug>[^/?#]+)/?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private readonly NonEmptyString _primitive;
    private CanonicalProjectUrl(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Plain-string view for formatting/persistence boundaries.</summary>
    public PlainString AsPlain() => _primitive.AsPlain();

    /// <summary>Creation point from <see cref="PlainString"/>.</summary>
    public static CanonicalProjectUrl From(PlainString input)
    {
        if (!TryFrom(input, out CanonicalProjectUrl url))
        {
            throw new ArgumentException($"Invalid {BrandLabel} '{input}'.", nameof(input));
        }

        return url;
    }

    /// <summary>
    /// Attempts to parse an absolute HTTP/HTTPS URL in canonical project shape.
    /// Total over the input: malformed URIs, non-http schemes, unpaired surrogates,
    /// and slugless or mistyped paths all return false.
    /// </summary>
    public static bool TryFrom(PlainString input, out CanonicalProjectUrl url)
    {
        url = default;
        if (!BrandCreationHelper.TryParseTrimmedNonEmpty(input, out NonEmptyString nonEmpty)
            || !BrandCreationHelper.IsWellFormedUtf16(nonEmpty.AsPlain()).Value
            || !Uri.TryCreate(nonEmpty.Value, UriKind.Absolute, out Uri? uri)
            || (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)
                && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)))
        {
            return false;
        }

        var match = CanonicalPath.Match(uri.AbsolutePath);
        if (!match.Success
            || !UrlSlugRules.TryParse(PlainString.From(match.Groups["slug"].Value), out _))
        {
            return false;
        }

        url = new CanonicalProjectUrl(nonEmpty);
        return true;
    }

    /// <summary>
    /// Builds the canonical URL for a project from its parts: <c>{siteRoot}/project/{id}-{slug}</c>.
    /// The single construction point for canonical addresses — callers never concatenate
    /// the path themselves.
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

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="CanonicalProjectUrl"/> as a JSON string.</summary>
public sealed class CanonicalProjectUrlJsonConverter : CanonicalBrandJsonConverter<CanonicalProjectUrl>
{
    protected override CanonicalProjectUrl ParseFromJson(PlainString raw) => CanonicalProjectUrl.From(raw);
    protected override PlainString ToWire(CanonicalProjectUrl value) => value.Primitive.AsPlain();
}
