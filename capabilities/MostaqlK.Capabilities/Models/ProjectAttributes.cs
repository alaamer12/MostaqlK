using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Models;

/// <summary>
/// One scraped source-declared attribute fact (ADR-0022). Carries both the
/// verbatim <see cref="RawValue"/> exactly as displayed and a
/// <see cref="NormalizedValue"/> suitable for comparison/filtering; either may
/// be null when the source exposes only one form. <see cref="Ordinal"/>
/// preserves display order for repeated keys (e.g. skill rows).
/// </summary>
public sealed record ScrapedAttributeValue(
    AttributeKey Key,
    AttributeSectionKind Section,
    AttributeValueKind ValueKind,
    NonNegativeInt Ordinal,
    PlainString? RawValue,
    PlainString? NormalizedValue,
    PlainString? Unit);

/// <summary>
/// Catalog row describing one attribute key a source can emit
/// (<c>source_attribute_definitions</c>, ADR-0022). Definitions are upserted
/// (<c>INSERT OR IGNORE</c>) alongside value rows so the catalog self-heals
/// from parser output; <see cref="Label"/> is the source-native display label.
/// </summary>
public sealed record SourceAttributeDefinition(
    SourceId Source,
    AttributeKey Key,
    AttributeSectionKind Section,
    AttributeValueKind ValueKind,
    PlainString? Label,
    PlainString? Unit);

/// <summary>
/// Shared helpers for building <see cref="ScrapedAttributeValue"/> rows from
/// parser output — single construction point keeps ordinal assignment and
/// null-value policy consistent across sources.
/// </summary>
public static class ScrapedAttributeValueFactory
{
    /// <summary>
    /// Creates a text-kind attribute; returns null when both values are empty so
    /// callers can use <c>?? []</c>-style collection building without storing
    /// noise rows.
    /// </summary>
    public static ScrapedAttributeValue? Text(
        string key,
        AttributeSectionKind section,
        string? rawValue,
        string? normalizedValue = null,
        string? unit = null,
        int ordinal = 0)
    {
        if (string.IsNullOrWhiteSpace(rawValue) && string.IsNullOrWhiteSpace(normalizedValue))
        {
            return null;
        }

        return new ScrapedAttributeValue(
            AttributeKey.From(PlainString.From(SanitizeKey(key))),
            section,
            AttributeValueKind.Text,
            NonNegativeInt.From(PlainInt.From(ordinal)),
            string.IsNullOrEmpty(rawValue) ? null : PlainString.From(rawValue),
            string.IsNullOrEmpty(normalizedValue) ? null : PlainString.From(normalizedValue),
            string.IsNullOrEmpty(unit) ? null : PlainString.From(unit));
    }

    /// <summary>
    /// Creates a count/decimal/money-kind attribute from a numeric display
    /// string; the raw scraped form is preserved and the normalized form is the
    /// invariant-culture numeric text.
    /// </summary>
    public static ScrapedAttributeValue? Numeric(
        string key,
        AttributeSectionKind section,
        AttributeValueKind valueKind,
        string? rawValue,
        string? normalizedValue,
        string? unit = null,
        int ordinal = 0)
    {
        if (string.IsNullOrWhiteSpace(rawValue) && string.IsNullOrWhiteSpace(normalizedValue))
        {
            return null;
        }

        return new ScrapedAttributeValue(
            AttributeKey.From(PlainString.From(SanitizeKey(key))),
            section,
            valueKind,
            NonNegativeInt.From(PlainInt.From(ordinal)),
            string.IsNullOrEmpty(rawValue) ? null : PlainString.From(rawValue),
            string.IsNullOrEmpty(normalizedValue) ? null : PlainString.From(normalizedValue),
            string.IsNullOrEmpty(unit) ? null : PlainString.From(unit));
    }

