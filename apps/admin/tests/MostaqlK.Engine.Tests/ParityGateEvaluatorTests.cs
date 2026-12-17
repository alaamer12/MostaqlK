using MostaqlK.Core.Parity;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Coverage for <see cref="ParityGateEvaluator"/>: temporal Stable/Expansion/RegressionOrBlock
/// verdicts, Wilson-bound bands, sample guard, NULL-vs-zero unsupported semantics, fidelity
/// classes, and cross-platform ComparePlatforms diffs — plus schema-v1 JSON round-trips.
/// </summary>
public sealed class ParityGateEvaluatorTests
{
    private static readonly SourceId Mostaql = SourceId.From(PlainString.From("mostaql"));
    private static readonly SourceId Nafezly = SourceId.From(PlainString.From("nafezly"));

    private static readonly CapabilityId MarketPulse = CapabilityId.From(PlainString.From("marketPulse"));
    private static readonly CapabilityId AwardOutcomes = CapabilityId.From(PlainString.From("awardOutcomes"));
    private static readonly CapabilityId Attachments = CapabilityId.From(PlainString.From("attachments"));

    private static NonEmptyString Key(string value) => NonEmptyString.From(PlainString.From(value));

    private static CapabilityCoverage Cov(
        double coverage,
        int witness,
        CapabilityFidelity fidelity = CapabilityFidelity.Exact,
        bool sampleOk = true) =>
        new(
            UnitIntervalDouble.From(PlainDouble.From(coverage)),
            NonNegativeInt.From(PlainInt.From(witness)),
            fidelity,
            PlainBool.From(sampleOk));

    private static CapabilityCoverage Unsupported() =>
        Cov(0.0, 0, CapabilityFidelity.Unsupported, sampleOk: false);

    private static ParityPlatformSnapshot Platform(
        int projectCount,
        IReadOnlyDictionary<CapabilityId, CapabilityCoverage> capabilities,
        IReadOnlyDictionary<NonEmptyString, ParityTaxonomy>? taxonomies = null) =>
        new(
            new ParityPlatformMeta(
                NonNegativeInt.From(PlainInt.From(projectCount)),
                null,
                null,
                null),
            capabilities,
            taxonomies ?? new Dictionary<NonEmptyString, ParityTaxonomy>(),
            []);

    private static ParityBaselineDocument Baseline(
        IReadOnlyDictionary<SourceId, ParityPlatformSnapshot> platforms,
        int guardMin = 100) =>
        new(
            NonNegativeInt.From(PlainInt.From(1)),
            null,
            null,
            new ParitySampleGuard(NonNegativeInt.From(PlainInt.From(guardMin))),
            new ParityFidelityThresholds(
                UnitIntervalDouble.One,
                UnitIntervalDouble.From(PlainDouble.From(0.05))),
            [],
            new ParityNullSemantics(
                Key("UNSUPPORTED capabilities record NULL semantics, never zero"),
                null),
            platforms);

    private static TemporalParityRow RowFor(
        TemporalParityReport report,
        SourceId platform,
        CapabilityId capability) =>
        report.Rows.Single(r => r.Platform == platform && r.Capability == capability);

    private static IReadOnlyDictionary<CapabilityId, CapabilityCoverage> Caps(
        params (CapabilityId Id, CapabilityCoverage Coverage)[] entries) =>
        entries.ToDictionary(e => e.Id, e => e.Coverage);

    [Fact]
    public void Wilson_lower_bound_matches_known_values_and_edge_cases()
    {
        // p = 0 collapses to a zero lower bound; p = 1 stays strictly below 1 for finite n.
        Assert.Equal(0.0, ParityGateEvaluator.WilsonLowerBound(UnitIntervalDouble.Zero, NonNegativeInt.From(PlainInt.From(100))).Value, 10);

        UnitIntervalDouble full = ParityGateEvaluator.WilsonLowerBound(UnitIntervalDouble.One, NonNegativeInt.From(PlainInt.From(100)));
        Assert.True(full.Value < 1.0);
        Assert.True(full.Value > 0.9);

        // Degenerate sample size falls back to the raw coverage.
        UnitIntervalDouble coverage = UnitIntervalDouble.From(PlainDouble.From(0.42));
        Assert.Equal(coverage, ParityGateEvaluator.WilsonLowerBound(coverage, NonNegativeInt.Zero));

        // Larger samples tighten the bound toward the point estimate.
        UnitIntervalDouble wide = ParityGateEvaluator.WilsonLowerBound(coverage, NonNegativeInt.From(PlainInt.From(30)));
        UnitIntervalDouble tight = ParityGateEvaluator.WilsonLowerBound(coverage, NonNegativeInt.From(PlainInt.From(10000)));
        Assert.True(wide.Value < tight.Value);
        Assert.True(tight.Value <= coverage.Value);
    }

