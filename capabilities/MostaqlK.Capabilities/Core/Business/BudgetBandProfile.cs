using MostaqlK.Core.Conventions;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Business;

/// <summary>
/// Declarative scenario specification for a single project budget band.
/// </summary>
public sealed record BudgetBandSpec
{
    /// <summary>
    /// Initializes a <see cref="BudgetBandSpec"/> from a typed <see cref="BudgetBandKey"/>,
    /// deriving its <see cref="LabelKey"/> automatically.
    /// </summary>
    public BudgetBandSpec(
        BudgetBandKey bandKey,
        NonNegativeDecimal? minInclusive,
        PositiveDecimal? maxExclusive)
    {
        if (bandKey == default)
        {
            throw new ArgumentException("BudgetBandKey must be initialized.", nameof(bandKey));
        }

        BandKey = bandKey;
        LabelKey = LabelKey.From(PlainString.From($"band.{bandKey}"));
        MinInclusive = minInclusive;
        MaxExclusive = maxExclusive;
    }

    /// <summary>Typed canonical budget band identifier.</summary>
    public BudgetBandKey BandKey { get; init; }

    /// <summary>Dictionary <see cref="Types.Brands.LabelKey"/> resolving localized band labels.</summary>
    public LabelKey LabelKey { get; init; }

    /// <summary>Inclusive lower midpoint bound, or <see langword="null"/> when unbounded below.</summary>
    public NonNegativeDecimal? MinInclusive { get; init; }

    /// <summary>Exclusive upper midpoint bound, or <see langword="null"/> when unbounded above.</summary>
    public PositiveDecimal? MaxExclusive { get; init; }
}

/// <summary>
/// Single-origin notation profile table and band resolver for project budget ranges.
/// Classifies budgets by range midpoint <c>(Min + Max) / 2</c>, matching analytics projection semantics.
/// </summary>
public static class BudgetBandProfile
{
    /// <summary>
    /// Ordered budget band definitions driving classification and display labels.
    /// </summary>
    public static IReadOnlyList<BudgetBandSpec> Profiles { get; } =
    [
        new BudgetBandSpec(BudgetBandKey.Lt100, minInclusive: null, maxExclusive: PositiveDecimal.From(PlainDecimal.From(100m))),
        new BudgetBandSpec(BudgetBandKey.Band100To499, minInclusive: NonNegativeDecimal.From(PlainDecimal.From(100m)), maxExclusive: PositiveDecimal.From(PlainDecimal.From(500m))),
        new BudgetBandSpec(BudgetBandKey.Band500To999, minInclusive: NonNegativeDecimal.From(PlainDecimal.From(500m)), maxExclusive: PositiveDecimal.From(PlainDecimal.From(1000m))),
        new BudgetBandSpec(BudgetBandKey.Gte1000, minInclusive: NonNegativeDecimal.From(PlainDecimal.From(1000m)), maxExclusive: null),
    ];

    /// <summary>
    /// Resolves the typed canonical budget band key from the midpoint of <paramref name="range"/>,
    /// or <see langword="null"/> when <paramref name="range"/> is <see langword="null"/>.
    /// </summary>
    public static BudgetBandKey? ResolveBand(DecimalRange? range)
    {
        if (range is not { } value)
        {
            return null;
        }

        decimal mid = (value.Min + value.Max) / 2m;
        foreach (BudgetBandSpec profile in Profiles)
        {
            bool meetsMin = profile.MinInclusive is null || mid >= profile.MinInclusive.Value.Value;
            bool underMax = profile.MaxExclusive is null || mid < profile.MaxExclusive.Value.Value;
            if (meetsMin && underMax)
            {
                return profile.BandKey;
            }
        }

        return null;
    }

    /// <summary>
    /// Resolves the localized display label for a boundary <paramref name="bandKey"/> in <paramref name="language"/>
    /// using <paramref name="dictionary"/> (defaulting to <see cref="LanguageDictionaryService.Default"/>),
    /// returning the trimmed input or empty string when unrecognized or blank.
    /// </summary>
    public static PlainString ResolveLabel(
        PlainString bandKey,
        LanguageTag language,
        LanguageDictionaryService? dictionary = null)
    {
        PlainString trimmed = bandKey.Trim();
        if (trimmed.Value.Length == 0)
        {
            return PlainString.Empty;
        }

        return BudgetBandKey.TryFrom(trimmed, out BudgetBandKey typedKey)
            ? ResolveLabel(typedKey, language, dictionary)
            : trimmed;
    }

    /// <summary>
    /// Resolves the localized display label for <paramref name="bandKey"/> in <paramref name="language"/>
    /// using <paramref name="dictionary"/> (defaulting to <see cref="LanguageDictionaryService.Default"/>).
    /// </summary>
    public static NonEmptyString ResolveLabel(
        BudgetBandKey bandKey,
        LanguageTag language,
        LanguageDictionaryService? dictionary = null)
    {
        if (bandKey == default)
        {
            throw new ArgumentException("BudgetBandKey must be initialized.", nameof(bandKey));
        }

        LanguageDictionaryService service = dictionary ?? LanguageDictionaryService.Default;
        LabelKey labelKey = LabelKey.From(PlainString.From($"band.{bandKey}"));
        string resolved = service.ResolveLabel(labelKey, language).Value;
        string text = string.Equals(resolved, labelKey.ToString(), StringComparison.Ordinal)
            ? bandKey.ToString()
            : resolved;
        return NonEmptyString.From(PlainString.From(text));
    }
}
