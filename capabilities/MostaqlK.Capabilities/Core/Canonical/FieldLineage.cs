using System.Text;
using System.Text.Json.Serialization;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Canonical;

/// <summary>
/// Provenance, quality status, and schema-drift lineage for a single normalized field.
/// </summary>
/// <param name="Source">Source platform identifier.</param>
/// <param name="SiteProjectId">Site-scoped project identifier.</param>
/// <param name="FieldKey">Canonical field key.</param>
/// <param name="ExpectedShape">Expected canonical shape name.</param>
/// <param name="ObservedShape">Observed canonical shape name.</param>
/// <param name="ExtractionPathKind">Strongly-typed extraction path used to obtain the value.</param>
/// <param name="NormalizerVersion">Normalizer version tag.</param>
/// <param name="QualityStatus">Quality and schema-drift classification.</param>
/// <param name="TypedFailureCode">Optional strongly-typed failure or drift code.</param>
/// <param name="Note">Optional diagnostic note.</param>
/// <param name="RawSnippet">Optional sanitized raw snippet.</param>
/// <param name="ObservedAtUtc">UTC observation timestamp.</param>
public sealed record FieldLineage(
    SourceId Source,
    SiteProjectId SiteProjectId,
    FieldKey FieldKey,
    NonEmptyString ExpectedShape,
    NonEmptyString ObservedShape,
    ExtractionPath ExtractionPathKind,
    VersionTag NormalizerVersion,
    FieldQualityStatus QualityStatus,
    FailureCode? TypedFailureCode,
    DiagnosticMessage? Note,
    PlainString? RawSnippet,
    UtcTimestamp ObservedAtUtc)
{
    /// <summary>
    /// Strongly-typed <see cref="Types.Brands.FieldKey"/> compatibility accessor for boundary gates.
    /// </summary>
    [JsonIgnore]
    public FieldKey? TypedFieldKey => FieldKey;

    /// <summary>
    /// Returns <see langword="true"/> when this field encountered schema drift or an
    /// unrecoverable parse failure and must be emitted to the drift log.
    /// </summary>
    public PlainBool RequiresDriftLog =>
        PlainBool.From(QualityStatus is FieldQualityStatus.InferredDrift or FieldQualityStatus.Unrecoverable);

    /// <summary>
    /// Replaces CR/LF/tabs/control characters with spaces, collapses blank inputs to
    /// <see langword="null"/> via <see cref="Presence.NullIfBlank"/>, and truncates cleanly
    /// to at most <paramref name="maxLen"/> characters (defaults to 120).
    /// </summary>
    public static PlainString? SanitizeSnippet(PlainString? raw, PositiveInt? maxLen = null)
    {
        int limit = maxLen?.Value ?? 120;
        if (raw is not { } rawValue || Presence.IsBlank(rawValue).Value)
        {
            return null;
        }

        string input = rawValue.Value;
        var builder = new StringBuilder(input.Length);
        foreach (char ch in input)
        {
            builder.Append(char.IsControl(ch) ? ' ' : ch);
        }

        string? normalized = Presence.NullIfBlank(PlainString.From(builder.ToString()))?.Value;
        if (normalized is null)
        {
            return null;
        }

        if (normalized.Length <= limit)
        {
            return PlainString.From(normalized);
        }

        string? truncated = Presence.NullIfBlank(PlainString.From(normalized[..limit]))?.Value;
        return truncated is null ? null : PlainString.From(truncated);
    }
}
