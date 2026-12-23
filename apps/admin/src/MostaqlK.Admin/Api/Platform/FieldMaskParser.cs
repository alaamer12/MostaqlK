using System.Text;
using Microsoft.AspNetCore.Http;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Parses AIP-160 field-mask expressions (contract §8): repeated <c>?fieldMask=</c> query params,
/// comma-separated paths with <c>.</c> nesting, <c>*</c> wildcard, <c>+</c>/<c>-</c> add/remove
/// modifiers, and backtick quoting (doubled backticks escape a literal backtick). Unknown fields
/// resolve silently — forward compatibility means a newer field never breaks an older consumer.
/// Bracket indexing (<c>items[0]</c>) and member wildcards (<c>items.*.field</c>) are rejected:
/// Platform API v1 is read-only and has no repeated-member resources.
/// </summary>
public static class FieldMaskParser
{
    /// <summary>Default masks per collection (contract §8.2).</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Defaults =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["projects"] = ["projectId", "sourceId", "siteProjectId", "title", "url", "publishedAtUtc"],
            ["sources"] = ["sourceId", "displayName", "currencyIso", "currencyPlacement", "capabilities", "lexicon"],
            ["categories"] = ["slug", "labels"],
            ["skills"] = ["slug", "labels"],
        };

    /// <summary>Collects every <c>fieldMask</c> value from the query (repeatable parameter).</summary>
    public static IReadOnlyList<string> ReadMasks(HttpRequest request) =>
        request.Query.TryGetValue("fieldMask", out var values)
            ? values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).ToArray()
            : [];

    /// <summary>
    /// Parses <paramref name="rawMasks"/> against <paramref name="collection"/>. Returns
    /// <see langword="false"/> with structured errors on malformed syntax or banned member
    /// selectors; unknown fields are dropped silently (forward compatibility).
    /// </summary>
    public static bool TryParse(
        IReadOnlyList<string> rawMasks,
        string collection,
        IReadOnlySet<string> allowlistedFields,
        out FieldMask? mask,
        out List<PlatformApiErrorInfo> errors)
    {
        mask = null;
        errors = [];
        if (rawMasks.Count == 0)
        {
            mask = FieldMask.FromPaths(Defaults.GetValueOrDefault(collection, []));
            return true;
        }

        var paths = new List<string>();
        var removals = new List<string>();
        var additions = new List<string>();
        var sawWildcard = false;

        foreach (var rawMask in rawMasks)
        {
            foreach (var rawPart in SplitTopLevel(rawMask))
            {
                var part = rawPart;
                var isRemoval = part.StartsWith('-');
                var isAddition = part.StartsWith('+');
                if (isRemoval || isAddition)
                {
                    part = part[1..];
                }

                if (part.Length == 0)
                {
                    continue;
                }

                if (string.Equals(part, "*", StringComparison.Ordinal))
                {
                    sawWildcard = true;
                    continue;
                }

                if (part.Contains('[') || part.Contains(']') || part.Contains(".*", StringComparison.Ordinal))
                {
                    errors.Add(new PlatformApiErrorInfo(
                        "fieldMask", null, part, "member_selector_forbidden",
                        null, $"Field mask '{part}' uses indexing or member wildcards, which are not supported."));
                    continue;
                }

                var segments = part.Split('.');
                if (segments.Any(s => s.Length == 0))
                {
                    errors.Add(new PlatformApiErrorInfo(
                        "fieldMask", null, part, "syntax_error",
                        null, $"Field mask '{part}' contains an empty path segment."));
                    continue;
                }

                var canonical = string.Join('.', segments.Select(Unquote));
                var topLevel = canonical.Split('.')[0];

                // Unknown fields drop silently — forward compatibility (contract §8.3).
                if (!allowlistedFields.Contains(topLevel))
                {
                    continue;
                }

                if (isRemoval) removals.Add(canonical);
                else if (isAddition) additions.Add(canonical);
                else paths.Add(canonical);
            }
        }

        if (errors.Count > 0 || paths.Count + additions.Count + removals.Count > MaxFields)
        {
            if (errors.Count == 0)
            {
                errors.Add(new PlatformApiErrorInfo(
                    "fieldMask", null, null, "mask_too_large",
                    null, $"Field mask may select at most {MaxFields} fields."));
            }

            return false;
        }

        if (sawWildcard)
        {
            mask = FieldMask.All(allowlistedFields);
            return true;
        }

        var effective = paths.Count > 0
            ? new List<string>(paths)
            : new List<string>(Defaults.GetValueOrDefault(collection, []));
        effective.AddRange(additions);
        foreach (var removal in removals)
        {
            effective.RemoveAll(p => string.Equals(p, removal, StringComparison.Ordinal)
                || p.StartsWith(removal + ".", StringComparison.Ordinal));
        }

        mask = FieldMask.FromPaths(effective.Distinct(StringComparer.Ordinal));
        return true;
    }

    public const int MaxFields = 50;

    /// <summary>
    /// Splits a mask expression on commas that are not inside backtick-quoted segments,
    /// preserving the quotes for <see cref="Unquote"/> to resolve.
    /// </summary>
    private static IEnumerable<string> SplitTopLevel(string mask)
    {
        var current = new StringBuilder();
        var inQuotes = false;
        foreach (var c in mask)
        {
            if (c == '`')
            {
                inQuotes = !inQuotes;
                current.Append(c);
                continue;
            }

            if (c == ',' && !inQuotes)
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }

                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    /// <summary>Removes backtick quoting; a doubled backtick inside quotes is a literal backtick.</summary>
    private static string Unquote(string segment)
    {
        if (!segment.StartsWith('`') || !segment.EndsWith('`') || segment.Length < 2)
        {
            return segment;
        }

        var inner = segment[1..^1];
        return inner.Replace("``", "`", StringComparison.Ordinal);
    }
}

/// <summary>An immutable parsed field mask: the selected dotted paths plus their top-level fields.</summary>
public sealed class FieldMask
{
    private readonly HashSet<string> _paths;
    private readonly HashSet<string> _topLevel;

    private FieldMask(IEnumerable<string> paths)
    {
        _paths = new HashSet<string>(paths, StringComparer.Ordinal);
        _topLevel = new HashSet<string>(
            _paths.Select(p => p.Split('.')[0]),
            StringComparer.Ordinal);
    }

    public static FieldMask All(IEnumerable<string> fields) => new(fields);

    public static FieldMask FromPaths(IEnumerable<string> paths) => new(paths);

    public static FieldMask Empty { get; } = new([]);

    /// <summary>Whether the mask selects the given top-level field (or a subpath beneath it).</summary>
    public bool Includes(string field) => _topLevel.Contains(field);

    /// <summary>Whether the mask selects a specific dotted path (e.g. <c>budget.min</c>).</summary>
    public bool IncludesPath(string path) => _paths.Contains(path);

    /// <summary>All selected dotted paths — the projection engine walks these.</summary>
    public IReadOnlyCollection<string> Paths => _paths;

    /// <summary>Serializes the mask back to canonical comma-separated form.</summary>
    public override string ToString() => string.Join(',', _paths.OrderBy(p => p, StringComparer.Ordinal));
}
