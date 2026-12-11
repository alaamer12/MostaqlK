using System.Text.Json;
using System.Text.Json.Serialization;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>Canonical Admin analytics observation cohort filter.</summary>
[JsonConverter(typeof(AnalyticsCohortJsonConverter))]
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
/// Tier 2 wire-format conversions for <see cref="AnalyticsCohort"/> backed by
/// <see cref="CanonicalEnum"/> and Tier 1 <see cref="LowercaseString"/>.
/// </summary>
public static class AnalyticsCohortExtensions
{
    private static readonly LowercaseString AllWire = LowercaseString.FromNormalized(PlainString.From("all"));
    private static readonly LowercaseString Observed14Wire = LowercaseString.FromNormalized(PlainString.From("observed14"));
    private static readonly LowercaseString Observed21Wire = LowercaseString.FromNormalized(PlainString.From("observed21"));

    /// <summary>Converts <paramref name="cohort"/> to its canonical lowercase Tier 1 <see cref="LowercaseString"/>.</summary>
    public static LowercaseString ToWire(this AnalyticsCohort cohort) => cohort switch
    {
        AnalyticsCohort.All => AllWire,
        AnalyticsCohort.Observed14 => Observed14Wire,
        AnalyticsCohort.Observed21 => Observed21Wire,
        _ => throw new ArgumentOutOfRangeException(nameof(cohort), cohort, "Undefined analytics cohort."),
    };

    /// <summary>Converts <paramref name="cohort"/> to its lowercase wire <see cref="PlainString"/>.</summary>
    public static PlainString ToWirePlain(this AnalyticsCohort cohort) => cohort.ToWire();

    /// <summary>Parses <paramref name="raw"/> via <see cref="EnumPrimitives.TryParseOrDefault{TEnum}"/>.</summary>
    public static AnalyticsCohort ParseOrDefault(PlainString raw, AnalyticsCohort fallback = AnalyticsCohort.All) =>
        EnumPrimitives.TryParseOrDefault(raw, fallback, ignoreCase: true);
}

internal sealed class AnalyticsCohortJsonConverter : CanonicalBrandJsonConverter<AnalyticsCohort>
{
    protected override AnalyticsCohort ParseFromJson(PlainString raw) =>
        (LowercaseString.TryFromNormalized(PlainString.From(raw.Value.Trim()), out LowercaseString normalized) ? normalized.Value : string.Empty) switch
        {
            "all" => AnalyticsCohort.All,
            "observed14" or "observed_14" => AnalyticsCohort.Observed14,
            "observed21" or "observed_21" => AnalyticsCohort.Observed21,
            _ => throw new JsonException($"Invalid AnalyticsCohort '{raw}'."),
        };

    protected override PlainString ToWire(AnalyticsCohort value) => value.ToWire();
}
