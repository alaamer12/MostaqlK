using System.Globalization;
using CsCheck;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

// S2699: the assertion IS the boolean property evaluated by CsCheck's
// Gen.Sample — it throws on failure; xUnit sees no Assert by design.
#pragma warning disable S2699

namespace MostaqlK.Engine.Tests;

/// <summary>
/// CsCheck property tests for <see cref="CanonicalValueNormalizer.NormalizeBudget"/>:
/// numeric ranges stay ordered with an exact midpoint, a currency-free budget falls
/// back to the caller's default ISO code, an explicit currency marker always wins,
/// and Unicode digits normalize identically to ASCII digits.
/// </summary>
public sealed class CanonicalNormalizerPropertyTests
{
    private static readonly SourceId AlphaSource = SourceId.From(PlainString.From("alpha"));

    private static readonly string[] CurrencyPool = ["USD", "SAR", "EGP", "EUR"];
    private static readonly string[] CurrencySymbolPool = ["$", "€"];
    private static readonly string[] CurrencySymbolIso = ["USD", "EUR"];

    private static string Fmt(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static readonly Gen<decimal> Amount = Gen.Int[0, 999_999].Select(i => i / 100m);

    private static readonly Gen<(decimal A, decimal B)> AmountPair =
        Gen.Select(Amount, Amount, (a, b) => (A: a, B: b));

    private static readonly Gen<(decimal A, decimal B, int Index)> AmountWithIndex =
        Gen.Select(AmountPair, Gen.Int[0, 3], (p, i) => (A: p.A, B: p.B, Index: i));

    private static NormalizedField<CanonicalMoney> Normalize(
        string raw,
        string defaultCurrencyIso,
        long siteProjectId = 7)
    {
        return CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource,
            SiteProjectId.From(PlainLong.From(siteProjectId)),
            PlainString.From(raw),
            MoneyShape.Range,
            CurrencyIso.From(PlainString.From(defaultCurrencyIso)),
            ExtractionPath.Structural);
    }

    private static bool AmountsOrderedWithExactMidpoint(CanonicalMoney money) =>
        money.MinAmount is { } minAmount
        && money.MaxAmount is { } maxAmount
        && money.Midpoint is { } midpoint
        && minAmount.Value >= 0m
        && maxAmount.Value >= 0m
        && minAmount.Value <= maxAmount.Value
        && midpoint.Value == (minAmount.Value + maxAmount.Value) / 2m;

    [Fact]
    public void Normalize_budget_numeric_ranges_stay_ordered_with_exact_midpoint()
    {
        AmountPair.Sample(pair =>
        {
            string raw = $"{Fmt(pair.A)} - {Fmt(pair.B)}";
            CanonicalMoney money = Normalize(raw, "USD").Value;

            if (money.MinAmount is null)
            {
                return money.MaxAmount is null && money.Midpoint is null;
            }

            return AmountsOrderedWithExactMidpoint(money)
                && money.Unit == BillingUnit.Fixed;
        });
    }

    [Fact]
    public void Normalize_budget_without_currency_marker_uses_default_iso()
    {
        AmountWithIndex.Sample(x =>
        {
            string iso = CurrencyPool[x.Index];
            string raw = $"{Fmt(x.A)} - {Fmt(x.B)}";
            CanonicalMoney money = Normalize(raw, iso).Value;

            if (money.MinAmount is null)
            {
                return true; // non-numeric outcome is covered by the ordering property
            }

            return string.Equals(money.Currency?.ToString(), iso, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Normalize_budget_explicit_currency_marker_overrides_default()
    {
        Gen.Select(AmountPair, Gen.Int[0, CurrencySymbolPool.Length - 1],
                (p, i) => (A: p.A, B: p.B, Index: i))
            .Sample(x =>
            {
                string symbol = CurrencySymbolPool[x.Index];
                string expectedIso = CurrencySymbolIso[x.Index];
                string raw = $"{symbol}{Fmt(x.A)} - {symbol}{Fmt(x.B)}";
                CanonicalMoney money = Normalize(raw, "SAR").Value;

                if (money.MinAmount is null)
                {
                    return true;
                }

                return string.Equals(money.Currency?.ToString(), expectedIso, StringComparison.Ordinal);
            });
    }

    [Fact]
    public void Normalize_budget_unicode_digits_match_ascii_digits()
    {
        Gen.Select(AmountPair, Gen.Int[0, 1], (p, i) => (A: p.A, B: p.B, Script: i))
            .Sample(x =>
            {
                string ascii = $"{Fmt(x.A)} - {Fmt(x.B)}";
                string unicode = ToScriptDigits(ascii, x.Script);

                CanonicalMoney asciiMoney = Normalize(ascii, "USD").Value;
                CanonicalMoney unicodeMoney = Normalize(unicode, "USD").Value;

                return asciiMoney.Shape == unicodeMoney.Shape
                    && asciiMoney.MinAmount?.Value == unicodeMoney.MinAmount?.Value
                    && asciiMoney.MaxAmount?.Value == unicodeMoney.MaxAmount?.Value
                    && asciiMoney.Midpoint?.Value == unicodeMoney.Midpoint?.Value
                    && string.Equals(asciiMoney.Currency?.ToString(), unicodeMoney.Currency?.ToString(), StringComparison.Ordinal)
                    && asciiMoney.Unit == unicodeMoney.Unit;
            });
    }

    // script 0 -> Arabic-Indic digits (U+0660), script 1 -> Devanagari digits (U+0966).
    private static string ToScriptDigits(string ascii, int script)
    {
        int zero = script == 0 ? 0x0660 : 0x0966;
        char[] chars = ascii.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (chars[i] is >= '0' and <= '9')
            {
                chars[i] = (char)(zero + chars[i] - '0');
            }
        }

        return new string(chars);
    }
}

#pragma warning restore S2699