    [Fact]
    public void Stable_when_coverage_within_warn_band()
    {
        var baseline = Baseline(new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((MarketPulse, Cov(0.50, 150)))),
        });
        var snapshot = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((MarketPulse, Cov(0.51, 153)))),
        });

        TemporalParityRow row = RowFor(ParityGateEvaluator.EvaluateTemporal(baseline, snapshot), Mostaql, MarketPulse);

        Assert.Equal(TemporalParityStatus.Stable, row.Status);
        Assert.True(row.SampleSufficient.Value);
        Assert.False(row.CapabilityAdded.Value);
        Assert.False(row.CapabilityRemoved.Value);
        Assert.False(row.IsHardBlock.Value);
        Assert.NotNull(row.BaselineCoverageLowerBound);
        Assert.NotNull(row.SnapshotCoverageLowerBound);
    }

    [Fact]
    public void Expansion_when_coverage_improves_beyond_warn_band()
    {
        var baseline = Baseline(new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((AwardOutcomes, Cov(0.40, 120, CapabilityFidelity.PartialProxy)))),
        });
        var snapshot = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((AwardOutcomes, Cov(0.46, 138, CapabilityFidelity.PartialProxy)))),
        });

        TemporalParityRow row = RowFor(ParityGateEvaluator.EvaluateTemporal(baseline, snapshot), Mostaql, AwardOutcomes);

        Assert.Equal(TemporalParityStatus.Expansion, row.Status);
        Assert.False(row.IsHardBlock.Value);
        Assert.True(row.SnapshotCoverageLowerBound!.Value.Value > row.BaselineCoverageLowerBound!.Value.Value);
    }

    [Fact]
    public void RegressionOrBlock_warn_band_vs_hard_block_band()
    {
        // ~3% lower-bound drop: regression warn, not a hard block.
        var warnBaseline = Baseline(new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((MarketPulse, Cov(0.50, 150)))),
        });
        var warnSnapshot = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((MarketPulse, Cov(0.47, 141)))),
        });

        TemporalParityRow warn = RowFor(ParityGateEvaluator.EvaluateTemporal(warnBaseline, warnSnapshot), Mostaql, MarketPulse);
        Assert.Equal(TemporalParityStatus.RegressionOrBlock, warn.Status);
        Assert.False(warn.IsHardBlock.Value);

        // ~21% lower-bound drop: hard block.
        var hardBaseline = Baseline(new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((MarketPulse, Cov(0.90, 270)))),
        });
        var hardSnapshot = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((MarketPulse, Cov(0.70, 210)))),
        });

        TemporalParityRow hard = RowFor(ParityGateEvaluator.EvaluateTemporal(hardBaseline, hardSnapshot), Mostaql, MarketPulse);
        Assert.Equal(TemporalParityStatus.RegressionOrBlock, hard.Status);
        Assert.True(hard.IsHardBlock.Value);
    }

    [Fact]
    public void Unsupported_null_semantics_never_reads_coverage_as_zero()
    {
        // Both sides Unsupported: stored coverage numbers are ignored entirely — even a
        // fabricated non-zero coverage on the unsupported side cannot trigger a verdict.
        var baseline = Baseline(new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Nafezly] = Platform(93, Caps((Attachments, Cov(0.0, 0, CapabilityFidelity.Unsupported, sampleOk: false)))),
        });
        var snapshot = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Nafezly] = Platform(93, Caps((Attachments, Cov(0.0, 0, CapabilityFidelity.Unsupported, sampleOk: false)))),
        });

        TemporalParityRow row = RowFor(ParityGateEvaluator.EvaluateTemporal(baseline, snapshot), Nafezly, Attachments);
        Assert.Equal(TemporalParityStatus.Stable, row.Status);
        Assert.Null(row.BaselineCoverage);
        Assert.Null(row.SnapshotCoverage);

        // Unsupported -> supported is Expansion (new capability appeared), not a jump from zero.
        var appeared = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Nafezly] = Platform(93, Caps((Attachments, Cov(0.80, 74, CapabilityFidelity.Exact, sampleOk: false)))),
        });

        TemporalParityRow added = RowFor(ParityGateEvaluator.EvaluateTemporal(baseline, appeared), Nafezly, Attachments);
        Assert.Equal(TemporalParityStatus.Expansion, added.Status);
        Assert.True(added.CapabilityAdded.Value);
        Assert.False(added.SampleSufficient.Value); // n=93 < 100 — structural verdicts still judge
    }

    [Fact]
    public void Supported_to_unsupported_is_hard_regression_and_removed_flag()
    {
        var baseline = Baseline(new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((Attachments, Cov(0.24, 72, CapabilityFidelity.PartialProxy)))),
        });
        var snapshot = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((Attachments, Unsupported()))),
        });

        TemporalParityRow row = RowFor(ParityGateEvaluator.EvaluateTemporal(baseline, snapshot), Mostaql, Attachments);

        Assert.Equal(TemporalParityStatus.RegressionOrBlock, row.Status);
        Assert.True(row.CapabilityRemoved.Value);
        Assert.True(row.IsHardBlock.Value);
        Assert.Null(row.SnapshotCoverage);
    }

    [Fact]
    public void Drift_blocked_is_hard_regression()
    {
        var baseline = Baseline(new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((MarketPulse, Cov(1.0, 300)))),
        });
        var snapshot = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((MarketPulse, Cov(0.0, 0, CapabilityFidelity.DriftBlocked, sampleOk: false)))),
        });

        TemporalParityRow row = RowFor(ParityGateEvaluator.EvaluateTemporal(baseline, snapshot), Mostaql, MarketPulse);

        Assert.Equal(TemporalParityStatus.RegressionOrBlock, row.Status);
        Assert.True(row.IsHardBlock.Value);
    }

    [Fact]
    public void Sample_guard_suppresses_magnitude_judgment_but_not_structural()
    {
        // n=50 < guard 100: a catastrophic coverage drop must NOT raise an alarm.
        var baseline = Baseline(new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Nafezly] = Platform(200, Caps((MarketPulse, Cov(0.95, 190)))),
        });
        var snapshot = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Nafezly] = Platform(50, Caps((MarketPulse, Cov(0.10, 5)))),
        });

        TemporalParityRow row = RowFor(ParityGateEvaluator.EvaluateTemporal(baseline, snapshot), Nafezly, MarketPulse);
        Assert.Equal(TemporalParityStatus.Stable, row.Status);
        Assert.False(row.SampleSufficient.Value);
        Assert.Contains("insufficient-sample", row.Detail.Value);

        // ...but a brand-new capability on the thin sample is still Expansion.
        var addedSnapshot = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Nafezly] = Platform(50, Caps(
                (MarketPulse, Cov(0.10, 5)),
                (AwardOutcomes, Cov(0.90, 45, CapabilityFidelity.Exact, sampleOk: false)))),
        });

        TemporalParityRow added = RowFor(ParityGateEvaluator.EvaluateTemporal(baseline, addedSnapshot), Nafezly, AwardOutcomes);
        Assert.Equal(TemporalParityStatus.Expansion, added.Status);
        Assert.True(added.CapabilityAdded.Value);
    }

    [Fact]
    public void Fidelity_class_transitions_break_ties_within_stable_band()
    {
        // Same coverage, PartialProxy -> Exact: expansion via fidelity upgrade.
        var upgradeBaseline = Baseline(new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((SkillsProbe(), Cov(0.40, 120, CapabilityFidelity.PartialProxy)))),
        });
        var upgradeSnapshot = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((SkillsProbe(), Cov(0.40, 120, CapabilityFidelity.Exact)))),
        });

        TemporalParityRow upgraded = RowFor(ParityGateEvaluator.EvaluateTemporal(upgradeBaseline, upgradeSnapshot), Mostaql, SkillsProbe());
        Assert.Equal(TemporalParityStatus.Expansion, upgraded.Status);

        // Exact -> PartialProxy at identical coverage: warn-level regression, not hard.
        var downgradeBaseline = Baseline(new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((SkillsProbe(), Cov(0.40, 120, CapabilityFidelity.Exact)))),
        });
        var downgradeSnapshot = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((SkillsProbe(), Cov(0.40, 120, CapabilityFidelity.PartialProxy)))),
        });

        TemporalParityRow downgraded = RowFor(ParityGateEvaluator.EvaluateTemporal(downgradeBaseline, downgradeSnapshot), Mostaql, SkillsProbe());
        Assert.Equal(TemporalParityStatus.RegressionOrBlock, downgraded.Status);
        Assert.False(downgraded.IsHardBlock.Value);
    }

    private static CapabilityId SkillsProbe() => CapabilityId.From(PlainString.From("skills"));

    [Fact]
    public void Platform_appearing_or_disappearing_judges_supported_capabilities_only()
    {
        var baseline = Baseline(new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Mostaql] = Platform(300, Caps((MarketPulse, Cov(1.0, 300)), (Attachments, Unsupported()))),
        });
        var snapshot = new ParitySnapshotDocument(null, new Dictionary<SourceId, ParityPlatformSnapshot>
        {
            [Nafezly] = Platform(120, Caps((AwardOutcomes, Cov(0.99, 119, CapabilityFidelity.Exact, sampleOk: false)), (Attachments, Unsupported()))),
        });

        TemporalParityReport report = ParityGateEvaluator.EvaluateTemporal(baseline, snapshot);

        // mostaql vanished: supported cap regresses hard, unsupported cap stays null-stable.
        Assert.Equal(TemporalParityStatus.RegressionOrBlock,
            RowFor(report, Mostaql, MarketPulse).Status);
        Assert.True(RowFor(report, Mostaql, MarketPulse).IsHardBlock.Value);
        Assert.Equal(TemporalParityStatus.Stable, RowFor(report, Mostaql, Attachments).Status);

        // nafezly is new: supported cap expands, unsupported stays stable.
        Assert.Equal(TemporalParityStatus.Expansion, RowFor(report, Nafezly, AwardOutcomes).Status);
        Assert.True(RowFor(report, Nafezly, AwardOutcomes).CapabilityAdded.Value);
        Assert.Equal(TemporalParityStatus.Stable, RowFor(report, Nafezly, Attachments).Status);
    }

    [Fact]
    public void ComparePlatforms_diffs_capability_fidelity_and_taxonomy_values()
    {
        var mapA = new Dictionary<NonEmptyString, NonEmptyString>
        {
            [Key("Open")] = Key("open"),
            [Key("Closed")] = Key("closed"),
            [Key("Legacy")] = Key("closed"), // many-to-one: two raws -> closed
        };
        var mapB = new Dictionary<NonEmptyString, NonEmptyString>
        {
            [Key("Open")] = Key("open"),
            [Key("Closed")] = Key("done"), // divergent canonical target
        };

        var taxAgree = new Dictionary<NonEmptyString, ParityTaxonomy>
        {
            [Key("budget")] = new ParityTaxonomy(
                new Dictionary<NonEmptyString, NonEmptyString>(),
                [new ParityTaxonomySeries(Key("shapes"), new Dictionary<NonEmptyString, NonNegativeLong>
                {
                    [Key("exact")] = NonNegativeLong.From(PlainLong.From(120)),
                })],
                [],
                null,
                PlainBool.False,
                PlainBool.True,
                null,
                null),
        };

        var platformA = Platform(300, Caps(
            (MarketPulse, Cov(1.0, 300, CapabilityFidelity.Exact)),
            (Attachments, Cov(0.24, 72, CapabilityFidelity.PartialProxy))),
            new Dictionary<NonEmptyString, ParityTaxonomy>
            {
                [Key("project_status")] = new ParityTaxonomy(mapA, [], [], NonNegativeLong.From(PlainLong.From(181)), PlainBool.True, PlainBool.False, null, null),
                [Key("budget")] = taxAgree[Key("budget")],
            });

        var platformB = Platform(93, Caps(
            (MarketPulse, Cov(1.0, 93, CapabilityFidelity.PartialProxy)),
            (AwardOutcomes, Cov(0.99, 92, CapabilityFidelity.Exact, sampleOk: false))),
            new Dictionary<NonEmptyString, ParityTaxonomy>
            {
                [Key("project_status")] = new ParityTaxonomy(mapB, [], [], NonNegativeLong.Zero, PlainBool.False, PlainBool.False, null, null),
                [Key("budget")] = taxAgree[Key("budget")],
            });

        PlatformParityDiff diff = ParityGateEvaluator.ComparePlatforms(Mostaql, platformA, Nafezly, platformB);

        // Keys: marketPulse fidelity differs Exact vs PartialProxy (both supported -> no gap);
        // attachments only on A -> gap; awardOutcomes only on B -> gap.
        CapabilityFidelityDiff pulse = diff.CapabilityDiffs.Single(d => d.Capability == MarketPulse);
        Assert.Equal(CapabilityFidelity.Exact, pulse.FidelityA);
        Assert.Equal(CapabilityFidelity.PartialProxy, pulse.FidelityB);
        Assert.False(pulse.IsGap.Value);

        CapabilityFidelityDiff attachments = diff.CapabilityDiffs.Single(d => d.Capability == Attachments);
        Assert.True(attachments.IsGap.Value);
        Assert.Equal(CapabilityFidelity.Unsupported, attachments.FidelityB);

        CapabilityFidelityDiff awards = diff.CapabilityDiffs.Single(d => d.Capability == AwardOutcomes);
        Assert.True(awards.IsGap.Value);
        Assert.Equal(CapabilityFidelity.Unsupported, awards.FidelityA);

        // Values: project_status canonical maps disagree (Closed->closed vs Closed->done,
        // Legacy only on A) and A is lossy many-to-one.
        TaxonomyParityDiff status = diff.TaxonomyDiffs.Single(t => t.Taxonomy == Key("project_status"));
        Assert.False(status.CanonicalMapsAgree.Value);
        Assert.True(status.ManyToOneLossy.Value);
        Assert.True(status.DivergentTargets.Count >= 2);
        Assert.Contains(status.DivergentTargets, d => d.Value.Contains("Closed=>closed|done", StringComparison.Ordinal));

        // budget carries no canonical map -> proxy metric on both sides; maps trivially agree.
        TaxonomyParityDiff budget = diff.TaxonomyDiffs.Single(t => t.Taxonomy == Key("budget"));
        Assert.True(budget.InvolvesProxyMetric.Value);
        Assert.True(budget.CanonicalMapsAgree.Value);
        Assert.False(budget.ManyToOneLossy.Value);
    }

    [Fact]
    public void Baseline_json_deserializes_schema_v1_fixture()
    {
        string baselinePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "parity-baseline.json");
        if (!File.Exists(baselinePath))
        {
            baselinePath = Path.Combine(RepoRoot(), "apps", "admin", "tests", "MostaqlK.Engine.Tests", "Fixtures", "parity-baseline.json");
        }
        Assert.True(File.Exists(baselinePath), $"baseline fixture missing at {baselinePath}");

        Assert.True(ParityDocumentJson.TryDeserializeBaseline(
            PlainString.From(File.ReadAllText(baselinePath)),
            out ParityBaselineDocument? baseline));
        Assert.NotNull(baseline);

        Assert.Equal(1, baseline.SchemaVersion.Value);
        Assert.Equal(100, baseline.SampleGuard.MinProjectsPerPlatform.Value);
        Assert.Equal(3, baseline.Platforms.Count);
        Assert.True(baseline.Platforms.ContainsKey(Mostaql));
        Assert.True(baseline.Platforms.ContainsKey(Nafezly));

        // mostaql marketPulse: Exact, coverage 1.0, sample_ok true.
        CapabilityCoverage pulse = baseline.Platforms[Mostaql].Capabilities[MarketPulse];
        Assert.Equal(CapabilityFidelity.Exact, pulse.Fidelity);
        Assert.Equal(1.0, pulse.Coverage.Value, 10);
        Assert.True(pulse.SampleOk.Value);

        // nafezly attachments: Unsupported with NULL semantics (coverage must be ignored).
        CapabilityCoverage nafezlyAttachments = baseline.Platforms[Nafezly].Capabilities[Attachments];
        Assert.Equal(CapabilityFidelity.Unsupported, nafezlyAttachments.Fidelity);

        // upwork is not scraped locally: zero projects, every capability Unsupported,
        // sample guard unmet — the NULL-semantics platform.
        ParityPlatformSnapshot upwork = baseline.Platforms[SourceId.From(PlainString.From("upwork"))];
        Assert.Equal(0, upwork.Meta.ProjectCount.Value);
        Assert.All(upwork.Capabilities.Values, c =>
        {
            Assert.Equal(CapabilityFidelity.Unsupported, c.Fidelity);
            Assert.False(c.SampleOk.Value);
        });

        // project_status taxonomy: canonical map + lossy flag + null count round-trip.
        ParityTaxonomy status = baseline.Platforms[Mostaql].Taxonomies[Key("project_status")];
        Assert.True(status.Lossy.Value);
        Assert.NotNull(status.NullCount);
        Assert.True(status.NullCount.Value.Value > 0);
        // Real scraped raws are Arabic ("مفتوح") while legacy fixtures used English ("Open");
        // assert the canonical target rather than a specific raw spelling.
        Assert.Contains(status.CanonicalMap, pair => pair.Value == Key("open"));
        Assert.Contains(status.Series, s => s.Group == Key("raw_values"));

        // enrichment_status flat map round-trips through the synthetic "values" series.
        ParityTaxonomy enrichment = baseline.Platforms[Nafezly].Taxonomies[Key("enrichment_status")];
        ParityTaxonomySeries values = enrichment.Series.Single(s => string.Equals(s.Group.Value, "values", StringComparison.Ordinal));
        Assert.True(values.Counts[Key("Enriched")].Value > 0);

        // exclusive probes keep free-form fidelity text ("Unverified" is not an enum member).
        ExclusiveCapabilityProbe probe = baseline.Platforms[Nafezly].Exclusive.Single();
        Assert.Equal(Key("Unverified"), probe.Fidelity);

        // Snapshot serialization round-trips through TryDeserializeSnapshot.
        var snapshotDoc = new ParitySnapshotDocument(null, baseline.Platforms);
        PlainString json = ParityDocumentJson.SerializeSnapshot(snapshotDoc);
        Assert.True(ParityDocumentJson.TryDeserializeSnapshot(json, out ParitySnapshotDocument? roundTrip));
        Assert.NotNull(roundTrip);
        Assert.Equal(3, roundTrip.Platforms.Count);
        // mostaql awardOutcomes is Unsupported in the current baseline (fixtures excluded;
        // real bidder data is still accumulating via enrichment).
        Assert.Equal(CapabilityFidelity.Unsupported,
            roundTrip.Platforms[Mostaql].Capabilities[AwardOutcomes].Fidelity);
    }

    [Fact]
    public void Snapshot_against_committed_baseline_produces_expected_verdicts()
    {
        // The committed baseline vs. itself must be entirely Stable — a self-check that the
        // evaluator's bands do not false-positive on identical data.
        string baselinePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "parity-baseline.json");
        if (!File.Exists(baselinePath))
        {
            baselinePath = Path.Combine(RepoRoot(), "apps", "admin", "tests", "MostaqlK.Engine.Tests", "Fixtures", "parity-baseline.json");
        }
        Assert.True(ParityDocumentJson.TryDeserializeBaseline(
            PlainString.From(File.ReadAllText(baselinePath)),
            out ParityBaselineDocument? baseline));
        Assert.NotNull(baseline);

        var snapshot = new ParitySnapshotDocument(baseline.GeneratedAt, baseline.Platforms);
        TemporalParityReport report = ParityGateEvaluator.EvaluateTemporal(baseline, snapshot);

        Assert.NotEmpty(report.Rows);
        Assert.All(report.Rows, row => Assert.Equal(TemporalParityStatus.Stable, row.Status));
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
            && !File.Exists(Path.Combine(directory.FullName, "apps", "admin", "tests", "MostaqlK.Engine.Tests", "Fixtures", "parity-baseline.json")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException(
            $"parity-baseline.json not found above {AppContext.BaseDirectory}");
    }
}
