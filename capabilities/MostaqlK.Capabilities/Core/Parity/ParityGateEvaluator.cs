using System.Globalization;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Parity;

/// <summary>
/// Per-(platform, capability) temporal verdict row emitted by
/// <see cref="ParityGateEvaluator.EvaluateTemporal"/>.
/// </summary>
/// <param name="Platform">Platform the row judges.</param>
/// <param name="Capability">Capability key (normalized <see cref="CapabilityId"/>).</param>
/// <param name="Status">Temporal verdict.</param>
/// <param name="BaselineCoverage">Baseline coverage ratio, or <see langword="null"/> when the
/// capability was unsupported/absent on the baseline side (NULL semantics).</param>
/// <param name="SnapshotCoverage">Snapshot coverage ratio, or <see langword="null"/> when the
/// capability was unsupported/absent on the snapshot side (NULL semantics).</param>
/// <param name="BaselineWitnessCount">Baseline witness count when present.</param>
/// <param name="SnapshotWitnessCount">Snapshot witness count when present.</param>
/// <param name="SampleSufficient">Whether the snapshot platform met the baseline sample guard;
/// <see langword="false"/> suppresses every non-structural (magnitude/fidelity) judgment.</param>
/// <param name="CapabilityAdded">Baseline side was unsupported/absent, snapshot side supports it.</param>
/// <param name="CapabilityRemoved">Baseline side supported it, snapshot side is unsupported/absent.</param>
/// <param name="IsHardBlock">Regression caused by a hard condition: coverage drop beyond the
/// 8% block band, capability removal, platform disappearance, or drift block.</param>
/// <param name="BaselineCoverageLowerBound">Wilson 95% lower bound of baseline coverage.</param>
/// <param name="SnapshotCoverageLowerBound">Wilson 95% lower bound of snapshot coverage.</param>
/// <param name="Detail">Machine-greppable English explanation of the verdict.</param>
public sealed record TemporalParityRow(
    SourceId Platform,
    CapabilityId Capability,
    TemporalParityStatus Status,
    UnitIntervalDouble? BaselineCoverage,
    UnitIntervalDouble? SnapshotCoverage,
    NonNegativeInt? BaselineWitnessCount,
    NonNegativeInt? SnapshotWitnessCount,
    PlainBool SampleSufficient,
    PlainBool CapabilityAdded,
    PlainBool CapabilityRemoved,
    PlainBool IsHardBlock,
    UnitIntervalDouble? BaselineCoverageLowerBound,
    UnitIntervalDouble? SnapshotCoverageLowerBound,
    NonEmptyString Detail);

/// <summary>Complete temporal parity report: one <see cref="TemporalParityRow"/> per judged pair.</summary>
public sealed record TemporalParityReport(IReadOnlyList<TemporalParityRow> Rows);

/// <summary>
/// Cross-platform capability-key diff for one capability: the fidelity each platform recorded.
/// An absent capability entry compares as <see cref="CapabilityFidelity.Unsupported"/>
/// (NULL semantics — never a zero count).
/// </summary>
/// <param name="Capability">Capability key.</param>
/// <param name="FidelityA">Fidelity recorded by platform A (<see cref="CapabilityFidelity.Unsupported"/> when absent).</param>
/// <param name="FidelityB">Fidelity recorded by platform B (<see cref="CapabilityFidelity.Unsupported"/> when absent).</param>
/// <param name="IsGap">Exactly one side supports the capability — an asymmetric parity gap.</param>
public sealed record CapabilityFidelityDiff(
    CapabilityId Capability,
    CapabilityFidelity FidelityA,
    CapabilityFidelity FidelityB,
    PlainBool IsGap);

/// <summary>
/// Cross-platform value-taxonomy diff for one taxonomy name: canonical-map agreement plus
/// lossy/proxy classification.
/// </summary>
/// <param name="Taxonomy">Taxonomy name (for example <c>project_status</c>).</param>
/// <param name="CanonicalMapsAgree">Both sides map every shared raw value to the same canonical target.</param>
/// <param name="DivergentTargets">Human-readable <c>raw=>a|b</c> entries where canonical targets differ or exist on only one side.</param>
/// <param name="ManyToOneLossy">Either side flagged <c>lossy</c>, or its canonical map collapses
/// several raw values onto one canonical target (many-to-one).</param>
/// <param name="InvolvesProxyMetric">Either side's taxonomy carries no canonical map — it is a
/// derived/count metric (budget shapes, text patterns, enrichment counts) rather than a
/// canonical identity map, i.e. proxy evidence.</param>
public sealed record TaxonomyParityDiff(
    NonEmptyString Taxonomy,
    PlainBool CanonicalMapsAgree,
    IReadOnlyList<NonEmptyString> DivergentTargets,
    PlainBool ManyToOneLossy,
    PlainBool InvolvesProxyMetric);

