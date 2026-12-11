using System.Text.Json;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Parity;
using MostaqlK.Core.Primitives;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Coverage for <see cref="ParityMetricsObserver"/>: passive aggregation, daily JSONL emission,
/// flag gating, and never-throw channel behavior.
/// </summary>
public sealed class ParityMetricsObserverTests
{
    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now; // boundary: TimeProvider.GetUtcNow BCL signature

        public void SetUtcNow(DateTimeOffset now) => _now = now;
    }

    private static readonly SourceId AlphaSource = SourceId.From(PlainString.From("alpha"));
    private static readonly CapabilityId MarketPulse = CapabilityId.From(PlainString.From("marketPulse"));

    private static FieldLineage CreateLineage(FieldQualityStatus status, DateTimeOffset observedAtUtc) =>
        new(
            AlphaSource,
            SiteProjectId.From(PlainLong.From(100)),
            FieldKey.Budget,
            NonEmptyString.From(PlainString.From("Range")),
            NonEmptyString.From(PlainString.From("Range")),
            ExtractionPath.Inference,
            VersionTag.From(PlainString.From("v1")),
            status,
            null,
            null,
            null,
            UtcTimestamp.From(UtcInstant.From(observedAtUtc)));

    [Fact]
    public async Task Observer_aggregates_day_and_emits_jsonl_on_rollover()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-parity-test-" + Guid.NewGuid().ToString("N"));
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(now);

        try
        {
            await using var observer = new ParityMetricsObserver(
                FilePathBrand.From(PlainString.From(tempRoot)),
                clock: clock);

            Assert.True(observer.IsEnabled.Value);

            Assert.True(observer.TryRecordCapabilityCoverage(
                AlphaSource,
                MarketPulse,
                UnitIntervalDouble.From(PlainDouble.From(0.5)),
                NonNegativeInt.From(PlainInt.From(150)),
                NonNegativeInt.From(PlainInt.From(300)),
                CapabilityFidelity.PartialProxy).Value);
            Assert.True(observer.TryRecordFieldObservation(
                CreateLineage(FieldQualityStatus.Valid, now)).Value);
            Assert.True(observer.TryRecordFieldObservation(
                CreateLineage(FieldQualityStatus.InferredDrift, now)).Value);

            await observer.FlushAsync();

            // Roll into the next UTC day: the first event of the new day flushes day-1 aggregates.
            clock.SetUtcNow(now.AddDays(1));
            Assert.True(observer.TryRecordCapabilityCoverage(
                AlphaSource,
                MarketPulse,
                UnitIntervalDouble.One,
                NonNegativeInt.From(PlainInt.From(300)),
                NonNegativeInt.From(PlainInt.From(300)),
                CapabilityFidelity.Exact).Value);
            await observer.FlushAsync();

            string day1File = Path.Combine(tempRoot, "parity", "2026-12-08", "parity-metrics-001.jsonl");
            Assert.True(File.Exists(day1File), $"expected daily metrics file at {day1File}");

            string[] lines = File.ReadAllLines(day1File);
            Assert.Single(lines);

            using JsonDocument doc = JsonDocument.Parse(lines[0]);
            Assert.Equal("alpha", doc.RootElement.GetProperty("platform").GetString());
            Assert.Equal("2026-12-08T00:00:00.0000000+00:00",
                doc.RootElement.GetProperty("day_start_utc").GetString());

            JsonElement caps = doc.RootElement.GetProperty("capabilities");
            JsonElement pulse = caps.GetProperty("marketpulse");
            Assert.Equal("PartialProxy", pulse.GetProperty("fidelity").GetString());
            Assert.Equal(0.5, pulse.GetProperty("coverage").GetDouble(), 10);
            Assert.True(pulse.GetProperty("sample_ok").GetBoolean());

            JsonElement fieldQuality = doc.RootElement.GetProperty("field_quality");
            JsonElement budget = fieldQuality.GetProperty("budget");
            Assert.Equal(2, budget.GetProperty("total").GetInt64());
            Assert.Equal(1, budget.GetProperty("valid").GetInt64());
            Assert.Equal(1, budget.GetProperty("inferred_drift").GetInt64());
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Observer_disabled_by_feature_flag_records_nothing()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-parity-test-" + Guid.NewGuid().ToString("N"));
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        var flags = new FeatureFlagEvaluator(
            FeatureSurface.AdminWeb,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [FeatureFlags.CoreParityMetrics] = PlainBool.False,
            });

        try
        {
            await using var observer = new ParityMetricsObserver(
                FilePathBrand.From(PlainString.From(tempRoot)),
                clock: clock,
                featureFlags: flags);

            Assert.False(observer.IsEnabled.Value);
            Assert.False(observer.TryRecordCapabilityCoverage(
                AlphaSource,
                MarketPulse,
                UnitIntervalDouble.One,
                NonNegativeInt.From(PlainInt.From(1)),
                NonNegativeInt.From(PlainInt.From(1)),
                CapabilityFidelity.Exact).Value);
            Assert.False(observer.TryRecordFieldObservation(
                CreateLineage(FieldQualityStatus.Valid, clock.GetUtcNow())).Value);

            await observer.FlushAsync();
            await observer.DisposeAsync();

            Assert.Equal(0L, observer.EmittedRecordCount.Value);
            Assert.False(Directory.Exists(Path.Combine(tempRoot, "parity", "2026-12-08")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
