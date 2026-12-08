using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Types.Brands;

/// <summary>
/// Canonical Admin analytics observation cohort filter.
/// </summary>
public enum AnalyticsCohort
{
    /// <summary>All observed projects regardless of window.</summary>
    All = 0,

    /// <summary>Projects observed within the last 14 days.</summary>
    Observed14 = 1,

    /// <summary>Projects observed within the last 21 days.</summary>
    Observed21 = 2,
}

/// <summary>
/// Canonical wire-format conversions for <see cref="AnalyticsCohort"/> backed by
/// <see cref="CanonicalEnum"/>.
/// </summary>
public static class AnalyticsCohortExtensions
{
    /// <summary>
    /// Converts <paramref name="cohort"/> to its lowercase wire string
    /// (<c>"all"</c>, <c>"observed14"</c>, or <c>"observed21"</c>).
    /// </summary>
    public static string ToWireString(this AnalyticsCohort cohort) => cohort switch
    {
        AnalyticsCohort.All => "all",
        AnalyticsCohort.Observed14 => "observed14",
        AnalyticsCohort.Observed21 => "observed21",
        _ => throw new ArgumentOutOfRangeException(nameof(cohort), cohort, "Undefined analytics cohort."),
    };

    /// <summary>
    /// Parses <paramref name="raw"/> via <see cref="CanonicalEnum.TryParseOrDefault{TEnum}"/>,
    /// returning <paramref name="fallback"/> for blank, unrecognized, or undefined numeric values.
    /// </summary>
    public static AnalyticsCohort ParseOrDefault(string? raw, AnalyticsCohort fallback = AnalyticsCohort.All) =>
        CanonicalEnum.TryParseOrDefault(raw, fallback, ignoreCase: true);
}