    /// <summary>
    /// Creates a boolean-kind attribute from a scraped flag; the raw form is the
    /// source's own token when supplied, otherwise <c>"true"</c>/<c>"false"</c>.
    /// </summary>
    public static ScrapedAttributeValue? Boolean(
        string key,
        AttributeSectionKind section,
        bool? value,
        string? rawValue = null,
        int ordinal = 0)
    {
        if (value is null && string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        var raw = !string.IsNullOrWhiteSpace(rawValue)
            ? rawValue
            : value is true ? "true" : "false";
        var normalized = value is true ? "true" : value is false ? "false" : rawValue;
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        return new ScrapedAttributeValue(
            AttributeKey.From(PlainString.From(SanitizeKey(key))),
            section,
            AttributeValueKind.Boolean,
            NonNegativeInt.From(PlainInt.From(ordinal)),
            PlainString.From(raw),
            PlainString.From(normalized),
            null);
    }

    /// <summary>
    /// Canonical <see cref="FieldKey"/> members that already have dedicated
    /// <c>projects</c>/<c>owners</c> columns — excluded from attribute emission so
    /// the attribute layer only carries facts without a canonical home (ADR-0022).
    /// </summary>
    private static readonly HashSet<string> CanonicalFieldKeys = new(StringComparer.Ordinal)
    {
        "title", "description", "budget", "project_type", "renewal_period",
        "duration", "project_status", "published_date", "proposal_count", "skills",
        // Owner-card and executor facts have dedicated owners./projects. columns —
        // emitting them as project attributes would double-render the same fact.
        "owner_name", "registration_date", "hire_rate", "open_projects_count",
        "in_progress_count", "ongoing_conversations", "executor_name",
        "completed_projects_count",
    };

    /// <summary>
    /// Converts a parser's <c>FieldProvenance</c> map into attribute rows: every
    /// resolved meta-row field that has no canonical column becomes a
    /// <see cref="AttributeSectionKind.Detail"/> attribute with the resolved value
    /// as both raw and normalized form. Fields whose resolution is null are
    /// skipped — absence is not a fact.
    /// </summary>
    public static List<ScrapedAttributeValue> FromFieldProvenance(
        IReadOnlyDictionary<FieldKey, FieldResolution> fields)
    {
        var attributes = new List<ScrapedAttributeValue>(fields.Count);
        var ordinal = 0;
        foreach (var (field, resolution) in fields)
        {
            var key = field.ToString();
            if (CanonicalFieldKeys.Contains(key) || resolution.Value is not { } value || value.IsNullOrWhiteSpace)
            {
                continue;
            }

            var attribute = Numeric(
                key,
                AttributeSectionKind.Detail,
                key.EndsWith("_count", StringComparison.Ordinal) ? AttributeValueKind.Count : AttributeValueKind.Text,
                value.Value,
                value.Value,
                ordinal: ordinal++);
            if (attribute is not null)
            {
                attributes.Add(attribute);
            }
        }

        return attributes;
    }

    /// <summary>
    /// Converts a detail page's metadata tags into <see cref="AttributeSectionKind.Meta"/>
    /// attributes — the lossless capture for facts with no canonical column (ADR-0022).
    /// Only content-bearing social/descriptive tags are kept (<c>og:*</c>,
    /// <c>twitter:*</c>, <c>description</c>, <c>author</c>); chrome tags like
    /// <c>viewport</c>/<c>X-UA-Compatible</c> are page plumbing, not project data.
    /// Keys are namespaced <c>meta_</c> + sanitized tag name so they can never
    /// collide with canonical field keys.
    /// </summary>
    public static List<ScrapedAttributeValue> FromMetaTags(IEnumerable<(string Key, string? Content)> tags)
    {
        var attributes = new List<ScrapedAttributeValue>();
        var ordinal = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, content) in tags)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }

            var normalizedKey = LowercaseString.FromNormalized(PlainString.From(key.Trim())).Value;
            if (!normalizedKey.StartsWith("og:", StringComparison.Ordinal)
                && !normalizedKey.StartsWith("twitter:", StringComparison.Ordinal)
                && normalizedKey is not ("description" or "author"))
            {
                continue;
            }

            var attribute = Text(
                $"meta_{normalizedKey}",
                AttributeSectionKind.Meta,
                content.Trim(),
                content.Trim(),
                ordinal: ordinal++);
            if (attribute is not null && seen.Add(attribute.Key.ToString()))
            {
                attributes.Add(attribute);
            }
        }

        return attributes;
    }

    /// <summary>Reduces arbitrary scraped labels to the <c>snake_case</c> attribute-key alphabet.</summary>
    private static string SanitizeKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return "attribute";
        }

        var lowered = LowercaseString.FromNormalized(PlainString.From(key.Trim())).Value;
        var builder = new System.Text.StringBuilder(lowered.Length);
        var pendingSeparator = false;
        foreach (var ch in lowered)
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                if (pendingSeparator && builder.Length > 0)
                {
                    builder.Append('_');
                }

                pendingSeparator = false;
                builder.Append(ch);
            }
            else
            {
                pendingSeparator = builder.Length > 0;
            }
        }

        return builder.Length == 0 ? "attribute" : builder.ToString();
    }
}
