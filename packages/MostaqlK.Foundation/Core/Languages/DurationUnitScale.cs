using MostaqlK.Types.Primitives;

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
    PositiveDecimal Multiplier,
    PositiveDecimal Divisor,
    PlainBool RoundCeiling)
{
    private static readonly PositiveDecimal OneDecimal = PositiveDecimal.From(PlainDecimal.From(1m));

    /// <summary>Initializes an identity daily scale (<c>1x</c>).</summary>
    public DurationUnitScale()
        : this(OneDecimal, OneDecimal, PlainBool.False)
    {
    }

    /// <summary>Scale converting hours to days using ceiling rounding with a minimum of 1 day.</summary>
    public static DurationUnitScale Hourly { get; } = new(
        Multiplier: OneDecimal,
        Divisor: PositiveDecimal.From(PlainDecimal.From(24m)),
        RoundCeiling: PlainBool.True);

    /// <summary>Identity day scale (<c>1x</c>).</summary>
    public static DurationUnitScale Daily { get; } = new(
        Multiplier: OneDecimal,
        Divisor: OneDecimal,
        RoundCeiling: PlainBool.False);

    /// <summary>Creates a fixed day-multiplier scale (e.g. 7 for weeks, 30 for months, 365 for years).</summary>
    public static DurationUnitScale FromDays(PositiveDecimal daysPerUnit) =>
        new(Multiplier: daysPerUnit, Divisor: OneDecimal, RoundCeiling: PlainBool.False);

    /// <summary>Converts a parsed positive numeric duration <paramref name="amount"/> into at least 1 day.</summary>
    public PositiveInt ConvertToDays(PositiveDecimal amount)
    {
        decimal effectiveDivisor = Divisor.Value > 0m ? Divisor.Value : 1m;
        decimal scaled = Multiplier.Value == 1m && effectiveDivisor > 1m
            ? amount.Value / effectiveDivisor
            : (amount.Value * Multiplier.Value) / effectiveDivisor;
        int rounded = RoundCeiling.Value
            ? (int)Math.Ceiling(scaled)
            : (int)Math.Round(scaled, MidpointRounding.AwayFromZero);
        return PositiveInt.From(PlainInt.From(Math.Max(1, rounded)));
    }
}