/// <summary>
/// Cross-platform parity diff between two platform snapshots: capability keys (fidelity) and
/// value taxonomies (canonical-map agreement).
/// </summary>
public sealed record PlatformParityDiff(
    SourceId PlatformA,
    SourceId PlatformB,
    IReadOnlyList<CapabilityFidelityDiff> CapabilityDiffs,
    IReadOnlyList<TaxonomyParityDiff> TaxonomyDiffs);

/// <summary>
/// Empirical parity gate: compares measured scrape snapshots against the committed
/// <c>docs/parity/parity-baseline.json</c> baseline. Pure and zero-I/O — all inputs are
/// pre-parsed <see cref="ParityBaselineDocument"/>/<see cref="ParitySnapshotDocument"/> models.
/// </summary>
/// <remarks>
/// <para><b>Temporal decision procedure</b> (<see cref="EvaluateTemporal"/>), per
/// (platform, capability) over the union of both sides' keys:</para>
/// <list type="number">
/// <item>Absent entries normalize to <see cref="CapabilityFidelity.Unsupported"/>; an
/// <see cref="CapabilityFidelity.Unsupported"/> side contributes NULL coverage — its stored
/// coverage number is ignored, never read as zero.</item>
/// <item>Both sides unsupported → <see cref="TemporalParityStatus.Stable"/>.</item>
/// <item>Either side <see cref="CapabilityFidelity.DriftBlocked"/> →
/// <see cref="TemporalParityStatus.RegressionOrBlock"/> with <c>IsHardBlock</c>.</item>
/// <item>Baseline unsupported → snapshot supported: <see cref="TemporalParityStatus.Expansion"/>
/// (<c>CapabilityAdded</c>); baseline supported → snapshot unsupported:
/// <see cref="TemporalParityStatus.RegressionOrBlock"/> with <c>IsHardBlock</c>
/// (<c>CapabilityRemoved</c>). Structural transitions are judged regardless of sample size.</item>
/// <item>Both supported: when the snapshot platform's <c>project_count</c> is below the baseline
/// <c>sample_guard.min_projects_per_platform</c>, the pair is reported
/// <see cref="TemporalParityStatus.Stable"/> with <c>SampleSufficient = false</c> — thin samples
/// can never raise regression or expansion alarms (design choice: conservative silence over
/// noisy alarms; the observed delta is still recorded in <see cref="TemporalParityRow.Detail"/>).</item>
/// <item>Sufficient sample: compare Wilson 95% lower bounds of coverage (denominator = platform
/// <c>project_count</c>) — <c>delta = lowerBound(snapshot) − lowerBound(baseline)</c>.
/// <c>delta &gt; +0.02</c> → Expansion; <c>delta &lt; −0.02</c> → RegressionOrBlock
/// (<c>IsHardBlock</c> when <c>delta &lt; −0.08</c>); otherwise the fidelity rank breaks the tie
/// (<c>PartialProxy → Exact</c> upgrades to Expansion, <c>Exact → PartialProxy</c> downgrades to
/// RegressionOrBlock warn-level); equal rank → Stable. The 2% band is the warn threshold and the
/// 8% band the hard-block threshold from the audit spec.</item>
/// <item>Platforms present on only one side: every capability of a baseline-only platform is
/// RegressionOrBlock (platform disappeared); every capability of a snapshot-only platform is
/// Expansion (platform newly scraped).</item>
/// </list>
/// </remarks>
public static class ParityGateEvaluator
{
    /// <summary>Warn band: |coverage lower-bound delta| beyond ±2% leaves Stable.</summary>
    public const double WarnBand = 0.02;

    /// <summary>Block band: coverage lower-bound drops beyond −8% are hard blocks.</summary>
    public const double BlockBand = 0.08;

    private const double WilsonZ = 1.959963984540054;

