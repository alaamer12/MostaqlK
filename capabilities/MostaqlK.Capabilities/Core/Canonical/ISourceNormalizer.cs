using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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
    public VersionTag Version { get; }

    /// <summary>
    /// Normalizes a raw project budget string into <see cref="CanonicalMoney"/>.
    /// </summary>
    public NormalizedField<CanonicalMoney> NormalizeBudget(
        SourceId source,
        SiteProjectId siteProjectId,
        PlainString? raw,
        MoneyShape expectedShape,
        CurrencyIso? defaultCurrency,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        PlainString? projectType = null,
        PlainString? renewalPeriod = null,
        TimeProvider? clock = null);

    /// <summary>
    /// Normalizes a raw proposal count string and/or parsed integer count into <see cref="CanonicalQuantity"/>.
    /// </summary>
    public NormalizedField<CanonicalQuantity> NormalizeProposalCount(
        SourceId source,
        SiteProjectId siteProjectId,
        PlainString? raw,
        NonNegativeInt? parsedCount,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        TimeProvider? clock = null);

    /// <summary>
    /// Normalizes a raw duration string and/or parsed day count into <see cref="CanonicalDuration"/>.
    /// </summary>
    public NormalizedField<CanonicalDuration> NormalizeDuration(
        SourceId source,
        SiteProjectId siteProjectId,
        PlainString? raw,
        DurationDays? parsedDays,
        PlainString? renewalPeriod,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        TimeProvider? clock = null);

    /// <summary>
    /// Normalizes a completion rate percentage or qualitative band into <see cref="CanonicalQuantity"/>.
    /// </summary>
    public NormalizedField<CanonicalQuantity> NormalizeCompletionMetric(
        SourceId source,
        SiteProjectId siteProjectId,
        PlainString? raw,
        QuantityShape expectedShape,
        ExtractionPath extractionPath,
        LanguageTag? language = null,
        TimeProvider? clock = null);
}
