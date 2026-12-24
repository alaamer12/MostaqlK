using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// A saved-search query after single-origin normalization: the owning source, the canonical
/// query text (what gets re-polled on the site and hashed for dedup), and its dedup hash.
/// </summary>
public sealed record SavedQueryInput(SourceId Source, string CanonicalQuery, string QueryHash);

/// <summary>Why canonicalization refused the input — the module maps this to an HTTP problem.</summary>
public enum SavedQueryRejectionKind
{
    /// <summary>Shape/grammar failure (API-004 "Invalid query").</summary>
    InvalidQuery,

    /// <summary>Host or sourceId is not a registered source (API-004 "Unknown source").</summary>
    UnknownSource,
}

/// <summary>
/// Pure-parser rejection: kind + consumer-safe detail. Kept free of HTTP problem types so the
/// canonicalizer stays a Ring-1-style pure function — <see cref="SavedQueriesApiModule"/> owns
/// the problem+json mapping.
/// </summary>
public sealed record SavedQueryRejection(SavedQueryRejectionKind Kind, string Detail)
{
    public static SavedQueryRejection Invalid(string detail) =>
        new(SavedQueryRejectionKind.InvalidQuery, detail);

    public static SavedQueryRejection UnknownSource(string detail) =>
        new(SavedQueryRejectionKind.UnknownSource, detail);
}

/// <summary>
/// Parses and canonicalizes consumer-supplied saved-search input — either a pasted projects
/// URL (<c>https://mostaql.com/projects?category=…</c>) or a bare query string
/// (<c>category=…&amp;sort=latest</c>). This is the ONLY place query grammar is understood:
/// consumers pass raw text verbatim and never parse it themselves.
/// <para>
/// Canonicalization makes dedup and re-polling immune to cosmetic drift: parameter order,
/// key case, percent-encoding case (<c>%d8</c> vs <c>%D8</c>), <c>+</c> vs <c>%20</c>, and
/// boolean literal case (<c>True</c>/<c>true</c>) all collapse to one form. Comma-separated
/// value lists keep their internal order — sorting inside a value could break
/// order-sensitive parameters the module does not know about.
/// </para>
/// <para>
/// SSRF guard: a pasted URL's host must equal a registered source's
/// <see cref="ISourceDescriptor.Domain"/> exactly — the validator only ever fetches through
/// the source's own discovery pipeline, never an arbitrary host.
/// </para>
/// </summary>
public static class SavedQueryCanonicalizer
{
    /// <summary>Hard cap on the raw pasted input before any parsing.</summary>
    public const int MaxInputLength = 4096;

    /// <summary>Hard cap on the canonical query persisted and re-polled.</summary>
    public const int MaxCanonicalLength = 2048;

    /// <summary>
    /// Attempts to canonicalize <paramref name="rawText"/>. <paramref name="sourceIdHint"/> is
    /// required for bare query strings and, when present alongside a URL, must agree with the
    /// URL's host-derived source.
    /// </summary>
    public static bool TryCanonicalize(
        string? rawText,
        string? sourceIdHint,
        SourceRegistry registry,
        out SavedQueryInput input,
        out SavedQueryRejection? rejection)
    {
        input = null!;
        rejection = null;

        var text = rawText?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > MaxInputLength)
        {
            rejection = SavedQueryRejection.Invalid(
                $"The query text is required and may not exceed {MaxInputLength} characters.");
            return false;
        }

        SourceId? source = null;
        string queryText;

        if (Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            var host = uri.Host;
            var hostIsDomain = DomainName.TryFrom(PlainString.From(host), out var hostDomain);
            var match = hostIsDomain
                ? registry.All.FirstOrDefault(d => d.Domain == hostDomain)
                : null;
            if (match is null)
            {
                rejection = SavedQueryRejection.UnknownSource(
                    $"'{host}' is not a monitored source. Paste a projects URL from a supported site or a bare query with sourceId.");
                return false;
            }

            source = match.Id;
            queryText = uri.Query.TrimStart('?');
            if (queryText.Length == 0)
            {
                rejection = SavedQueryRejection.Invalid(
                    "The URL carries no query string — paste a filtered projects URL.");
                return false;
            }
        }
        else
        {
            // Bare query string: the caller must name the source explicitly.
            if (string.IsNullOrWhiteSpace(sourceIdHint)
                || !SourceId.TryFrom(PlainString.From(sourceIdHint.Trim()), out var hinted))
            {
                rejection = SavedQueryRejection.Invalid(
                    "A bare query string requires a valid sourceId, or paste the full projects URL.");
                return false;
            }

            if (!registry.TryGet(hinted, out _).Value)
            {
                rejection = SavedQueryRejection.UnknownSource(
                    $"Source '{hinted}' is not registered.");
                return false;
            }

            source = hinted;
            queryText = text;
            if (queryText.StartsWith('?'))
            {
                queryText = queryText[1..];
            }
        }

