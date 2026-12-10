using System.Globalization;
using System.Net;
using MostaqlK.Core;
using MostaqlK.Core.Business;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Shorthands;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class BugfreeTests
{
    public enum SampleMode
    {
        Alpha = 1,
        Beta = 2,
    }

    private sealed class StubTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    [InlineData("\t\r\n", true)]
    [InlineData("a", false)]
    [InlineData("  a  ", false)]
    public void Presence_is_blank_handles_null_empty_and_whitespace(string? input, bool expected)
    {
        Assert.Equal(expected, Presence.IsBlank(input));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("\t\n", null)]
    [InlineData("  value  ", "value")]
    [InlineData("clean", "clean")]
    public void Presence_null_if_blank_trims_non_blank_and_collapses_blank_to_null(string? input, string? expected)
    {
        Assert.Equal(expected, Presence.NullIfBlank(input));
    }

    [Fact]
    public void Placeholder_unknown_is_canonical_em_dash()
    {
        Assert.Equal("\u2014", Placeholder.Unknown);
    }

    [Fact]
    public void Canonical_timestamp_format_utc_normalizes_offset_and_uses_invariant_round_trip()
    {
        var local = new DateTimeOffset(2026, 6, 15, 14, 30, 45, TimeSpan.FromHours(2));
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-EG");
            string formatted = CanonicalTimestamp.FormatUtc(local);

            Assert.Equal("2026-06-15T12:30:45.0000000+00:00", formatted);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Canonical_timestamp_now_utc_iso_uses_injected_clock()
    {
        var clock = new StubTimeProvider(new DateTimeOffset(2026, 12, 7, 20, 15, 0, TimeSpan.FromHours(-5)));

        string iso = CanonicalTimestamp.NowUtcIso(clock);

        Assert.Equal("2026-12-08T01:15:00.0000000+00:00", iso);
    }

    [Fact]
    public void Canonical_timestamp_now_utc_iso_uses_system_clock_when_null()
    {
        string iso = CanonicalTimestamp.NowUtcIso();

        Assert.True(CanonicalTimestamp.TryParseUtc(iso, out DateTimeOffset parsed));
        Assert.Equal(TimeSpan.Zero, parsed.Offset);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-timestamp")]
    public void Canonical_timestamp_try_parse_utc_rejects_blank_and_malformed_inputs(string? raw)
    {
        bool ok = CanonicalTimestamp.TryParseUtc(raw, out DateTimeOffset utc);

        Assert.False(ok);
        Assert.Equal(default, utc);
    }

    [Fact]
    public void Canonical_timestamp_try_parse_utc_adjusts_offsets_and_assumes_utc_when_unspecified()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

            Assert.True(CanonicalTimestamp.TryParseUtc("2026-03-10T10:00:00+03:00", out DateTimeOffset withOffset));
            Assert.Equal(new DateTimeOffset(2026, 3, 10, 7, 0, 0, TimeSpan.Zero), withOffset);
            Assert.Equal(TimeSpan.Zero, withOffset.Offset);

            Assert.True(CanonicalTimestamp.TryParseUtc("2026-03-10T07:00:00", out DateTimeOffset withoutOffset));
            Assert.Equal(new DateTimeOffset(2026, 3, 10, 7, 0, 0, TimeSpan.Zero), withoutOffset);
            Assert.Equal(TimeSpan.Zero, withoutOffset.Offset);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Canonical_timestamp_parse_utc_or_default_is_total_over_bad_data()
    {
        var fallback = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

        Assert.Equal(fallback, CanonicalTimestamp.ParseUtcOrDefault(null, fallback));
        Assert.Equal(fallback, CanonicalTimestamp.ParseUtcOrDefault("   ", fallback));
        Assert.Equal(fallback, CanonicalTimestamp.ParseUtcOrDefault("garbage", fallback));
        Assert.Equal(
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
            CanonicalTimestamp.ParseUtcOrDefault("2026-01-02T03:04:05Z", fallback));
    }

    [Fact]
    public void Canonical_timestamp_format_utc_datetime_handles_utc_local_and_unspecified()
    {
        var utc = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc);
        var unspecified = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Unspecified);
        var local = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Local);

        Assert.Equal("2026-05-01T10:00:00.0000000Z", CanonicalTimestamp.FormatUtc(utc));
        Assert.Equal("2026-05-01T10:00:00.0000000Z", CanonicalTimestamp.FormatUtc(unspecified));
        Assert.Equal(local.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture), CanonicalTimestamp.FormatUtc(local));
    }

    [Fact]
    public void Canonical_timestamp_format_utc_or_null_handles_null_and_value()
    {
        Assert.Null(CanonicalTimestamp.FormatUtcOrNull(null));
        var value = new DateTimeOffset(2026, 6, 15, 14, 30, 0, TimeSpan.FromHours(2));
        Assert.Equal("2026-06-15T12:30:00.0000000+00:00", CanonicalTimestamp.FormatUtcOrNull(value));
    }

    [Fact]
    public void Canonical_timestamp_try_parse_roundtrip_and_exact_offset_handle_valid_and_invalid_inputs()
    {
        Assert.False(CanonicalTimestamp.TryParseRoundtripDateTime(null, out _));
        Assert.False(CanonicalTimestamp.TryParseRoundtripDateTime("   ", out _));
        Assert.True(CanonicalTimestamp.TryParseRoundtripDateTime("2026-01-02T03:04:05.0000000Z", out DateTime dt));
        Assert.Equal(DateTimeKind.Utc, dt.Kind);

        Assert.False(CanonicalTimestamp.TryParseExactOffset(null, out _));
        Assert.False(CanonicalTimestamp.TryParseExactOffset("continuation text", out _));
        Assert.True(CanonicalTimestamp.TryParseExactOffset("2026-01-02T03:04:05.0000000+02:00", out DateTimeOffset dto));
        Assert.Equal(TimeSpan.FromHours(2), dto.Offset);
    }

    [Fact]
    public void Canonical_enum_try_parse_rejects_blank_and_undefined_numeric_values()
    {
        Assert.False(CanonicalEnum.TryParse<SampleMode>(null, out _));
        Assert.False(CanonicalEnum.TryParse<SampleMode>("   ", out _));
        Assert.False(CanonicalEnum.TryParse<SampleMode>("999", out _));
        Assert.False(CanonicalEnum.TryParse<SampleMode>("alpha", out _, ignoreCase: false));
        Assert.True(CanonicalEnum.TryParse<SampleMode>("  alpha ", out SampleMode parsed));
        Assert.Equal(SampleMode.Alpha, parsed);
    }

    [Theory]
    [InlineData("Alpha", true, SampleMode.Alpha)]
    [InlineData("  alpha  ", true, SampleMode.Alpha)]
    [InlineData("1", true, SampleMode.Alpha)]
    [InlineData("alpha", false, SampleMode.Beta)]
    [InlineData(null, true, SampleMode.Beta)]
    [InlineData("", true, SampleMode.Beta)]
    [InlineData("   ", true, SampleMode.Beta)]
    [InlineData("unknown", true, SampleMode.Beta)]
    [InlineData("999", true, SampleMode.Beta)]
    [InlineData("-1", true, SampleMode.Beta)]
    public void Canonical_enum_try_parse_or_default_guards_undefined_numeric_and_bad_values(
        string? raw,
        bool ignoreCase,
        SampleMode expected)
    {
        SampleMode actual = CanonicalEnum.TryParseOrDefault(raw, SampleMode.Beta, ignoreCase);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Canonical_enum_parse_config_strict_parses_valid_and_fails_fast_with_setting_name()
    {
        Assert.Equal(SampleMode.Alpha, CanonicalEnum.ParseConfigStrict<SampleMode>("  alpha ", "FeedMode"));
        Assert.Equal(SampleMode.Beta, CanonicalEnum.ParseConfigStrict<SampleMode>("2", "FeedMode"));

        foreach (string? bad in new[] { null, "", "   ", "gamma", "999" })
        {
            ArgumentException ex = Assert.Throws<ArgumentException>(() =>
                CanonicalEnum.ParseConfigStrict<SampleMode>(bad, "FeedMode"));
            Assert.Contains("FeedMode", ex.Message, StringComparison.Ordinal);
            Assert.Equal("FeedMode", ex.ParamName);
        }
    }

    [Fact]
    public void Text_normalization_canonical_key_trims_and_lowercases_invariantly()
    {
        Assert.Equal(string.Empty, TextNormalization.CanonicalKey(null));
        Assert.Equal(string.Empty, TextNormalization.CanonicalKey(""));
        Assert.Equal(string.Empty, TextNormalization.CanonicalKey("   "));
        Assert.Equal("alpha_key", TextNormalization.CanonicalKey("  Alpha_Key  "));

        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Assert.Equal("iii", TextNormalization.CanonicalKey("III"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("غير محدد")]
    [InlineData("999999999999999999999999999999999999")]
    public void Decimal_range_parser_returns_null_for_blank_numberless_or_overflow_inputs(string? raw)
    {
        Assert.Null(DecimalRangeParser.TryParseRange(raw));
    }

    [Fact]
    public void Decimal_range_parser_handles_single_range_reversed_commas_arabic_and_locale()
    {
        Assert.Equal(new DecimalRange(250m, 250m), DecimalRangeParser.TryParseRange("$250.00"));
        Assert.Equal(new DecimalRange(250m, 500m), DecimalRangeParser.TryParseRange("$250.00 - $500.00"));
        Assert.Equal(new DecimalRange(250m, 500m), DecimalRangeParser.TryParseRange("500 - 250 $"));
        Assert.Equal(new DecimalRange(1250.50m, 2500.75m), DecimalRangeParser.TryParseRange("الميزانية $1,250.50 - $2,500.75"));
        Assert.Equal(new DecimalRange(100m, 250m), DecimalRangeParser.TryParseRange("١٠٠ - ٢٥٠ $"));
        Assert.Equal(new DecimalRange(100m, 300m), DecimalRangeParser.TryParseRange("$100 - $300 (avg 200)"));

        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal(new DecimalRange(1250.50m, 2500m), DecimalRangeParser.TryParseRange("1,250.50 - 2,500"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Canonical_entity_key_formats_project_and_owner_keys_consistently()
    {
        Assert.Equal("alpha:12345", CanonicalEntityKey.ProjectKey("  Alpha ", 12345));
        Assert.Equal("alpha:owner:67890", CanonicalEntityKey.OwnerKey("  ALPHA ", 67890));
        Assert.Equal(":1", CanonicalEntityKey.ProjectKey("   ", 1));
    }

    [Fact]
    public void Jitter_apply_respects_zero_bounds_and_rejects_negative_or_nan_config()
    {
        Assert.Equal(1000.0, Jitter.Apply(1000.0, 0.0, new Random(1)));

        var rng = new Random(42);
        double minSeen = double.MaxValue;
        double maxSeen = double.MinValue;
        for (int i = 0; i < 500; i++)
        {
            double sample = Jitter.Apply(100.0, 0.2, rng);
            Assert.InRange(sample, 80.0, 120.0);
            Assert.True(sample < 120.0);
            minSeen = Math.Min(minSeen, sample);
            maxSeen = Math.Max(maxSeen, sample);
        }

        Assert.True(maxSeen > minSeen);
        Assert.InRange(Jitter.Apply(50.0, 0.1), 45.0, 55.0);

        Assert.Throws<ArgumentOutOfRangeException>(() => Jitter.Apply(100.0, -0.01));
        Assert.Throws<ArgumentOutOfRangeException>(() => Jitter.Apply(100.0, double.NaN));
    }

    [Fact]
    public void Budget_band_profile_exposes_ordered_specs_and_resolves_by_midpoint()
    {
        Assert.Equal(
            [
                BudgetBandKey.Lt100,
                BudgetBandKey.Band100To499,
                BudgetBandKey.Band500To999,
                BudgetBandKey.Gte1000,
            ],
            BudgetBandProfile.Profiles.Select(p => p.BandKey).ToArray());
        Assert.All(BudgetBandProfile.Profiles, spec => Assert.NotEqual(default, spec.LabelKey));

        Assert.Null(BudgetBandProfile.ResolveBand(null));
        Assert.Equal(BudgetBandKey.Lt100, BudgetBandProfile.ResolveBand(new DecimalRange(0m, 0m)));
        Assert.Equal(BudgetBandKey.Lt100, BudgetBandProfile.ResolveBand(new DecimalRange(99.99m, 99.99m)));
        Assert.Equal(BudgetBandKey.Band100To499, BudgetBandProfile.ResolveBand(new DecimalRange(100m, 100m)));
        Assert.Equal(BudgetBandKey.Band100To499, BudgetBandProfile.ResolveBand(new DecimalRange(499.99m, 499.99m)));
        Assert.Equal(BudgetBandKey.Band500To999, BudgetBandProfile.ResolveBand(new DecimalRange(500m, 500m)));
        Assert.Equal(BudgetBandKey.Band500To999, BudgetBandProfile.ResolveBand(new DecimalRange(999.99m, 999.99m)));
        Assert.Equal(BudgetBandKey.Gte1000, BudgetBandProfile.ResolveBand(new DecimalRange(1000m, 1000m)));

        // Midpoint semantics: (50 + 200) / 2 = 125 -> 100_499; (50 + 149) / 2 = 99.5 -> lt_100.
        Assert.Equal(BudgetBandKey.Band100To499, BudgetBandProfile.ResolveBand(new DecimalRange(50m, 200m)));
        Assert.Equal(BudgetBandKey.Lt100, BudgetBandProfile.ResolveBand(new DecimalRange(50m, 149m)));
    }

    [Fact]
    public void Http_failure_policy_classifies_direct_status_nested_exception_and_not_found_code()
    {
        Assert.Equal(
            new HttpFailureOutcome(RateLimited: PlainBool.True, Missing: PlainBool.False),
            HttpFailurePolicy.Classify(new DomainError("HTTP-002", "rate", "rate", HttpStatusCode: 429)));

        Assert.Equal(
            new HttpFailureOutcome(RateLimited: PlainBool.True, Missing: PlainBool.False),
            HttpFailurePolicy.Classify(new DomainError("HTTP-002", "forbidden", "forbidden", HttpStatusCode: 403)));

        Assert.Equal(
            new HttpFailureOutcome(RateLimited: PlainBool.False, Missing: PlainBool.True),
            HttpFailurePolicy.Classify(new DomainError("HTTP-002", "not found", "not found", HttpStatusCode: 404)));

        Assert.Equal(
            new HttpFailureOutcome(RateLimited: PlainBool.False, Missing: PlainBool.True),
            HttpFailurePolicy.Classify(new DomainError("HTTP-002", "gone", "gone", HttpStatusCode: 410)));

        Assert.Equal(
            new HttpFailureOutcome(RateLimited: PlainBool.False, Missing: PlainBool.True),
            HttpFailurePolicy.Classify(new DomainError(HttpErrors.NotFoundCode, "missing", "missing", HttpStatusCode: null)));

        Assert.Equal(
            new HttpFailureOutcome(RateLimited: PlainBool.False, Missing: PlainBool.True),
            HttpFailurePolicy.Classify(HttpErrors.NotFound("https://example.invalid/item")));

        var nested429 = new InvalidOperationException(
            "outer",
            new HttpRequestException("too many", null, HttpStatusCode.TooManyRequests));
        Assert.Equal(
            new HttpFailureOutcome(RateLimited: PlainBool.True, Missing: PlainBool.False),
            HttpFailurePolicy.Classify(new DomainError("HTTP-001", "wrapped", "wrapped", Cause: nested429)));

        var nested410 = new HttpRequestException("gone", null, HttpStatusCode.Gone);
        Assert.Equal(
            new HttpFailureOutcome(RateLimited: PlainBool.False, Missing: PlainBool.True),
            HttpFailurePolicy.Classify(new DomainError("HTTP-001", "wrapped", "wrapped", Cause: nested410)));

        Assert.Equal(
            new HttpFailureOutcome(RateLimited: PlainBool.False, Missing: PlainBool.False),
            HttpFailurePolicy.Classify(HttpErrors.WafChallenge("https://example.invalid", 202, "site")));

        Assert.Equal(
            new HttpFailureOutcome(RateLimited: PlainBool.False, Missing: PlainBool.False),
            HttpFailurePolicy.Classify(new DomainError("HTTP-002", "server", "server", HttpStatusCode: 500)));

        Assert.Throws<ArgumentNullException>(() => HttpFailurePolicy.Classify(null!));
    }
}
