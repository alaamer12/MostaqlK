using MostaqlK.Core.Analysis;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class WinnabilityEngineTests
{
    private static readonly DateTimeOffset FixedUtc = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static UtcTimestamp At(double daysAgo) =>
        UtcTimestamp.From(UtcInstant.From(FixedUtc.AddDays(-daysAgo)));

    private static UtcTimestamp Now() => UtcTimestamp.From(UtcInstant.From(FixedUtc));

    private static FiniteDouble FD(double value) => FiniteDouble.From(PlainDouble.From(value));

    private static WinFactorData Factor(IReadOnlyList<FieldKey> fields, double weight, bool timeSensitive = false) =>
        new()
        {
            RequiredFields = fields,
            Weight = FD(weight),
            Invert = PlainBool.False,
            TimeSensitive = PlainBool.From(timeSensitive),
        };

    private static WinnableProject Project(params FieldKey[] present) =>
        new()
        {
            Measurements = present.ToDictionary(k => k, _ => FD(1.0)),
            CrawledAt = At(1),
        };

    [Fact]
    public void DecayFactor_is_one_for_present_or_future_data()
    {
        Assert.Equal(1.0, WinnabilityEngine.DecayFactor(At(0), Now()).Value, precision: 10);
        Assert.Equal(1.0, WinnabilityEngine.DecayFactor(At(-2), Now()).Value, precision: 10); // clock skew clamps
    }

    [Fact]
    public void DecayFactor_decreases_strictly_and_stays_bounded_away_from_zero()
    {
        double fresh = WinnabilityEngine.DecayFactor(At(1), Now()).Value;
        double week = WinnabilityEngine.DecayFactor(At(7), Now()).Value;
        double year = WinnabilityEngine.DecayFactor(At(365), Now()).Value;

        Assert.True(fresh > week);
        Assert.True(week > year);
        Assert.InRange(year, 0.0, 1.0);
        Assert.True(year > 0.0); // bounded away from zero per R4.11
        Assert.True(year < 0.5); // a year-old crawl keeps well under half weight
    }

    [Fact]
    public void Score_with_no_usable_factors_returns_null_score_not_fake_zero()
    {
        var table = new WinnabilityProfileTable(
        [
            new WinFactorEntry(FieldKey.Budget, Factor([FieldKey.Budget], 1.0)),
        ]);

        var result = WinnabilityEngine.Score(Project(), table, Now());

        Assert.Null(result.Score);
        Assert.Equal(0, result.ContributedCount.Value);
        Assert.Equal(1, result.TotalCount.Value);
        Assert.Equal(0.0, result.Coverage.Value, precision: 10);
    }

    [Fact]
    public void Score_renormalizes_weights_over_usable_factors_only()
    {
        var table = new WinnabilityProfileTable(
        [
            new WinFactorEntry(FieldKey.Budget, Factor([FieldKey.Budget], 0.25)),
            new WinFactorEntry(FieldKey.Duration, Factor([FieldKey.Duration], 0.75)),
            new WinFactorEntry(FieldKey.OwnerName, Factor([FieldKey.OwnerName], 1.0)), // absent -> renormalises away
        ]);

        // Only Budget present: it must take the FULL usable weight (1.0), not its raw 0.25.
        var result = WinnabilityEngine.Score(Project(FieldKey.Budget), table, Now());

        Assert.NotNull(result.Score);
        Assert.Equal(1, result.ContributedCount.Value);
        Assert.Equal(3, result.TotalCount.Value);
        Assert.Equal(1.0 / 3.0, result.Coverage.Value, precision: 10);

        var budget = Assert.Single(result.Factors, f => f.Key == FieldKey.Budget);
        Assert.True(budget.Contributed.Value);
        Assert.Equal(1.0, budget.NormalizedWeight.Value, precision: 10);

        var owner = Assert.Single(result.Factors, f => f.Key == FieldKey.OwnerName);
        Assert.False(owner.Contributed.Value);
    }

    [Fact]
    public void Score_applies_decay_multiplier_only_to_time_sensitive_factors()
    {
        var table = new WinnabilityProfileTable(
        [
            new WinFactorEntry(FieldKey.Budget, Factor([FieldKey.Budget], 1.0, timeSensitive: true)),
            new WinFactorEntry(FieldKey.Duration, Factor([FieldKey.Duration], 1.0, timeSensitive: false)),
        ]);

        var result = WinnabilityEngine.Score(Project(FieldKey.Budget, FieldKey.Duration), table, Now());

        var budget = Assert.Single(result.Factors, f => f.Key == FieldKey.Budget);
        var duration = Assert.Single(result.Factors, f => f.Key == FieldKey.Duration);

        Assert.True(budget.DecayApplied.Value);
        Assert.True(budget.DecayMultiplier.Value < 1.0); // crawled 1 day ago
        Assert.False(duration.DecayApplied.Value);
        Assert.Equal(1.0, duration.DecayMultiplier.Value, precision: 10);
    }

    [Fact]
    public void Score_always_carries_the_self_selection_caveat()
    {
        var table = new WinnabilityProfileTable([]);
        var result = WinnabilityEngine.Score(Project(), table, Now());

        Assert.NotEmpty(result.Caveats);
        Assert.Contains(result.Caveats, c => c.Value.Contains("biased upward", StringComparison.Ordinal));
    }

    [Fact]
    public void Score_rejects_null_arguments()
    {
        var table = new WinnabilityProfileTable([]);
        Assert.Throws<ArgumentNullException>(() => WinnabilityEngine.Score(null!, table, Now()));
        Assert.Throws<ArgumentNullException>(() => WinnabilityEngine.Score(Project(), null!, Now()));
    }
}
