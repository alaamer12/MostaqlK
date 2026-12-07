using MostaqlK.Core.Sources;
using MostaqlK.Models;

namespace MostaqlK.Core.Analysis;

/// <summary>One unfilled canon slot, carried with everything the page needs to say why.</summary>
/// <param name="Key">The canon slug — the string stored in <see cref="UserProfile.CompletenessMissing"/> (R2.6).</param>
/// <param name="LabelAr">The reference field's own name, supplied by the module.</param>
/// <param name="AxisAr">Its display group (R2.4: grouping only, never a second source of truth).</param>
/// <param name="Fill">Whether you type this value, a public read yields it, or only a session does.</param>
public sealed record CompletenessGap(string Key, string LabelAr, string AxisAr, ProfileCanonFill Fill);

/// <summary>
/// One reference slot the page shows as a read fact: the site's own label and the text the site's own
/// page carried. Nothing here is recomputed, re-united or re-rounded — the value is what was read.
/// </summary>
public sealed record ProfileFact(string Key, string LabelAr, string AxisAr, string Value);

/// <summary>
/// The measurement behind اكتمال: how many of one source's reference slots are actually filled.
/// <para>
/// It is a <em>count</em>, not a weighted score. Every slot is one slot, so a figure that moves when the
/// form is filled (R2.5) needs no numbers that nothing has measured — which is why this does not read a
/// weight table while <see cref="WinnabilityEngine"/> must. The consequence is stated rather than hidden:
/// a source whose site exposes twenty fields and a user who filled four reads as 2/10, and the same four
/// facts on a nine-field site read as 4.4/10, because the denominator IS the reference file (§9.2 item 10
/// stays open for the winnability weights, not for this).
/// </para>
/// </summary>
public sealed record CompletenessResult(
    int Total,
    int Filled,
    IReadOnlyList<CompletenessGap> Gaps,
    IReadOnlyList<ProfileFact> Facts)
{
    /// <summary>False when the source ships no canon: the page omits the section instead of drawing a zero.</summary>
    public bool HasCanon => Total > 0;

    /// <summary>True when at least one reference slot has a value to show — the site-facts section's gate.</summary>
    public bool HasFacts => Facts.Count > 0;

    public double Ratio => Total == 0 ? 0d : (double)Filled / Total;

    /// <summary>The number the mockup prints, on the same 0—10 scale it draws the arc with.</summary>
    public double ScoreOutOf10 => Math.Round(Ratio * 10d, 1, MidpointRounding.AwayFromZero);

    /// <summary>Keys only — exactly what R2.6 asks the row to store.</summary>
    public IReadOnlyList<string> MissingKeys => [.. Gaps.Select(gap => gap.Key)];

    public static CompletenessResult NoCanon { get; } =
        new(0, 0, Array.Empty<CompletenessGap>(), Array.Empty<ProfileFact>());
}

/// <summary>
/// Source-blind completeness: it walks a module's <see cref="ProfileCanon"/> in the module's own order
/// and asks each slot one yes/no question. Nothing here names a site, holds a field list, or decides what
/// a field is worth — all three live in the module data.
/// </summary>
public static class ProfileCompletenessEngine
{
    public static CompletenessResult Measure(ProfileCanon? canon, ProfileFacts facts)
    {
        if (canon is null || canon.Fields.Count == 0)
        {
            return CompletenessResult.NoCanon;
        }

        var filled = 0;
        var gaps = new List<CompletenessGap>();
        var shown = new List<ProfileFact>();
        foreach (var field in canon.Fields)
        {
            if (field.Evaluate(facts))
            {
                filled++;

                // A card needs the site's own text, and only a read slot has any: the facts the user
                // types already wear an editable cell, and the same value twice on one page is two
                // chances to disagree.
                if (field.ShownAsFact)
                {
                    var value = field.ReadValue(facts);
                    if (value is not null)
                    {
                        shown.Add(new ProfileFact(field.Key, field.LabelAr, field.AxisAr, value));
                    }
                }
            }
            else
            {
                gaps.Add(new CompletenessGap(field.Key, field.LabelAr, field.AxisAr, field.Fill));
            }
        }

        return new CompletenessResult(canon.Fields.Count, filled, gaps, shown);
    }
}