        if (!string.IsNullOrWhiteSpace(sourceIdHint)
            && SourceId.TryFrom(PlainString.From(sourceIdHint.Trim()), out var explicitSource)
            && explicitSource != source.Value)
        {
            rejection = SavedQueryRejection.Invalid(
                $"sourceId '{explicitSource}' does not match the URL's source '{source.Value}'.");
            return false;
        }

        if (!TryBuildCanonical(queryText, out var canonical))
        {
            rejection = SavedQueryRejection.Invalid(
                "The query string could not be parsed into name/value parameters.");
            return false;
        }

        if (canonical.Length > MaxCanonicalLength)
        {
            rejection = SavedQueryRejection.Invalid(
                $"The canonical query exceeds {MaxCanonicalLength} characters.");
            return false;
        }

        var hash = ComputeHash(source.Value, canonical);
        input = new SavedQueryInput(source.Value, canonical, hash);
        return true;
    }

    /// <summary>
    /// Rebuilds <paramref name="queryText"/> into its canonical wire form: decoded once by
    /// <see cref="QueryHelpers.ParseQuery"/>, keys lowercased and sorted, per-key values
    /// sorted with boolean literals folded, then deterministically percent-encoded.
    /// </summary>
    private static bool TryBuildCanonical(string queryText, out string canonical)
    {
        canonical = string.Empty;
        var parsed = QueryHelpers.ParseQuery(queryText);
        if (parsed.Count == 0 || parsed.Keys.Any(k => !IsValidKey(k)))
        {
            return false;
        }

        var builder = new StringBuilder();
        foreach (var pair in parsed
                     .OrderBy(kv => kv.Key.ToLowerInvariant(), StringComparer.Ordinal)
                     .ThenBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var key = pair.Key.ToLowerInvariant();
            var values = pair.Value
                .Select(NormalizeValue)
                .OrderBy(v => v, StringComparer.Ordinal)
                .ToArray();
            foreach (var value in values)
            {
                if (builder.Length > 0)
                {
                    builder.Append('&');
                }

                builder.Append(Uri.EscapeDataString(key))
                    .Append('=')
                    .Append(Uri.EscapeDataString(value));
            }
        }

        canonical = builder.ToString();
        return canonical.Length > 0;
    }

    /// <summary>
    /// Param names are slug-like tokens — letters/digits plus <c>- _ . [ ]</c>. Anything else
    /// (<c>/ ? : # &amp; =</c>, whitespace, control chars) means the "query" was really a
    /// malformed URL or prose, not a parameter list (e.g. <c>ftp://host/x?a=b</c> parses as a
    /// bogus key). Values stay unrestricted — sites own their value grammar.
    /// </summary>
    private static bool IsValidKey(string key)
    {
        if (key.Length == 0 || key.Length > 128)
        {
            return false;
        }

        foreach (var c in key)
        {
            if (!(char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or '[' or ']'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Folds the cosmetic variants a site treats identically — boolean literals in any case —
    /// while leaving every other value byte-verbatim (already URL-decoded by ParseQuery).
    /// </summary>
    private static string NormalizeValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Equals("true", StringComparison.OrdinalIgnoreCase) ? "true"
            : value.Equals("false", StringComparison.OrdinalIgnoreCase) ? "false"
            : value;
    }

    /// <summary>Dedup key: SHA-256 over <c>sourceId + '\n' + canonical</c>, lowercase hex.</summary>
    public static string ComputeHash(SourceId source, string canonicalQuery) =>
        Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{source.AsPlain()}\n{canonicalQuery}")));
}
