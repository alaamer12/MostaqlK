using System.Text.Json;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class TypingPrimitivesTests
{
    [Fact]
    public void Plain_and_refined_strings_enforce_non_empty_lowercase_and_uppercase_states()
    {
        PlainString blank = PlainString.From("   \t\r\n ");
        Assert.False(blank.TryToNonEmpty(out _));
        Assert.Throws<ArgumentException>(() => NonEmptyString.From(blank));
        Assert.Throws<ArgumentException>(() => LowercaseString.FromNormalized(blank));
        Assert.Throws<ArgumentException>(() => UppercaseString.FromNormalized(blank));

        NonEmptyString nonEmpty = NonEmptyString.From(PlainString.From("Hello"));
        PlainString widenedFromNonEmpty = nonEmpty;
        Assert.Equal("Hello", widenedFromNonEmpty.Value);

        LowercaseString lowered = LowercaseString.FromNormalized(PlainString.From("USD"));
        Assert.Equal("usd", lowered.Value);
        Assert.Equal("usd", LowercaseString.FromNormalized(lowered).Value); // idempotent
        Assert.False(LowercaseString.TryFromExact(PlainString.From("Usd"), out _));
        Assert.True(LowercaseString.TryFromExact(PlainString.From("usd"), out LowercaseString exactLower));
        Assert.Equal("usd", exactLower.Value);

        UppercaseString upper = UppercaseString.FromNormalized(PlainString.From("egp"));
        Assert.Equal("EGP", upper.Value);
        Assert.Equal("EGP", UppercaseString.FromNormalized(upper).Value); // idempotent
        Assert.False(UppercaseString.TryFromExact(PlainString.From("egp"), out _));
        Assert.True(UppercaseString.TryFromExact(PlainString.From("EGP"), out UppercaseString exactUpper));
        Assert.Equal("EGP", exactUpper.Value);
    }

    [Fact]
    public void Numeric_refinements_enforce_signs_percentages_and_finite_doubles()
    {
        Assert.False(NonNegativeInt.TryFrom(PlainInt.From(-1), out _));
        Assert.True(NonNegativeInt.TryFrom(PlainInt.From(0), out NonNegativeInt zeroInt));
        Assert.Equal(0, zeroInt.Value);
        Assert.False(PositiveInt.TryFrom(PlainInt.From(0), out _));
        PositiveInt posInt = PositiveInt.From(PlainInt.From(7));
        NonNegativeInt widenedInt = posInt;
        PlainInt plainInt = posInt;
        Assert.Equal(7, widenedInt.Value);
        Assert.Equal(7, plainInt.Value);

        Assert.False(NonNegativeLong.TryFrom(PlainLong.From(-5L), out _));
        Assert.False(PositiveLong.TryFrom(PlainLong.From(0L), out _));
        PositiveLong posLong = PositiveLong.From(PlainLong.From(42L));
        NonNegativeLong widenedLong = posLong;
        Assert.Equal(42L, widenedLong.Value);

        Assert.False(NonNegativeDecimal.TryFrom(PlainDecimal.From(-0.01m), out _));
        Assert.False(PositiveDecimal.TryFrom(PlainDecimal.From(0m), out _));
        Assert.True(PositiveDecimal.TryFrom(PlainDecimal.From(12.5m), out _));

        Assert.False(PercentageDecimal.TryFrom(PlainDecimal.From(-0.1m), out _));
        Assert.False(PercentageDecimal.TryFrom(PlainDecimal.From(100.1m), out _));
        Assert.True(PercentageDecimal.TryFrom(PlainDecimal.From(0m), out _));
        Assert.True(PercentageDecimal.TryFrom(PlainDecimal.From(100m), out _));

        Assert.False(FiniteDouble.TryFrom(PlainDouble.From(double.NaN), out _));
        Assert.False(FiniteDouble.TryFrom(PlainDouble.From(double.PositiveInfinity), out _));
        Assert.False(FiniteDouble.TryFrom(PlainDouble.From(double.NegativeInfinity), out _));
        FiniteDouble negZero = FiniteDouble.From(PlainDouble.From(-0.0d));
        Assert.False(double.IsNegative(negZero.Value));
        Assert.Equal(0.0d, negZero.Value);
    }

    [Fact]
    public void Utc_instant_normalizes_offsets_and_rejects_invalid_strings()
    {
        Assert.False(UtcInstant.TryParse(PlainString.From("  "), out _));
        Assert.False(UtcInstant.TryParse(PlainString.From("not-a-date"), out _));

        Assert.True(UtcInstant.TryParse(PlainString.From("2026-12-10T15:00:00+02:00"), out UtcInstant instant));
        Assert.Equal(TimeSpan.Zero, instant.Value.Offset);
        Assert.Equal(13, instant.Value.Hour);
    }

    [Fact]
    public void Tier1_primitives_round_trip_flat_through_json()
    {
        var payload = new
        {
            Text = PlainString.From("hello"),
            NonEmpty = NonEmptyString.From(PlainString.From("world")),
            Lower = LowercaseString.FromNormalized(PlainString.From("AbC")),
            Upper = UppercaseString.FromNormalized(PlainString.From("xYz")),
            PosInt = PositiveInt.From(PlainInt.From(9)),
            Pct = PercentageDecimal.From(PlainDecimal.From(64.5m)),
            Finite = FiniteDouble.From(PlainDouble.From(3.25)),
            Flag = PlainBool.True,
            At = UtcInstant.From(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)),
        };

        string json = JsonSerializer.Serialize(payload);
        Assert.Contains("\"Text\":\"hello\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Lower\":\"abc\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Upper\":\"XYZ\"", json, StringComparison.Ordinal);
        Assert.Contains("\"PosInt\":9", json, StringComparison.Ordinal);
        Assert.Contains("\"Flag\":true", json, StringComparison.Ordinal);

        Assert.Equal(PositiveInt.From(PlainInt.From(5)), JsonSerializer.Deserialize<PositiveInt>("5"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PositiveInt>("0"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<NonEmptyString>("\"   \""));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PercentageDecimal>("101"));
    }
}
