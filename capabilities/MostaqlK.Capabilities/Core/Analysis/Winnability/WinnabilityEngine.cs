using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Analysis;

/// <summary>
/// The shared, source-blind winnability engine — the analogue of
/// <see cref="MostaqlK.Core.Parsing.FieldInferenceEngine"/> for scoring. It names no platform and
/// reads only the table it is handed (R4.3 / D17 keep the weights per source; the algorithm is
/// single-sourced here). Nothing else in the app may reach in and special-case a site.
///
/// The two pieces that ARE fully settled and therefore implemented now: the renormalise-over-
/// available-factors rule (R4.4 / D18) and the staleness decay on time-sensitive factors
/// (R4.11 / D42). The per-factor sub-score shapes (A1..E3) land in the engine-completion phase;
/// until then every available factor evaluates to zero, so the index is honestly 0 rather than a
/// provisional guess dressed up as a number.
/// </summary>
public static class WinnabilityEngine
{
    private static readonly FiniteDouble One = FiniteDouble.From(PlainDouble.From(1.0));
    private static readonly FiniteDouble Zero = FiniteDouble.From(PlainDouble.From(0.0));
    private static readonly NonEmptyString SelfSelectionCaveatText = NonEmptyString.From(PlainString.From(
        "Win rate is drawn only from projects this user chose to bid on; it is biased upward against "
        + "projects they would have skipped. Stated, not corrected (F3)."));

    /// <summary>Decay horizon in days — the "one week old" reference point. Tunable, not derived.</summary>
    public static FiniteDouble DecayHorizonDays { get; } = FiniteDouble.From(PlainDouble.From(7.0));

    /// <summary>Decay steepness. Tunable, not derived. Named so a successor sees R4.11 chose it.</summary>
    public static FiniteDouble DecayLambda { get; } = FiniteDouble.From(PlainDouble.From(0.9));

    /// <summary>
    /// f(t) = 1 / (1 + λ·ln(1 + t/H)) — strictly decreasing forever (no flat region), bounded away
    /// from zero (no clamp or branch), half the weight gone at two weeks, a sixth at a year
    /// (R4.11). Applied only to <see cref="WinFactorData.TimeSensitive"/> factors.
    /// </summary>
    public static FiniteDouble DecayFactor(UtcTimestamp crawledAt, UtcTimestamp now)
    {
        double days = (now.Primitive.Value - crawledAt.Primitive.Value).TotalDays;
        if (days <= 0)
        {
            return One;
        }

        double decayed = 1.0 / (1.0 + DecayLambda.Value * Math.Log(1.0 + days / DecayHorizonDays.Value));
        return FiniteDouble.From(PlainDouble.From(decayed));
    }

    /// <summary>
    /// Compute the relative winnability index. <paramref name="now"/> is injected so the decay is
    /// testable and derived at read time; callers pass the current clock, never a stored value.
    /// </summary>
    public static WinnabilityResult Score(
        WinnableProject project,
        WinnabilityProfileTable table,
        UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(table);

        // Pass 1: which factors can contribute, and over what total weight they renormalise.
        double totalUsableWeight = table.Entries
            .Where(entry => AllPresent(project, entry.Factor.RequiredFields))
            .Sum(entry => entry.Factor.Weight.Value);

        var outcomes = new List<WinFactorOutcome>(table.Entries.Count);
        FiniteDouble decay = DecayFactor(project.CrawledAt, now);
        double weighted = 0.0;
        int contributed = 0;

        // Pass 2: renormalise each usable factor over the usable total, then decay the time-sensitive ones.
        foreach (var entry in table.Entries)
        {
            bool usable = totalUsableWeight > 0 && AllPresent(project, entry.Factor.RequiredFields);
            if (!usable)
            {
                outcomes.Add(new WinFactorOutcome(entry.Key, PlainBool.False, Zero, null, PlainBool.False, One));
                continue;
            }

            double normalizedWeight = entry.Factor.Weight.Value / totalUsableWeight;
            FiniteDouble multiplier = entry.Factor.TimeSensitive.Value ? decay : One;
            FiniteDouble sub = Evaluate(entry.Key, project, entry.Factor); // 0..1, filled by the engine-completion phase
            weighted += normalizedWeight * multiplier.Value * sub.Value;
            contributed++;
            outcomes.Add(new WinFactorOutcome(
                entry.Key,
                PlainBool.True,
                FiniteDouble.From(PlainDouble.From(normalizedWeight)),
                sub,
                entry.Factor.TimeSensitive,
                multiplier));
        }

        NonNegativeInt? score = contributed == 0
            ? null
            : NonNegativeInt.From(PlainInt.From((int)Math.Clamp(Math.Round(weighted * 100.0), 0, 100)));
        double rawCoverage = table.Entries.Count == 0 ? 0.0 : (double)contributed / table.Entries.Count;

        return new WinnabilityResult(
            score,
            NonNegativeInt.From(PlainInt.From(contributed)),
            NonNegativeInt.From(PlainInt.From(table.Entries.Count)),
            FiniteDouble.From(PlainDouble.From(rawCoverage)),
            outcomes,
            Caveats: SelfSelectionCaveat());
    }

    private static bool AllPresent(WinnableProject project, IReadOnlyList<FieldKey> fields)
    {
        for (int i = 0; i < fields.Count; i++)
        {
            if (!project.Has(fields[i]).Value)
            {
                return false;
            }
        }

        return fields.Count > 0;
    }

    /// <summary>
    /// A single factor's 0..1 sub-score. Returns 0 for now: the factor shapes (A1..E3) and their
    /// hand-authored weight values are the engine-completion phase's job, and D44 defers the values
    /// to an experiment. A zero here is deliberate honesty, not an unfinished branch.
    /// </summary>
    // Parameters are the factor-evaluation contract; their values land in the
    // engine-completion phase (D44), so they are intentionally unused for now.
#pragma warning disable S1172
    private static FiniteDouble Evaluate(FieldKey key, WinnableProject project, WinFactorData factor) => Zero;
#pragma warning restore S1172

    // F3: a professional model states its own bias. No weighting fixes it, so the breakdown carries it.
    private static IReadOnlyList<NonEmptyString> SelfSelectionCaveat() => [SelfSelectionCaveatText];
}