    /// <summary>
    /// Computes the Wilson score 95% lower bound for a coverage proportion.
    /// </summary>
    /// <param name="coverage">Observed coverage ratio in <c>[0,1]</c>.</param>
    /// <param name="sampleSize">Denominator of the proportion (platform project count);
    /// non-positive sizes fall back to returning <paramref name="coverage"/> unchanged.</param>
    public static UnitIntervalDouble WilsonLowerBound(UnitIntervalDouble coverage, NonNegativeInt sampleSize)
    {
        double p = Math.Clamp(coverage.Value, 0.0, 1.0);
        int n = sampleSize.Value;
        if (n <= 0)
        {
            return coverage;
        }

        double z2 = WilsonZ * WilsonZ;
        double denominator = 1.0 + z2 / n;
        double center = p + z2 / (2.0 * n);
        double margin = WilsonZ * Math.Sqrt((p * (1.0 - p) / n) + (z2 / (4.0 * n * n)));
        double lower = Math.Clamp((center - margin) / denominator, 0.0, 1.0);
        return UnitIntervalDouble.From(PlainDouble.From(lower));
    }

    /// <summary>
    /// Evaluates an empirical <paramref name="snapshot"/> against the committed
    /// <paramref name="baseline"/> and returns one <see cref="TemporalParityRow"/> per judged
    /// (platform, capability) pair. See the type remarks for the exact decision procedure.
    /// </summary>
    public static TemporalParityReport EvaluateTemporal(
        ParityBaselineDocument baseline,
        ParitySnapshotDocument snapshot)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(snapshot);

        var platformIds = new SortedSet<SourceId>(baseline.Platforms.Keys.Concat(snapshot.Platforms.Keys), SourceIdOrdinal);
        var rows = new List<TemporalParityRow>();

        foreach (SourceId platform in platformIds)
        {
            bool inBaseline = baseline.Platforms.TryGetValue(platform, out ParityPlatformSnapshot? basePlatform);
            bool inSnapshot = snapshot.Platforms.TryGetValue(platform, out ParityPlatformSnapshot? snapPlatform);

            if (inBaseline && inSnapshot)
            {
                EvaluatePlatformPair(baseline, platform, basePlatform!, snapPlatform!, rows);
            }
            else if (inBaseline)
            {
                EmitPlatformLevelRows(platform, basePlatform!, snapshotSide: false, rows);
            }
            else
            {
                EmitPlatformLevelRows(platform, snapPlatform!, snapshotSide: true, rows);
            }
        }

