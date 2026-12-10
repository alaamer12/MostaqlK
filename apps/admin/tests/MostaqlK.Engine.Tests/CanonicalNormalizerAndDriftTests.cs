using MostaqlK.Core.Canonical;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class CanonicalNormalizerAndDriftTests
{
    private sealed class StubTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly SourceId AlphaSource = SourceId.From(PlainString.From("alpha"));
    private static readonly DateTimeOffset FixedUtc = new(2026, 12, 8, 15, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Sanitize_snippet_strips_control_chars_trims_and_truncates()
    {
        Assert.Null(FieldLineage.SanitizeSnippet(null));
        Assert.Null(FieldLineage.SanitizeSnippet("  \r\n\t  "));

        string? cleaned = FieldLineage.SanitizeSnippet("  50\r\n\tUSD  ");
        Assert.NotNull(cleaned);
        Assert.DoesNotContain('\r', cleaned);
        Assert.DoesNotContain('\n', cleaned);
        Assert.DoesNotContain('\t', cleaned);
        Assert.StartsWith("50", cleaned, StringComparison.Ordinal);
        Assert.EndsWith("USD", cleaned, StringComparison.Ordinal);

        string longInput = new('a', 150);
        string? truncated = FieldLineage.SanitizeSnippet(longInput, 40);
        Assert.NotNull(truncated);
        Assert.Equal(40, truncated.Length);

        Assert.Throws<ArgumentOutOfRangeException>(() => FieldLineage.SanitizeSnippet("abc", 0));
    }

    [Theory]
    [InlineData(FieldQualityStatus.Valid, false)]
    [InlineData(FieldQualityStatus.Absent, false)]
    [InlineData(FieldQualityStatus.InferredDrift, true)]
    [InlineData(FieldQualityStatus.Unrecoverable, true)]
    public void Requires_drift_log_matches_quality_status(FieldQualityStatus status, bool expected)
    {
        var lineage = new FieldLineage(
            AlphaSource,
            101,
            "budget",
            "Range",
            "Range",
            "Structural",
            "v1",
            status,
            null,
            null,
            null,
            FixedUtc);

        Assert.Equal(expected, lineage.RequiresDriftLog);
    }

    [Fact]
    public void Normalize_budget_handles_absent_input()
    {
        var clock = new StubTimeProvider(FixedUtc);
        NormalizedField<CanonicalMoney> result = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, 42, "   \t ", "Range", "USD", "Structural", clock: clock);

        Assert.Equal(MoneyShape.Unset, result.Value.Shape);
        Assert.Null(result.Value.MinAmount);
        Assert.Null(result.Value.MaxAmount);
        Assert.Null(result.Value.Midpoint);
        Assert.Null(result.Value.CurrencyIso);
        Assert.Equal(BillingUnit.Unknown, result.Value.Unit);
        Assert.Equal(FieldQualityStatus.Absent, result.Lineage.QualityStatus);
        Assert.False(result.Lineage.RequiresDriftLog);
        Assert.Equal(FixedUtc, result.Lineage.ObservedAtUtc);
    }

    [Theory]
    [InlineData("$250", "SAR", MoneyShape.Exact, 250, 250, 250, "USD", BillingUnit.Fixed)]
    [InlineData("100 - 250 ر.س", "USD", MoneyShape.Range, 100, 250, 175, "SAR", BillingUnit.Fixed)]
    [InlineData("١٠٠ - ٢٠٠ ج.م", "USD", MoneyShape.Range, 100, 200, 150, "EGP", BillingUnit.Fixed)]
    [InlineData("€500 - €1,000", "USD", MoneyShape.Range, 500, 1000, 750, "EUR", BillingUnit.Fixed)]
    [InlineData("150 - 350", "SAR", MoneyShape.Range, 150, 350, 250, "SAR", BillingUnit.Fixed)]
    public void Normalize_budget_parses_currencies_and_ranges(
        string raw,
        string defaultCurrency,
        MoneyShape expectedShape,
        decimal min,
        decimal max,
        decimal midpoint,
        string expectedCurrency,
        BillingUnit expectedUnit)
    {
        NormalizedField<CanonicalMoney> result = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource,
            77,
            raw,
            expectedShape.ToString(),
            defaultCurrency,
            "Structural",
            clock: new StubTimeProvider(FixedUtc));

        Assert.Equal(expectedShape, result.Value.Shape);
        Assert.Equal(min, result.Value.MinAmount);
        Assert.Equal(max, result.Value.MaxAmount);
        Assert.Equal(midpoint, result.Value.Midpoint);
        Assert.Equal(expectedCurrency, result.Value.CurrencyIso);
        Assert.Equal(expectedUnit, result.Value.Unit);
        Assert.Equal(FieldQualityStatus.Valid, result.Lineage.QualityStatus);
        Assert.False(result.Lineage.RequiresDriftLog);
    }

    [Fact]
    public void Normalize_budget_detects_hourly_and_recurring_billing_units()
    {
        NormalizedField<CanonicalMoney> hourly = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, 1, "$15 - $30 /hr", "HourlyRange", "USD", "Structural");

        Assert.Equal(MoneyShape.HourlyRange, hourly.Value.Shape);
        Assert.Equal(BillingUnit.Hourly, hourly.Value.Unit);
        Assert.Equal(22.5m, hourly.Value.Midpoint);
        Assert.Equal(FieldQualityStatus.Valid, hourly.Lineage.QualityStatus);

        NormalizedField<CanonicalMoney> arabicHourly = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, 2, "50 - 100 ريال بالساعة", "Range", "USD", "Structural");

        Assert.Equal(MoneyShape.HourlyRange, arabicHourly.Value.Shape);
        Assert.Equal(BillingUnit.Hourly, arabicHourly.Value.Unit);
        Assert.Equal("SAR", arabicHourly.Value.CurrencyIso);
        Assert.Equal(FieldQualityStatus.InferredDrift, arabicHourly.Lineage.QualityStatus);
        Assert.Equal("DRIFT_SHAPE_CHANGED", arabicHourly.Lineage.FailureCode);

        NormalizedField<CanonicalMoney> recurring = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, 3, "500 USD", "Exact", "USD", "Structural", renewalPeriod: "شهري");

        Assert.Equal(MoneyShape.Exact, recurring.Value.Shape);
        Assert.Equal(BillingUnit.Recurring, recurring.Value.Unit);
        Assert.Equal(FieldQualityStatus.Valid, recurring.Lineage.QualityStatus);
    }

    [Fact]
    public void Normalize_budget_marks_drift_when_shape_changes_or_inference_recovers()
    {
        NormalizedField<CanonicalMoney> shapeDrift = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, 10, "$500", "Range", "USD", "Structural");

        Assert.Equal(MoneyShape.Exact, shapeDrift.Value.Shape);
        Assert.Equal(500m, shapeDrift.Value.Midpoint);
        Assert.Equal(FieldQualityStatus.InferredDrift, shapeDrift.Lineage.QualityStatus);
        Assert.Equal("DRIFT_SHAPE_CHANGED", shapeDrift.Lineage.FailureCode);
        Assert.True(shapeDrift.Lineage.RequiresDriftLog);

        NormalizedField<CanonicalMoney> inferenceDrift = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, 11, "$100 - $200", "Range", "USD", "Inference");

        Assert.Equal(MoneyShape.Range, inferenceDrift.Value.Shape);
        Assert.Equal(FieldQualityStatus.InferredDrift, inferenceDrift.Lineage.QualityStatus);
        Assert.Equal("DRIFT_EXTRACTION_INFERENCE", inferenceDrift.Lineage.FailureCode);
        Assert.True(inferenceDrift.Lineage.RequiresDriftLog);
    }

    [Theory]
    [InlineData("غير محدد", "Qualitative", FieldQualityStatus.Valid)]
    [InlineData("Negotiable", "Range", FieldQualityStatus.InferredDrift)]
    [InlineData("TBD", "Range", FieldQualityStatus.InferredDrift)]
    [InlineData("حسب الاتفاق", "Range", FieldQualityStatus.InferredDrift)]
    public void Normalize_budget_handles_qualitative_phrases_without_numeric_loss(
        string raw,
        string expectedShape,
        FieldQualityStatus expectedStatus)
    {
        NormalizedField<CanonicalMoney> result = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, 20, raw, expectedShape, "USD", "Structural");

        Assert.Equal(MoneyShape.Qualitative, result.Value.Shape);
        Assert.Null(result.Value.MinAmount);
        Assert.Null(result.Value.MaxAmount);
        Assert.Null(result.Value.Midpoint);
        Assert.Equal(expectedStatus, result.Lineage.QualityStatus);
    }

    [Theory]
    [InlineData("completely invalid budget text", "PARSE_UNRECOVERABLE_BUDGET")]
    [InlineData("$100 - 200 SAR", "PARSE_CONTRADICTORY_CURRENCY")]
    [InlineData("100 XYZ", "PARSE_UNRECOGNIZED_CURRENCY")]
    [InlineData("100 £", "PARSE_UNRECOGNIZED_CURRENCY")]
    public void Normalize_budget_marks_only_field_unrecoverable_on_malformed_or_contradictory_input(
        string raw,
        string expectedFailureCode)
    {
        NormalizedField<CanonicalMoney> result = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, 30, raw, "Range", "USD", "Structural");

        Assert.Equal(MoneyShape.Unset, result.Value.Shape);
        Assert.Null(result.Value.MinAmount);
        Assert.Null(result.Value.MaxAmount);
        Assert.Null(result.Value.Midpoint);
        Assert.Equal(FieldQualityStatus.Unrecoverable, result.Lineage.QualityStatus);
        Assert.Equal(expectedFailureCode, result.Lineage.FailureCode);
        Assert.True(result.Lineage.RequiresDriftLog);
    }

    [Fact]
    public void Normalize_proposal_count_handles_exact_coarse_range_qualitative_and_unrecoverable()
    {
        NormalizedField<CanonicalQuantity> exact = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, 1, "7 عروض", 7, "Structural");
        Assert.Equal(QuantityShape.Exact, exact.Value.Shape);
        Assert.Equal(7m, exact.Value.ExactValue);
        Assert.Equal(FieldQualityStatus.Valid, exact.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> zeroExact = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, 2, "أضف أول عرض", 0, "Structural");
        Assert.Equal(QuantityShape.Exact, zeroExact.Value.Shape);
        Assert.Equal(0m, zeroExact.Value.ExactValue);
        Assert.Equal(FieldQualityStatus.Valid, zeroExact.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> zeroQualitative = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, 3, "أضف أول عرض", null, "Structural");
        Assert.Equal(QuantityShape.QualitativeBand, zeroQualitative.Value.Shape);
        Assert.Equal(FieldQualityStatus.InferredDrift, zeroQualitative.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> coarse = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, 4, "١٠ - ٢٠ عرض", null, "Structural");
        Assert.Equal(QuantityShape.CoarseRange, coarse.Value.Shape);
        Assert.Equal(10m, coarse.Value.RangeMin);
        Assert.Equal(20m, coarse.Value.RangeMax);
        Assert.Equal(FieldQualityStatus.InferredDrift, coarse.Lineage.QualityStatus);
        Assert.Equal("DRIFT_SHAPE_CHANGED", coarse.Lineage.FailureCode);

        NormalizedField<CanonicalQuantity> openRange = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, 5, "10+", null, "Structural");
        Assert.Equal(QuantityShape.CoarseRange, openRange.Value.Shape);
        Assert.Equal(10m, openRange.Value.RangeMin);
        Assert.Null(openRange.Value.RangeMax);
        Assert.Equal(FieldQualityStatus.InferredDrift, openRange.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> unrecoverable = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, 6, "???", null, "Structural");
        Assert.Equal(QuantityShape.Unset, unrecoverable.Value.Shape);
        Assert.Equal(FieldQualityStatus.Unrecoverable, unrecoverable.Lineage.QualityStatus);
    }

    [Fact]
    public void Normalize_duration_handles_exact_ranges_recurring_and_unrecoverable()
    {
        NormalizedField<CanonicalDuration> exact = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, 1, "14 يوم", 14, null, "Structural");
        Assert.Equal(DurationShape.ExactDays, exact.Value.Shape);
        Assert.Equal(14, exact.Value.MinDays);
        Assert.Equal(14, exact.Value.MaxDays);
        Assert.Equal(FieldQualityStatus.Valid, exact.Lineage.QualityStatus);

        NormalizedField<CanonicalDuration> range = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, 2, "2 - 4 أسابيع", null, null, "Structural");
        Assert.Equal(DurationShape.RangeDays, range.Value.Shape);
        Assert.Equal(14, range.Value.MinDays);
        Assert.Equal(28, range.Value.MaxDays);
        Assert.Equal(FieldQualityStatus.InferredDrift, range.Lineage.QualityStatus);

        NormalizedField<CanonicalDuration> recurring = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, 3, null, null, "شهري", "Structural");
        Assert.Equal(DurationShape.RecurringPeriod, recurring.Value.Shape);
        Assert.Equal("شهري", recurring.Value.PeriodLabel);
        Assert.Equal(FieldQualityStatus.Valid, recurring.Lineage.QualityStatus);

        NormalizedField<CanonicalDuration> driftedRecurring = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, 4, "متجدد", null, null, "Structural");
        Assert.Equal(DurationShape.RecurringPeriod, driftedRecurring.Value.Shape);
        Assert.Equal(FieldQualityStatus.InferredDrift, driftedRecurring.Lineage.QualityStatus);

        NormalizedField<CanonicalDuration> absent = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, 5, null, null, null, "Structural");
        Assert.Equal(DurationShape.Unset, absent.Value.Shape);
        Assert.Equal(FieldQualityStatus.Absent, absent.Lineage.QualityStatus);

        NormalizedField<CanonicalDuration> bad = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, 6, "not a duration", null, null, "Structural");
        Assert.Equal(DurationShape.Unset, bad.Value.Shape);
        Assert.Equal(FieldQualityStatus.Unrecoverable, bad.Lineage.QualityStatus);
    }

    [Fact]
    public void Normalize_completion_metric_handles_percentages_qualitative_bands_and_drift()
    {
        NormalizedField<CanonicalQuantity> exact = CanonicalValueNormalizer.Default.NormalizeCompletionMetric(
            AlphaSource, 1, "88%", "Exact", "Structural");
        Assert.Equal(QuantityShape.Exact, exact.Value.Shape);
        Assert.Equal(88m, exact.Value.ExactValue);
        Assert.Equal(FieldQualityStatus.Valid, exact.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> driftedPct = CanonicalValueNormalizer.Default.NormalizeCompletionMetric(
            AlphaSource, 2, "٩٢%", "QualitativeBand", "Structural");
        Assert.Equal(QuantityShape.Exact, driftedPct.Value.Shape);
        Assert.Equal(92m, driftedPct.Value.ExactValue);
        Assert.Equal(FieldQualityStatus.InferredDrift, driftedPct.Lineage.QualityStatus);
        Assert.Equal("DRIFT_SHAPE_CHANGED", driftedPct.Lineage.FailureCode);

        NormalizedField<CanonicalQuantity> band = CanonicalValueNormalizer.Default.NormalizeCompletionMetric(
            AlphaSource, 3, "جيد جداً", "QualitativeBand", "Structural");
        Assert.Equal(QuantityShape.QualitativeBand, band.Value.Shape);
        Assert.Equal("جيد جداً", band.Value.BandLabel);
        Assert.Equal(FieldQualityStatus.Valid, band.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> placeholder = CanonicalValueNormalizer.Default.NormalizeCompletionMetric(
            AlphaSource, 4, "لم يحسب بعد", "Exact", "Structural");
        Assert.Equal(QuantityShape.Unset, placeholder.Value.Shape);
        Assert.Equal(FieldQualityStatus.Absent, placeholder.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> invalidPct = CanonicalValueNormalizer.Default.NormalizeCompletionMetric(
            AlphaSource, 5, "150%", "Exact", "Structural");
        Assert.Equal(QuantityShape.Unset, invalidPct.Value.Shape);
        Assert.Equal(FieldQualityStatus.Unrecoverable, invalidPct.Lineage.QualityStatus);
    }

    [Fact]
    public void Typed_canonical_overloads_and_lineage_brands_roundtrip_cleanly()
    {
        var clock = new StubTimeProvider(FixedUtc);

        var typedMoney = new CanonicalMoney(
            MoneyShape.Range,
            100m,
            250m,
            175m,
            CurrencyIso.Sar,
            BillingUnit.Fixed,
            "100 - 250 ر.س");
        Assert.Equal("SAR", typedMoney.CurrencyIso);
        Assert.Equal(CurrencyIso.Sar, typedMoney.Currency);

        var unsetMoney = new CanonicalMoney(MoneyShape.Unset, null, null, null, null, BillingUnit.Unknown, null);
        Assert.Null(unsetMoney.Currency);

        NormalizedField<CanonicalMoney> budget = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource,
            901,
            "100 - 250 ر.س",
            MoneyShape.Range,
            CurrencyIso.Usd,
            ExtractionPath.Structural,
            LanguageTag.Arabic,
            clock: clock);
        Assert.Equal(CurrencyIso.Sar, budget.Value.Currency);
        Assert.Equal(ExtractionPath.Structural, budget.Lineage.ExtractionPathKind);
        Assert.Equal(FieldKey.Budget, budget.Lineage.TypedFieldKey);
        Assert.Null(budget.Lineage.TypedFailureCode);
        Assert.Equal(FieldQualityStatus.Valid, budget.Lineage.QualityStatus);

        NormalizedField<CanonicalMoney> fallbackShape = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource,
            902,
            "150 - 300 USD",
            "999",
            "USD",
            "not-a-path",
            clock: clock);
        Assert.Equal(MoneyShape.Range, fallbackShape.Value.Shape);
        Assert.Equal(nameof(MoneyShape.Range), fallbackShape.Lineage.ExpectedShape);
        Assert.Equal(ExtractionPath.Unknown, fallbackShape.Lineage.ExtractionPathKind);
        Assert.Equal(FieldQualityStatus.Valid, fallbackShape.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> singleWordProposal = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, 903, "عرض واحد", null, ExtractionPath.Structural, LanguageTag.Arabic, clock);
        Assert.Equal(QuantityShape.Exact, singleWordProposal.Value.Shape);
        Assert.Equal(1m, singleWordProposal.Value.ExactValue);

        NormalizedField<CanonicalQuantity> dualWordProposal = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, 904, "عرضان", null, ExtractionPath.Structural, LanguageTag.Arabic, clock);
        Assert.Equal(QuantityShape.Exact, dualWordProposal.Value.Shape);
        Assert.Equal(2m, dualWordProposal.Value.ExactValue);

        NormalizedField<CanonicalDuration> hourlyDuration = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, 905, "24 ساعة", null, null, ExtractionPath.Inference, LanguageTag.Arabic, clock);
        Assert.Equal(DurationShape.ExactDays, hourlyDuration.Value.Shape);
        Assert.Equal(1, hourlyDuration.Value.MinDays);
        Assert.Equal(ExtractionPath.Inference, hourlyDuration.Lineage.ExtractionPathKind);
        Assert.Equal(FieldKey.Duration, hourlyDuration.Lineage.TypedFieldKey);
        Assert.Equal(FailureCode.DriftExtractionInference, hourlyDuration.Lineage.TypedFailureCode);

        NormalizedField<CanonicalQuantity> typedCompletion = CanonicalValueNormalizer.Default.NormalizeCompletionMetric(
            AlphaSource, 906, "85%", QuantityShape.Exact, ExtractionPath.JsonLd, LanguageTag.English, clock);
        Assert.Equal(85m, typedCompletion.Value.ExactValue);
        Assert.Equal(ExtractionPath.JsonLd, typedCompletion.Lineage.ExtractionPathKind);
        Assert.Equal(FieldQualityStatus.Valid, typedCompletion.Lineage.QualityStatus);
    }
}
