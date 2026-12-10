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
public sealed record FieldLineage(
    SourceId Source,
    long SiteProjectId,
    string FieldKey,
    string ExpectedShape,
    string ObservedShape,
    string ExtractionPath,
    string NormalizerVersion,
    FieldQualityStatus QualityStatus,
    string? FailureCode,
    string? Note,
    string? RawSnippet,
    DateTimeOffset ObservedAtUtc)
{
    /// <summary>
    /// Strongly-typed <see cref="Types.Brands.ExtractionPath"/> parsed from <see cref="ExtractionPath"/>.
    /// </summary>
    [JsonIgnore]
    public ExtractionPath ExtractionPathKind => ExtractionPathExtensions.ParseOrUnknown(PlainString.From(ExtractionPath));

    /// <summary>
    /// Strongly-typed <see cref="Types.Brands.FieldKey"/> parsed from <see cref="FieldKey"/>,
    /// or <see langword="null"/> when blank or non-canonical.
    /// </summary>
    [JsonIgnore]
    public FieldKey? TypedFieldKey =>
        Types.Brands.FieldKey.TryFrom(PlainString.From(FieldKey), out FieldKey key) ? key : null;

    /// <summary>
    /// Strongly-typed <see cref="Types.Brands.FailureCode"/> parsed from <see cref="FailureCode"/>,
    /// or <see langword="null"/> when absent or non-canonical.
    /// </summary>
    [JsonIgnore]
    public FailureCode? TypedFailureCode =>
        Types.Brands.FailureCode.TryFrom(PlainString.From(FailureCode), out FailureCode code) ? code : null;

    /// <summary>
    /// Returns <see langword="true"/> when this field encountered schema drift or an
    /// unrecoverable parse failure and must be emitted to the drift log.
    /// </summary>
    public bool RequiresDriftLog =>
        QualityStatus is FieldQualityStatus.InferredDrift or FieldQualityStatus.Unrecoverable;

    /// <summary>
    /// Replaces CR/LF/tabs/control characters with spaces, collapses blank inputs to
    /// <see langword="null"/> via <see cref="Presence.NullIfBlank"/>, and truncates cleanly
    /// to at most <paramref name="maxLen"/> characters.
    /// </summary>
    public static string? SanitizeSnippet(string? raw, int maxLen = 120)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxLen, 0);

        if (Presence.IsBlank(raw))
        {
            return null;
        }

        var builder = new StringBuilder(raw.Length);
        foreach (char ch in raw)
        {
            builder.Append(char.IsControl(ch) ? ' ' : ch);
        }

        string? normalized = Presence.NullIfBlank(builder.ToString());
        if (normalized is null)
        {
            return null;
        }

        if (normalized.Length <= maxLen)
        {
            return normalized;
        }

        return Presence.NullIfBlank(normalized[..maxLen]);
    }
}