        return new TemporalParityReport(rows);
    }

    /// <summary>
    /// Diffs two platform snapshots on capability keys (fidelity) and value taxonomies
    /// (canonical-map agreement, lossy many-to-one mappings, proxy metrics). Absent capability
    /// entries compare as <see cref="CapabilityFidelity.Unsupported"/>; absent taxonomies as
    /// empty maps. Platform identities are passed explicitly because schema v1 carries the id
    /// as the <c>platforms</c> map key, not inside the block.
    /// </summary>
    public static PlatformParityDiff ComparePlatforms(
        SourceId platformAId,
        ParityPlatformSnapshot platformA,
        SourceId platformBId,
        ParityPlatformSnapshot platformB)
    {
        ArgumentNullException.ThrowIfNull(platformA);
        ArgumentNullException.ThrowIfNull(platformB);

        var capabilityIds = new SortedSet<CapabilityId>(platformA.Capabilities.Keys.Concat(platformB.Capabilities.Keys), CapabilityIdOrdinal);

        var capabilityDiffs = new List<CapabilityFidelityDiff>(capabilityIds.Count);
        foreach (CapabilityId capability in capabilityIds)
        {
            CapabilityFidelity fidelityA = platformA.Capabilities.TryGetValue(capability, out CapabilityCoverage? covA)
                ? covA.Fidelity
                : CapabilityFidelity.Unsupported;
            CapabilityFidelity fidelityB = platformB.Capabilities.TryGetValue(capability, out CapabilityCoverage? covB)
                ? covB.Fidelity
                : CapabilityFidelity.Unsupported;

            bool gapA = fidelityA != CapabilityFidelity.Unsupported;
            bool gapB = fidelityB != CapabilityFidelity.Unsupported;
            capabilityDiffs.Add(new CapabilityFidelityDiff(
                capability,
                fidelityA,
                fidelityB,
                PlainBool.From(gapA != gapB)));
        }

        var taxonomyNames = new SortedSet<NonEmptyString>(platformA.Taxonomies.Keys.Concat(platformB.Taxonomies.Keys), NonEmptyOrdinal);

        var taxonomyDiffs = new List<TaxonomyParityDiff>(taxonomyNames.Count);
        foreach (NonEmptyString taxonomyName in taxonomyNames)
        {
            taxonomyDiffs.Add(CompareTaxonomy(taxonomyName, platformA, platformB));
        }

        return new PlatformParityDiff(
            platformAId,
            platformBId,
            capabilityDiffs,
            taxonomyDiffs);
    }

    private static void EvaluatePlatformPair(
        ParityBaselineDocument baseline,
        SourceId platform,
        ParityPlatformSnapshot basePlatform,
        ParityPlatformSnapshot snapPlatform,
        List<TemporalParityRow> rows)
    {
        var capabilityIds = new SortedSet<CapabilityId>(basePlatform.Capabilities.Keys.Concat(snapPlatform.Capabilities.Keys), CapabilityIdOrdinal);
        NonNegativeInt guardMin = baseline.SampleGuard.MinProjectsPerPlatform;
        bool sampleSufficient = snapPlatform.Meta.ProjectCount.Value >= guardMin.Value;

        foreach (CapabilityId capability in capabilityIds)
        {
            basePlatform.Capabilities.TryGetValue(capability, out CapabilityCoverage? covB);
            snapPlatform.Capabilities.TryGetValue(capability, out CapabilityCoverage? covS);
            rows.Add(EvaluateCapability(
                baseline,
                platform,
                basePlatform,
                snapPlatform,
                capability,
                covB,
                covS,
                sampleSufficient));
        }
    }

    private static TemporalParityRow EvaluateCapability(
        ParityBaselineDocument baseline,
        SourceId platform,
        ParityPlatformSnapshot basePlatform,
        ParityPlatformSnapshot snapPlatform,
        CapabilityId capability,
        CapabilityCoverage? covB,
        CapabilityCoverage? covS,
        bool sampleSufficient)
    {
        CapabilityFidelity fidelityB = covB?.Fidelity ?? CapabilityFidelity.Unsupported;
        CapabilityFidelity fidelityS = covS?.Fidelity ?? CapabilityFidelity.Unsupported;

        UnitIntervalDouble? coverageB = covB is { Fidelity: not CapabilityFidelity.Unsupported } b ? b.Coverage : null;
        UnitIntervalDouble? coverageS = covS is { Fidelity: not CapabilityFidelity.Unsupported } s ? s.Coverage : null;
        NonNegativeInt? witnessB = covB is { Fidelity: not CapabilityFidelity.Unsupported } ? covB.WitnessCount : null;
        NonNegativeInt? witnessS = covS is { Fidelity: not CapabilityFidelity.Unsupported } ? covS.WitnessCount : null;

        UnitIntervalDouble? boundB = coverageB is { } cb
            ? WilsonLowerBound(cb, basePlatform.Meta.ProjectCount)
            : null;
        UnitIntervalDouble? boundS = coverageS is { } cs
            ? WilsonLowerBound(cs, snapPlatform.Meta.ProjectCount)
            : null;

        TemporalParityStatus status;
        PlainBool added = PlainBool.False;
        PlainBool removed = PlainBool.False;
        PlainBool hardBlock = PlainBool.False;
        string detail;

        if (fidelityB == CapabilityFidelity.Unsupported && fidelityS == CapabilityFidelity.Unsupported)
        {
            status = TemporalParityStatus.Stable;
            detail = "unsupported-on-both-sides";
        }
        else if (fidelityB == CapabilityFidelity.DriftBlocked || fidelityS == CapabilityFidelity.DriftBlocked)
        {
            status = TemporalParityStatus.RegressionOrBlock;
            hardBlock = PlainBool.True;
            detail = FormattableString.Invariant(
                $"drift-blocked baseline={fidelityB} snapshot={fidelityS}");
        }
        else if (fidelityB == CapabilityFidelity.Unsupported)
        {
            status = TemporalParityStatus.Expansion;
            added = PlainBool.True;
            detail = FormattableString.Invariant(
                $"capability-added fidelity={fidelityS} coverage={coverageS?.Value.ToString("R", CultureInfo.InvariantCulture) ?? "null"}");
        }
        else if (fidelityS == CapabilityFidelity.Unsupported)
        {
            status = TemporalParityStatus.RegressionOrBlock;
            removed = PlainBool.True;
            hardBlock = PlainBool.True;
            detail = FormattableString.Invariant(
                $"capability-removed baseline-fidelity={fidelityB} snapshot-unsupported");
        }
        else if (!sampleSufficient)
        {
            // Thin sample: never raise magnitude/fidelity alarms; structural transitions above
            // were already judged. Record the observed delta for diagnostics only.
            status = TemporalParityStatus.Stable;
            double observedDelta = (boundS?.Value ?? 0.0) - (boundB?.Value ?? 0.0);
            detail = FormattableString.Invariant(
                $"insufficient-sample n={snapPlatform.Meta.ProjectCount.Value}<{baseline.SampleGuard.MinProjectsPerPlatform.Value} observed-delta={observedDelta:R}");
        }
        else
        {
            double delta = (boundS?.Value ?? 0.0) - (boundB?.Value ?? 0.0);
            int rankB = FidelityRank(fidelityB);
            int rankS = FidelityRank(fidelityS);

            if (delta > WarnBand)
            {
                status = TemporalParityStatus.Expansion;
                detail = FormattableString.Invariant($"coverage-improved delta={delta:R} warn-band={WarnBand:R}");
            }
            else if (delta < -WarnBand)
            {
                status = TemporalParityStatus.RegressionOrBlock;
                hardBlock = PlainBool.From(delta < -BlockBand);
                detail = FormattableString.Invariant(
                    $"coverage-regressed delta={delta:R} warn-band={WarnBand:R} block-band={BlockBand:R}");
            }
            else if (rankS > rankB)
            {
                status = TemporalParityStatus.Expansion;
                detail = FormattableString.Invariant($"fidelity-upgraded {fidelityB}->{fidelityS} delta={delta:R}");
            }
            else if (rankS < rankB)
            {
                status = TemporalParityStatus.RegressionOrBlock;
                detail = FormattableString.Invariant($"fidelity-downgraded {fidelityB}->{fidelityS} delta={delta:R}");
            }
            else
            {
                status = TemporalParityStatus.Stable;
                detail = FormattableString.Invariant($"stable delta={delta:R}");
            }
        }

        return new TemporalParityRow(
            platform,
            capability,
            status,
            coverageB,
            coverageS,
            witnessB,
            witnessS,
            PlainBool.From(sampleSufficient),
            added,
            removed,
            hardBlock,
            boundB,
            boundS,
            NonEmptyString.From(PlainString.From(detail)));
    }

    private static void EmitPlatformLevelRows(
        SourceId platform,
        ParityPlatformSnapshot side,
        bool snapshotSide,
        List<TemporalParityRow> rows)
    {
        foreach (CapabilityId capability in new SortedSet<CapabilityId>(side.Capabilities.Keys, CapabilityIdOrdinal))
        {
            CapabilityCoverage cov = side.Capabilities[capability];
            CapabilityFidelity fidelity = cov.Fidelity;
            bool unsupported = fidelity == CapabilityFidelity.Unsupported;

            // NULL semantics: an unsupported capability carries no measured signal, so a
            // platform appearing/disappearing can only regress or expand the capabilities it
            // actually supports — never the null-valued ones.
            TemporalParityStatus status = snapshotSide
                ? (unsupported ? TemporalParityStatus.Stable : TemporalParityStatus.Expansion)
                : (unsupported ? TemporalParityStatus.Stable : TemporalParityStatus.RegressionOrBlock);

            rows.Add(new TemporalParityRow(
                platform,
                capability,
                status,
                BaselineCoverage: snapshotSide ? null : (unsupported ? null : cov.Coverage),
                SnapshotCoverage: snapshotSide ? (unsupported ? null : cov.Coverage) : null,
                BaselineWitnessCount: snapshotSide ? null : (unsupported ? null : cov.WitnessCount),
                SnapshotWitnessCount: snapshotSide ? (unsupported ? null : cov.WitnessCount) : null,
                SampleSufficient: PlainBool.False,
                CapabilityAdded: PlainBool.From(snapshotSide && !unsupported),
                CapabilityRemoved: PlainBool.From(!snapshotSide && !unsupported),
                IsHardBlock: PlainBool.From(!snapshotSide && !unsupported),
                BaselineCoverageLowerBound: null,
                SnapshotCoverageLowerBound: null,
                Detail: NonEmptyString.From(PlainString.From(BuildPlatformDetail(snapshotSide, unsupported)))));
        }
    }

    private static string BuildPlatformDetail(bool snapshotSide, bool unsupported)
    {
        if (snapshotSide)
        {
            return unsupported ? "platform-new-in-snapshot unsupported" : "platform-new-in-snapshot";
        }

        return unsupported ? "platform-absent-in-snapshot unsupported" : "platform-absent-in-snapshot";
    }

    private static TaxonomyParityDiff CompareTaxonomy(
        NonEmptyString taxonomyName,
        ParityPlatformSnapshot platformA,
        ParityPlatformSnapshot platformB)
    {
        platformA.Taxonomies.TryGetValue(taxonomyName, out ParityTaxonomy? taxA);
        platformB.Taxonomies.TryGetValue(taxonomyName, out ParityTaxonomy? taxB);

        IReadOnlyDictionary<NonEmptyString, NonEmptyString> mapA = taxA?.CanonicalMap ?? EmptyCanonicalMap;
        IReadOnlyDictionary<NonEmptyString, NonEmptyString> mapB = taxB?.CanonicalMap ?? EmptyCanonicalMap;

        bool mapsAgree = CanonicalMapsEqual(mapA, mapB);
        var divergent = new List<NonEmptyString>();

        var rawKeys = new SortedSet<NonEmptyString>(mapA.Keys.Concat(mapB.Keys), NonEmptyOrdinal);
        foreach (NonEmptyString raw in rawKeys)
        {
            mapA.TryGetValue(raw, out NonEmptyString canonA);
            mapB.TryGetValue(raw, out NonEmptyString canonB);
            if (canonA != canonB)
            {
                divergent.Add(NonEmptyString.From(PlainString.From(FormattableString.Invariant(
                    $"{raw.Value}=>{(canonA == default ? "<none>" : canonA.Value)}|{(canonB == default ? "<none>" : canonB.Value)}"))));
            }
        }

        bool lossyA = taxA?.Lossy.Value == true || HasDuplicateCanonicalTargets(mapA);
        bool lossyB = taxB?.Lossy.Value == true || HasDuplicateCanonicalTargets(mapB);
        bool proxyA = mapA.Count == 0;
        bool proxyB = mapB.Count == 0;

        return new TaxonomyParityDiff(
            taxonomyName,
            PlainBool.From(mapsAgree),
            divergent,
            PlainBool.From(lossyA || lossyB),
            PlainBool.From(proxyA || proxyB));
    }

    private static readonly IComparer<SourceId> SourceIdOrdinal =
        Comparer<SourceId>.Create(static (x, y) => string.CompareOrdinal(x.ToString(), y.ToString()));

    private static readonly IComparer<CapabilityId> CapabilityIdOrdinal =
        Comparer<CapabilityId>.Create(static (x, y) => string.CompareOrdinal(x.ToString(), y.ToString()));

    private static readonly IComparer<NonEmptyString> NonEmptyOrdinal =
        Comparer<NonEmptyString>.Create(static (x, y) => string.CompareOrdinal(x.Value, y.Value));

    private static readonly IReadOnlyDictionary<NonEmptyString, NonEmptyString> EmptyCanonicalMap =
        new Dictionary<NonEmptyString, NonEmptyString>();

    private static bool CanonicalMapsEqual(
        IReadOnlyDictionary<NonEmptyString, NonEmptyString> mapA,
        IReadOnlyDictionary<NonEmptyString, NonEmptyString> mapB)
    {
        if (mapA.Count != mapB.Count)
        {
            return false;
        }

        foreach (KeyValuePair<NonEmptyString, NonEmptyString> pair in mapA)
        {
            if (!mapB.TryGetValue(pair.Key, out NonEmptyString canonB) || canonB != pair.Value)
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasDuplicateCanonicalTargets(IReadOnlyDictionary<NonEmptyString, NonEmptyString> map)
    {
        if (map.Count < 2)
        {
            return false;
        }

        var seen = new HashSet<NonEmptyString>();
        foreach (NonEmptyString canon in map.Values)
        {
            if (!seen.Add(canon))
            {
                return true;
            }
        }

        return false;
    }

    private static int FidelityRank(CapabilityFidelity fidelity) => fidelity switch
    {
        CapabilityFidelity.Exact => 2,
        CapabilityFidelity.PartialProxy => 1,
        _ => 0,
    };
}
