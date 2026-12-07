using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Business;

/// <summary>
/// Declarative scenario specification for a single project budget band.
/// </summary>
public sealed record BudgetBandSpec(
    string Key,
    string LabelAr,
    decimal? MinInclusive,
    decimal? MaxExclusive);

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
        new BudgetBandSpec(Lt100, "أقل من 100", MinInclusive: null, MaxExclusive: 100m),
        new BudgetBandSpec(Band100To499, "100 - 499", MinInclusive: 100m, MaxExclusive: 500m),
        new BudgetBandSpec(Band500To999, "500 - 999", MinInclusive: 500m, MaxExclusive: 1000m),
        new BudgetBandSpec(Gte1000, "1000 فأكثر", MinInclusive: 1000m, MaxExclusive: null),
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
}
