using MostaqlK.Core.Sources;
using MostaqlK.Core.Types.Brands;

namespace MostaqlK.Core.Canonical;

/// <summary>
/// Contract for normalizing raw extracted source fields into canonical shapes while
/// preserving per-field provenance and schema-drift lineage.
/// </summary>
public interface ISourceNormalizer
{
    /// <summary>
    /// Normalizer version identifier stamped into every <see cref="FieldLineage"/>.
    /// </summary>
    public string Version { get; }

    /// <summary>
    /// Normalizes a raw project budget string into <see cref="CanonicalMoney"/>.
    /// </summary>
    public NormalizedField<CanonicalMoney> NormalizeBudget(
        SourceId source,
        long siteProjectId,
        string? raw,
        string expectedShape,
        string defaultCurrencyIso,
        string extractionPath,
        string? projectType = null,
        string? renewalPeriod = null,
        TimeProvider? clock = null);

    /// <summary>
    /// Strongly-typed overload normalizing a raw project budget string into <see cref="CanonicalMoney"/>.
    /// </summary>
    public NormalizedField<CanonicalMoney> NormalizeBudget(
        SourceId source,
        long siteProjectId,
        string? raw,
        MoneyShape expectedShape,
        CurrencyIso? defaultCurrency,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        string? projectType = null,
        string? renewalPeriod = null,
        TimeProvider? clock = null) =>
        NormalizeBudget(
            source,
            siteProjectId,
            raw,
            expectedShape.ToString(),
            defaultCurrency?.Value ?? string.Empty,
            extractionPath.ToWireString(),
            projectType,
            renewalPeriod,
            clock);

    /// <summary>
    /// Normalizes a raw proposal count string and/or parsed integer count into <see cref="CanonicalQuantity"/>.
    /// </summary>
    public NormalizedField<CanonicalQuantity> NormalizeProposalCount(
        SourceId source,
        long siteProjectId,
        string? raw,
        int? parsedCount,
        string extractionPath,
        TimeProvider? clock = null);

    /// <summary>
    /// Strongly-typed overload normalizing a raw proposal count string and/or parsed integer count into <see cref="CanonicalQuantity"/>.
    /// </summary>
    public NormalizedField<CanonicalQuantity> NormalizeProposalCount(
        SourceId source,
        long siteProjectId,
        string? raw,
        int? parsedCount,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        TimeProvider? clock = null) =>
        NormalizeProposalCount(
            source,
            siteProjectId,
            raw,
            parsedCount,
            extractionPath.ToWireString(),
            clock);

    /// <summary>
    /// Normalizes a raw duration string and/or parsed day count into <see cref="CanonicalDuration"/>.
    /// </summary>
    public NormalizedField<CanonicalDuration> NormalizeDuration(
        SourceId source,
        long siteProjectId,
        string? raw,
        int? parsedDays,
        string? renewalPeriod,
        string extractionPath,
        TimeProvider? clock = null);

    /// <summary>
    /// Strongly-typed overload normalizing a raw duration string and/or parsed day count into <see cref="CanonicalDuration"/>.
    /// </summary>
    public NormalizedField<CanonicalDuration> NormalizeDuration(
        SourceId source,
        long siteProjectId,
        string? raw,
        int? parsedDays,
        string? renewalPeriod,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        TimeProvider? clock = null) =>
        NormalizeDuration(
            source,
            siteProjectId,
            raw,
            parsedDays,
            renewalPeriod,
            extractionPath.ToWireString(),
            clock);

    /// <summary>
    /// Normalizes a completion rate percentage or qualitative band into <see cref="CanonicalQuantity"/>.
    /// </summary>
    public NormalizedField<CanonicalQuantity> NormalizeCompletionMetric(
        SourceId source,
        long siteProjectId,
        string? raw,
        string expectedShape,
        string extractionPath,
        TimeProvider? clock = null);

    /// <summary>
    /// Strongly-typed overload normalizing a completion rate percentage or qualitative band into <see cref="CanonicalQuantity"/>.
    /// </summary>
    public NormalizedField<CanonicalQuantity> NormalizeCompletionMetric(
        SourceId source,
        long siteProjectId,
        string? raw,
        QuantityShape expectedShape,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        TimeProvider? clock = null) =>
        NormalizeCompletionMetric(
            source,
            siteProjectId,
            raw,
            expectedShape.ToString(),
            extractionPath.ToWireString(),
            clock);
}
