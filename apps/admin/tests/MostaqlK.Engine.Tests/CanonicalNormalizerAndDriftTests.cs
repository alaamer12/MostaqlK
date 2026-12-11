using MostaqlK.Core.Canonical;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class CanonicalNormalizerAndDriftTests
{
    private sealed class StubTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now; // boundary: TimeProvider.GetUtcNow BCL signature
    }

    private static readonly SourceId AlphaSource = SourceId.From(PlainString.From("alpha"));
    private static readonly DateTimeOffset FixedUtc = new(2026, 12, 8, 15, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Sanitize_snippet_strips_control_chars_trims_and_truncates()
    {
        Assert.Null(FieldLineage.SanitizeSnippet(null));
        Assert.Null(FieldLineage.SanitizeSnippet(PlainString.From("  \r\n\t  ")));

        PlainString? cleaned = FieldLineage.SanitizeSnippet(PlainString.From("  50\r\n\tUSD  "));
        Assert.NotNull(cleaned);
        Assert.DoesNotContain('\r', cleaned.Value.Value);
        Assert.DoesNotContain('\n', cleaned.Value.Value);
        Assert.DoesNotContain('\t', cleaned.Value.Value);
        Assert.StartsWith("50", cleaned.Value.Value, StringComparison.Ordinal);
        Assert.EndsWith("USD", cleaned.Value.Value, StringComparison.Ordinal);

        string longInput = new('a', 150);
        PlainString? truncated = FieldLineage.SanitizeSnippet(PlainString.From(longInput), PositiveInt.From(PlainInt.From(40)));
        Assert.NotNull(truncated);
        Assert.Equal(40, truncated.Value.Value.Length);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FieldLineage.SanitizeSnippet(PlainString.From("abc"), PositiveInt.From(PlainInt.From(0))));
    }

    [Theory]
    [InlineData(FieldQualityStatus.Valid, false)]
    [InlineData(FieldQualityStatus.Absent, false)]
    [InlineData(FieldQualityStatus.InferredDrift, true)]
    [InlineData(FieldQualityStatus.Unrecoverable, true)]
    public void Requires_drift_log_matches_quality_status(FieldQualityStatus status, bool expected) // boundary: xUnit InlineData supplies raw literals
    {
        var lineage = new FieldLineage(
            AlphaSource,
            SiteProjectId.From(PlainLong.From(101)),
            FieldKey.Budget,
            NonEmptyString.From(PlainString.From("Range")),
            NonEmptyString.From(PlainString.From("Range")),
            ExtractionPath.Structural,
            VersionTag.From(PlainString.From("v1")),
            status,
            null,
            null,
            null,
            UtcTimestamp.From(UtcInstant.From(FixedUtc)));

        Assert.Equal(expected, lineage.RequiresDriftLog.Value);
    }

    [Fact]
    public void Normalize_budget_handles_absent_input()
    {
        var clock = new StubTimeProvider(FixedUtc);
        NormalizedField<CanonicalMoney> result = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource,
            SiteProjectId.From(PlainLong.From(42)),
            PlainString.From("   \t "),
            MoneyShape.Range,
            CurrencyIso.Usd,
            ExtractionPath.Structural,
            clock: clock);

        Assert.Equal(MoneyShape.Unset, result.Value.Shape);
        Assert.Null(result.Value.MinAmount);
        Assert.Null(result.Value.MaxAmount);
        Assert.Null(result.Value.Midpoint);
        Assert.Null(result.Value.Currency);
        Assert.Equal(BillingUnit.Unknown, result.Value.Unit);
        Assert.Equal(FieldQualityStatus.Absent, result.Lineage.QualityStatus);
        Assert.False(result.Lineage.RequiresDriftLog.Value);
        Assert.Equal(FixedUtc, result.Lineage.ObservedAtUtc.Primitive.Value);
    }

    [Theory]
    [InlineData("$250", "SAR", MoneyShape.Exact, 250, 250, 250, "USD", BillingUnit.Fixed)]
    [InlineData("100 - 250 ر.س", "USD", MoneyShape.Range, 100, 250, 175, "SAR", BillingUnit.Fixed)]
    [InlineData("١٠٠ - ٢٠٠ ج.م", "USD", MoneyShape.Range, 100, 200, 150, "EGP", BillingUnit.Fixed)]
    [InlineData("€500 - €1,000", "USD", MoneyShape.Range, 500, 1000, 750, "EUR", BillingUnit.Fixed)]
    [InlineData("150 - 350", "SAR", MoneyShape.Range, 150, 350, 250, "SAR", BillingUnit.Fixed)]
    public void Normalize_budget_parses_currencies_and_ranges( // boundary: xUnit MemberData supplies raw literals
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
            SiteProjectId.From(PlainLong.From(77)),
            PlainString.From(raw),
            expectedShape,
            CurrencyIso.From(PlainString.From(defaultCurrency)),
            ExtractionPath.Structural,
            clock: new StubTimeProvider(FixedUtc));

        Assert.Equal(expectedShape, result.Value.Shape);
        Assert.Equal(min, result.Value.MinAmount?.Value);
        Assert.Equal(max, result.Value.MaxAmount?.Value);
        Assert.Equal(midpoint, result.Value.Midpoint?.Value);
        Assert.Equal(expectedCurrency, result.Value.Currency?.ToString());
        Assert.Equal(expectedUnit, result.Value.Unit);
        Assert.Equal(FieldQualityStatus.Valid, result.Lineage.QualityStatus);
        Assert.False(result.Lineage.RequiresDriftLog.Value);
    }

    [Fact]
    public void Normalize_budget_detects_hourly_and_recurring_billing_units()
    {
        NormalizedField<CanonicalMoney> hourly = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, SiteProjectId.From(PlainLong.From(1)), PlainString.From("$15 - $30 /hr"), MoneyShape.HourlyRange, CurrencyIso.Usd, ExtractionPath.Structural);

        Assert.Equal(MoneyShape.HourlyRange, hourly.Value.Shape);
        Assert.Equal(BillingUnit.Hourly, hourly.Value.Unit);
        Assert.Equal(22.5m, hourly.Value.Midpoint?.Value);
        Assert.Equal(FieldQualityStatus.Valid, hourly.Lineage.QualityStatus);

        NormalizedField<CanonicalMoney> arabicHourly = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, SiteProjectId.From(PlainLong.From(2)), PlainString.From("50 - 100 ريال بالساعة"), MoneyShape.Range, CurrencyIso.Usd, ExtractionPath.Structural);

        Assert.Equal(MoneyShape.HourlyRange, arabicHourly.Value.Shape);
        Assert.Equal(BillingUnit.Hourly, arabicHourly.Value.Unit);
        Assert.Equal("SAR", arabicHourly.Value.Currency?.ToString());
        Assert.Equal(FieldQualityStatus.InferredDrift, arabicHourly.Lineage.QualityStatus);
        Assert.Equal("DRIFT_SHAPE_CHANGED", arabicHourly.Lineage.TypedFailureCode?.ToString());

        NormalizedField<CanonicalMoney> recurring = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, SiteProjectId.From(PlainLong.From(3)), PlainString.From("500 USD"), MoneyShape.Exact, CurrencyIso.Usd, ExtractionPath.Structural, renewalPeriod: PlainString.From("شهري"));

        Assert.Equal(MoneyShape.Exact, recurring.Value.Shape);
        Assert.Equal(BillingUnit.Recurring, recurring.Value.Unit);
        Assert.Equal(FieldQualityStatus.Valid, recurring.Lineage.QualityStatus);
    }

    [Fact]
    public void Normalize_budget_marks_drift_when_shape_changes_or_inference_recovers()
    {
        NormalizedField<CanonicalMoney> shapeDrift = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, SiteProjectId.From(PlainLong.From(10)), PlainString.From("$500"), MoneyShape.Range, CurrencyIso.Usd, ExtractionPath.Structural);

        Assert.Equal(MoneyShape.Exact, shapeDrift.Value.Shape);
        Assert.Equal(500m, shapeDrift.Value.Midpoint?.Value);
        Assert.Equal(FieldQualityStatus.InferredDrift, shapeDrift.Lineage.QualityStatus);
        Assert.Equal("DRIFT_SHAPE_CHANGED", shapeDrift.Lineage.TypedFailureCode?.ToString());
        Assert.True(shapeDrift.Lineage.RequiresDriftLog.Value);

        NormalizedField<CanonicalMoney> inferenceDrift = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, SiteProjectId.From(PlainLong.From(11)), PlainString.From("$100 - $200"), MoneyShape.Range, CurrencyIso.Usd, ExtractionPath.Inference);

        Assert.Equal(MoneyShape.Range, inferenceDrift.Value.Shape);
        Assert.Equal(FieldQualityStatus.InferredDrift, inferenceDrift.Lineage.QualityStatus);
        Assert.Equal("DRIFT_EXTRACTION_INFERENCE", inferenceDrift.Lineage.TypedFailureCode?.ToString());
        Assert.True(inferenceDrift.Lineage.RequiresDriftLog.Value);
    }

    [Theory]
    [InlineData("غير محدد", MoneyShape.Qualitative, FieldQualityStatus.Valid)]
    [InlineData("Negotiable", MoneyShape.Range, FieldQualityStatus.InferredDrift)]
    [InlineData("TBD", MoneyShape.Range, FieldQualityStatus.InferredDrift)]
    [InlineData("حسب الاتفاق", MoneyShape.Range, FieldQualityStatus.InferredDrift)]
    public void Normalize_budget_handles_qualitative_phrases_without_numeric_loss( // boundary: xUnit MemberData supplies raw literals
        string raw,
        MoneyShape expectedShape,
        FieldQualityStatus expectedStatus)
    {
        NormalizedField<CanonicalMoney> result = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, SiteProjectId.From(PlainLong.From(20)), PlainString.From(raw), expectedShape, CurrencyIso.Usd, ExtractionPath.Structural);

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
    public void Normalize_budget_marks_only_field_unrecoverable_on_malformed_or_contradictory_input( // boundary: xUnit MemberData supplies raw literals
        string raw,
        string expectedFailureCode)
    {
        NormalizedField<CanonicalMoney> result = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource, SiteProjectId.From(PlainLong.From(30)), PlainString.From(raw), MoneyShape.Range, CurrencyIso.Usd, ExtractionPath.Structural);

        Assert.Equal(MoneyShape.Unset, result.Value.Shape);
        Assert.Null(result.Value.MinAmount);
        Assert.Null(result.Value.MaxAmount);
        Assert.Null(result.Value.Midpoint);
        Assert.Equal(FieldQualityStatus.Unrecoverable, result.Lineage.QualityStatus);
        Assert.Equal(expectedFailureCode, result.Lineage.TypedFailureCode?.ToString());
        Assert.True(result.Lineage.RequiresDriftLog.Value);
    }

    [Fact]
    public void Normalize_proposal_count_handles_exact_coarse_range_qualitative_and_unrecoverable()
    {
        NormalizedField<CanonicalQuantity> exact = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, SiteProjectId.From(PlainLong.From(1)), PlainString.From("7 عروض"), NonNegativeInt.From(PlainInt.From(7)), ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Exact, exact.Value.Shape);
        Assert.Equal(7m, exact.Value.ExactValue?.Value);
        Assert.Equal(FieldQualityStatus.Valid, exact.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> zeroExact = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, SiteProjectId.From(PlainLong.From(2)), PlainString.From("أضف أول عرض"), NonNegativeInt.From(PlainInt.From(0)), ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Exact, zeroExact.Value.Shape);
        Assert.Equal(0m, zeroExact.Value.ExactValue?.Value);
        Assert.Equal(FieldQualityStatus.Valid, zeroExact.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> zeroQualitative = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, SiteProjectId.From(PlainLong.From(3)), PlainString.From("أضف أول عرض"), null, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.QualitativeBand, zeroQualitative.Value.Shape);
        Assert.Equal(FieldQualityStatus.InferredDrift, zeroQualitative.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> coarse = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, SiteProjectId.From(PlainLong.From(4)), PlainString.From("١٠ - ٢٠ عرض"), null, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.CoarseRange, coarse.Value.Shape);
        Assert.Equal(10m, coarse.Value.RangeMin?.Value);
        Assert.Equal(20m, coarse.Value.RangeMax?.Value);
        Assert.Equal(FieldQualityStatus.InferredDrift, coarse.Lineage.QualityStatus);
        Assert.Equal("DRIFT_SHAPE_CHANGED", coarse.Lineage.TypedFailureCode?.ToString());

        NormalizedField<CanonicalQuantity> openRange = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, SiteProjectId.From(PlainLong.From(5)), PlainString.From("10+"), null, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.CoarseRange, openRange.Value.Shape);
        Assert.Equal(10m, openRange.Value.RangeMin?.Value);
        Assert.Null(openRange.Value.RangeMax);
        Assert.Equal(FieldQualityStatus.InferredDrift, openRange.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> unrecoverable = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, SiteProjectId.From(PlainLong.From(6)), PlainString.From("???"), null, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Unset, unrecoverable.Value.Shape);
        Assert.Equal(FieldQualityStatus.Unrecoverable, unrecoverable.Lineage.QualityStatus);
    }

    [Fact]
    public void Normalize_duration_handles_exact_ranges_recurring_and_unrecoverable()
    {
        NormalizedField<CanonicalDuration> exact = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, SiteProjectId.From(PlainLong.From(1)), PlainString.From("14 يوم"), DurationDays.From(PlainInt.From(14)), null, ExtractionPath.Structural);
        Assert.Equal(DurationShape.ExactDays, exact.Value.Shape);
        Assert.Equal(14, exact.Value.MinDays?.Primitive.Value);
        Assert.Equal(14, exact.Value.MaxDays?.Primitive.Value);
        Assert.Equal(FieldQualityStatus.Valid, exact.Lineage.QualityStatus);

        NormalizedField<CanonicalDuration> range = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, SiteProjectId.From(PlainLong.From(2)), PlainString.From("2 - 4 أسابيع"), null, null, ExtractionPath.Structural);
        Assert.Equal(DurationShape.RangeDays, range.Value.Shape);
        Assert.Equal(14, range.Value.MinDays?.Primitive.Value);
        Assert.Equal(28, range.Value.MaxDays?.Primitive.Value);
        Assert.Equal(FieldQualityStatus.InferredDrift, range.Lineage.QualityStatus);

        NormalizedField<CanonicalDuration> recurring = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, SiteProjectId.From(PlainLong.From(3)), null, null, PlainString.From("شهري"), ExtractionPath.Structural);
        Assert.Equal(DurationShape.RecurringPeriod, recurring.Value.Shape);
        Assert.Equal("شهري", recurring.Value.PeriodLabel?.Value);
        Assert.Equal(FieldQualityStatus.Valid, recurring.Lineage.QualityStatus);

        NormalizedField<CanonicalDuration> driftedRecurring = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, SiteProjectId.From(PlainLong.From(4)), PlainString.From("متجدد"), null, null, ExtractionPath.Structural);
        Assert.Equal(DurationShape.RecurringPeriod, driftedRecurring.Value.Shape);
        Assert.Equal(FieldQualityStatus.InferredDrift, driftedRecurring.Lineage.QualityStatus);

        NormalizedField<CanonicalDuration> absent = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, SiteProjectId.From(PlainLong.From(5)), null, null, null, ExtractionPath.Structural);
        Assert.Equal(DurationShape.Unset, absent.Value.Shape);
        Assert.Equal(FieldQualityStatus.Absent, absent.Lineage.QualityStatus);

        NormalizedField<CanonicalDuration> bad = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, SiteProjectId.From(PlainLong.From(6)), PlainString.From("not a duration"), null, null, ExtractionPath.Structural);
        Assert.Equal(DurationShape.Unset, bad.Value.Shape);
        Assert.Equal(FieldQualityStatus.Unrecoverable, bad.Lineage.QualityStatus);
    }

    [Fact]
    public void Normalize_completion_metric_handles_percentages_qualitative_bands_and_drift()
    {
        NormalizedField<CanonicalQuantity> exact = CanonicalValueNormalizer.Default.NormalizeCompletionMetric(
            AlphaSource, SiteProjectId.From(PlainLong.From(1)), PlainString.From("88%"), QuantityShape.Exact, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Exact, exact.Value.Shape);
        Assert.Equal(88m, exact.Value.ExactValue?.Value);
        Assert.Equal(FieldQualityStatus.Valid, exact.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> driftedPct = CanonicalValueNormalizer.Default.NormalizeCompletionMetric(
            AlphaSource, SiteProjectId.From(PlainLong.From(2)), PlainString.From("٩٢%"), QuantityShape.QualitativeBand, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Exact, driftedPct.Value.Shape);
        Assert.Equal(92m, driftedPct.Value.ExactValue?.Value);
        Assert.Equal(FieldQualityStatus.InferredDrift, driftedPct.Lineage.QualityStatus);
        Assert.Equal("DRIFT_SHAPE_CHANGED", driftedPct.Lineage.TypedFailureCode?.ToString());

        NormalizedField<CanonicalQuantity> band = CanonicalValueNormalizer.Default.NormalizeCompletionMetric(
            AlphaSource, SiteProjectId.From(PlainLong.From(3)), PlainString.From("جيد جداً"), QuantityShape.QualitativeBand, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.QualitativeBand, band.Value.Shape);
        Assert.Equal("جيد جداً", band.Value.BandLabel?.Value);
        Assert.Equal(FieldQualityStatus.Valid, band.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> placeholder = CanonicalValueNormalizer.Default.NormalizeCompletionMetric(
            AlphaSource, SiteProjectId.From(PlainLong.From(4)), PlainString.From("لم يحسب بعد"), QuantityShape.Exact, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Unset, placeholder.Value.Shape);
        Assert.Equal(FieldQualityStatus.Absent, placeholder.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> invalidPct = CanonicalValueNormalizer.Default.NormalizeCompletionMetric(
            AlphaSource, SiteProjectId.From(PlainLong.From(5)), PlainString.From("150%"), QuantityShape.Exact, ExtractionPath.Structural);
        Assert.Equal(QuantityShape.Unset, invalidPct.Value.Shape);
        Assert.Equal(FieldQualityStatus.Unrecoverable, invalidPct.Lineage.QualityStatus);
    }

    [Fact]
    public void Typed_canonical_overloads_and_lineage_brands_roundtrip_cleanly()
    {
        var clock = new StubTimeProvider(FixedUtc);

        var typedMoney = new CanonicalMoney(
            MoneyShape.Range,
            NonNegativeDecimal.From(PlainDecimal.From(100m)),
            NonNegativeDecimal.From(PlainDecimal.From(250m)),
            NonNegativeDecimal.From(PlainDecimal.From(175m)),
            CurrencyIso.Sar,
            BillingUnit.Fixed,
            NonEmptyString.From(PlainString.From("100 - 250 ر.س")));
        Assert.Equal("SAR", typedMoney.Currency?.ToString());
        Assert.Equal(CurrencyIso.Sar, typedMoney.Currency);

        var unsetMoney = new CanonicalMoney(MoneyShape.Unset, null, null, null, null, BillingUnit.Unknown, null);
        Assert.Null(unsetMoney.Currency);

        NormalizedField<CanonicalMoney> budget = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource,
            SiteProjectId.From(PlainLong.From(901)),
            PlainString.From("100 - 250 ر.س"),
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

        NormalizedField<CanonicalMoney> unknownPath = CanonicalValueNormalizer.Default.NormalizeBudget(
            AlphaSource,
            SiteProjectId.From(PlainLong.From(902)),
            PlainString.From("150 - 300 USD"),
            MoneyShape.Range,
            CurrencyIso.Usd,
            ExtractionPathExtensions.ParseOrUnknown(PlainString.From("not-a-path")),
            clock: clock);
        Assert.Equal(MoneyShape.Range, unknownPath.Value.Shape);
        Assert.Equal(nameof(MoneyShape.Range), unknownPath.Lineage.ExpectedShape.Value);
        Assert.Equal(ExtractionPath.Unknown, unknownPath.Lineage.ExtractionPathKind);
        Assert.Equal(FieldQualityStatus.Valid, unknownPath.Lineage.QualityStatus);

        NormalizedField<CanonicalQuantity> singleWordProposal = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, SiteProjectId.From(PlainLong.From(903)), PlainString.From("عرض واحد"), null, ExtractionPath.Structural, LanguageTag.Arabic, clock);
        Assert.Equal(QuantityShape.Exact, singleWordProposal.Value.Shape);
        Assert.Equal(1m, singleWordProposal.Value.ExactValue?.Value);

        NormalizedField<CanonicalQuantity> dualWordProposal = CanonicalValueNormalizer.Default.NormalizeProposalCount(
            AlphaSource, SiteProjectId.From(PlainLong.From(904)), PlainString.From("عرضان"), null, ExtractionPath.Structural, LanguageTag.Arabic, clock);
        Assert.Equal(QuantityShape.Exact, dualWordProposal.Value.Shape);
        Assert.Equal(2m, dualWordProposal.Value.ExactValue?.Value);

        NormalizedField<CanonicalDuration> hourlyDuration = CanonicalValueNormalizer.Default.NormalizeDuration(
            AlphaSource, SiteProjectId.From(PlainLong.From(905)), PlainString.From("24 ساعة"), null, null, ExtractionPath.Inference, LanguageTag.Arabic, clock);
        Assert.Equal(DurationShape.ExactDays, hourlyDuration.Value.Shape);
        Assert.Equal(1, hourlyDuration.Value.MinDays?.Primitive.Value);
        Assert.Equal(ExtractionPath.Inference, hourlyDuration.Lineage.ExtractionPathKind);
        Assert.Equal(FieldKey.Duration, hourlyDuration.Lineage.TypedFieldKey);
        Assert.Equal(FailureCode.DriftExtractionInference, hourlyDuration.Lineage.TypedFailureCode);

        NormalizedField<CanonicalQuantity> typedCompletion = CanonicalValueNormalizer.Default.NormalizeCompletionMetric(
            AlphaSource, SiteProjectId.From(PlainLong.From(906)), PlainString.From("85%"), QuantityShape.Exact, ExtractionPath.JsonLd, LanguageTag.English, clock);
        Assert.Equal(85m, typedCompletion.Value.ExactValue?.Value);
        Assert.Equal(ExtractionPath.JsonLd, typedCompletion.Lineage.ExtractionPathKind);
        Assert.Equal(FieldQualityStatus.Valid, typedCompletion.Lineage.QualityStatus);
    }
}
