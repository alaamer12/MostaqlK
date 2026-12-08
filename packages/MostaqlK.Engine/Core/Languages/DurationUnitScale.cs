namespace MostaqlK.Core.Languages;

/// <summary>
/// Declarative conversion scale translating a numeric duration in a source-language unit
/// (hours, days, weeks, months, years) into canonical whole days.
/// </summary>
/// <param name="Multiplier">Factor multiplied by the parsed numeric amount (for example 7 for weeks).</param>
/// <param name="Divisor">Divisor applied after multiplication (for example 24 for hours).</param>
/// <param name="RoundCeiling">
/// When <see langword="true"/>, fractional days round upward via <see cref="Math.Ceiling(decimal)"/>;
/// otherwise values round via <see cref="MidpointRounding.AwayFromZero"/>.
/// </param>
public readonly record struct DurationUnitScale(
    decimal Multiplier = 1m,
    decimal Divisor = 1m,
    bool RoundCeiling = false)
{
    /// <summary>Scale converting hours to days using ceiling rounding with a minimum of 1 day.</summary>
    public static DurationUnitScale Hourly { get; } = new(Multiplier: 1m, Divisor: 24m, RoundCeiling: true);

    /// <summary>Identity day scale (<c>1x</c>).</summary>
    public static DurationUnitScale Daily { get; } = new(Multiplier: 1m, Divisor: 1m, RoundCeiling: false);

    /// <summary>Creates a fixed day-multiplier scale (e.g. 7 for weeks, 30 for months, 365 for years).</summary>
    public static DurationUnitScale FromDays(decimal daysPerUnit) =>
        new(Multiplier: daysPerUnit, Divisor: 1m, RoundCeiling: false);

    /// <summary>Converts a parsed positive numeric duration <paramref name="amount"/> into at least 1 day.</summary>
    public int ConvertToDays(decimal amount)
    {
        decimal effectiveDivisor = Divisor > 0m ? Divisor : 1m;
        decimal scaled = Multiplier == 1m && effectiveDivisor > 1m
            ? amount / effectiveDivisor
            : (amount * Multiplier) / effectiveDivisor;
        int rounded = RoundCeiling
            ? (int)Math.Ceiling(scaled)
            : (int)Math.Round(scaled, MidpointRounding.AwayFromZero);
        return Math.Max(1, rounded);
    }
}
