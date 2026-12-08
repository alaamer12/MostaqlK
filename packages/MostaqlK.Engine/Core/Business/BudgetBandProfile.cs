using MostaqlK.Core.Conventions;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Types.Brands;

namespace MostaqlK.Core.Business;

/// <summary>
/// Declarative scenario specification for a single project budget band.
/// </summary>
public sealed record BudgetBandSpec
{
    /// <summary>
    /// Initializes a <see cref="BudgetBandSpec"/> from a typed <see cref="BudgetBandKey"/>,
    /// resolving <see cref="LabelAr"/> from <see cref="LanguageDictionaryService.Default"/>.
    /// </summary>
    public BudgetBandSpec(
        BudgetBandKey bandKey,
        decimal? minInclusive,
        decimal? maxExclusive)
        : this(
            bandKey.Value,
            LanguageDictionaryService.Default.ResolveLabel(LabelKey.From($"band.{bandKey.Value}"), LanguageTag.Arabic),
            minInclusive,
            maxExclusive,
            bandKey)
    {
    }

    /// <summary>
    /// Initializes a <see cref="BudgetBandSpec"/> preserving legacy positional construction.
    /// </summary>
    /// <param name="Key">Canonical band key string.</param>
    /// <param name="LabelAr">Arabic display label for the band.</param>
    /// <param name="MinInclusive">Inclusive lower midpoint bound, or <see langword="null"/> when unbounded below.</param>
    /// <param name="MaxExclusive">Exclusive upper midpoint bound, or <see langword="null"/> when unbounded above.</param>
    /// <param name="BandKey">Optional typed <see cref="BudgetBandKey"/>.</param>
    public BudgetBandSpec(
        string Key,
        string LabelAr,
        decimal? MinInclusive,
        decimal? MaxExclusive,
        BudgetBandKey? BandKey = null)
    {
        this.BandKey = BandKey ?? BudgetBandKey.From(Key);
        this.Key = this.BandKey.Value;
        this.LabelAr = LabelAr;
        this.MinInclusive = MinInclusive;
        this.MaxExclusive = MaxExclusive;
    }

    /// <summary>Typed canonical budget band identifier.</summary>
    public BudgetBandKey BandKey { get; init; }

    /// <summary>Canonical wire/storage band key string.</summary>
    public string Key { get; init; }

    /// <summary>Arabic display label resolved from the built-in Arabic language pack.</summary>
    public string LabelAr { get; init; }

    /// <summary>Inclusive lower midpoint bound, or <see langword="null"/> when unbounded below.</summary>
    public decimal? MinInclusive { get; init; }

    /// <summary>Exclusive upper midpoint bound, or <see langword="null"/> when unbounded above.</summary>
    public decimal? MaxExclusive { get; init; }
}

/// <summary>
/// Single-origin notation profile table and band resolver for project budget ranges.
/// Classifies budgets by range midpoint <c>(Min + Max) / 2</c>, matching analytics projection semantics.
/// </summary>
public static class BudgetBandProfile
{
    /// <summary>Band key for midpoint strictly below 100.</summary>
    public const string Lt100 = "lt_100";

    /// <summary>Band key for midpoint in <c>[100, 500)</c>.</summary>
    public const string Band100To499 = "100_499";

    /// <summary>Band key for midpoint in <c>[500, 1000)</c>.</summary>
    public const string Band500To999 = "500_999";

    /// <summary>Band key for midpoint <c>&gt;= 1000</c>.</summary>
    public const string Gte1000 = "gte_1000";

    /// <summary>
    /// Ordered budget band definitions driving classification and display labels.
    /// </summary>
    public static IReadOnlyList<BudgetBandSpec> Profiles { get; } =
    [
        new BudgetBandSpec(BudgetBandKey.Lt100, minInclusive: null, maxExclusive: 100m),
        new BudgetBandSpec(BudgetBandKey.Band100To499, minInclusive: 100m, maxExclusive: 500m),
        new BudgetBandSpec(BudgetBandKey.Band500To999, minInclusive: 500m, maxExclusive: 1000m),
        new BudgetBandSpec(BudgetBandKey.Gte1000, minInclusive: 1000m, maxExclusive: null),
    ];

    /// <summary>
    /// Resolves the canonical budget band key from the midpoint of <paramref name="range"/>,
    /// or <see langword="null"/> when <paramref name="range"/> is <see langword="null"/>.
    /// </summary>
    public static string? ResolveBand(DecimalRange? range)
    {
        if (range is not { } value)
        {
            return null;
        }

        decimal mid = (value.Min + value.Max) / 2m;
        foreach (BudgetBandSpec profile in Profiles)
        {
            bool meetsMin = profile.MinInclusive is null || mid >= profile.MinInclusive.Value;
            bool underMax = profile.MaxExclusive is null || mid < profile.MaxExclusive.Value;
            if (meetsMin && underMax)
            {
                return profile.Key;
            }
        }

        return null;
    }

    /// <summary>
    /// Resolves the localized display label for <paramref name="bandKey"/> in <paramref name="language"/>
    /// using <paramref name="dictionary"/> (defaulting to <see cref="LanguageDictionaryService.Default"/>),
    /// falling back to the raw <paramref name="bandKey"/> string when unknown.
    /// </summary>
    public static string ResolveLabel(
        string bandKey,
        LanguageTag language,
        LanguageDictionaryService? dictionary = null)
    {
        if (Presence.IsBlank(bandKey))
        {
            return string.Empty;
        }

        return BudgetBandKey.TryFrom(bandKey, out BudgetBandKey typedKey)
            ? ResolveLabel(typedKey, language, dictionary)
            : bandKey;
    }

    /// <summary>
    /// Resolves the localized display label for <paramref name="bandKey"/> in <paramref name="language"/>
    /// using <paramref name="dictionary"/> (defaulting to <see cref="LanguageDictionaryService.Default"/>).
    /// </summary>
    public static string ResolveLabel(
        BudgetBandKey bandKey,
        LanguageTag language,
        LanguageDictionaryService? dictionary = null)
    {
        if (Presence.IsBlank(bandKey.Value))
        {
            return string.Empty;
        }

        LanguageDictionaryService service = dictionary ?? LanguageDictionaryService.Default;
        LabelKey labelKey = LabelKey.From($"band.{bandKey.Value}");
        string resolved = service.ResolveLabel(labelKey, language);
        return string.Equals(resolved, labelKey.Value, StringComparison.Ordinal)
            ? bandKey.Value
            : resolved;
    }
}
