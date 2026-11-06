using MostaqlK.Core.Sources;

namespace MostaqlK.Sources.Nafezly;

/// <summary>
/// Nafezly's reference profile — shorter than Mostaql's because the site's pages are shorter, and that
/// asymmetry is the whole point of a per-source canon (R2.4/D4, D34's finding that the two sites differ
/// by construction rather than by tuning).
/// <para>
/// What the investigation proved this site publishes about a freelancer (§3): the name, the
/// «نبذة عني» section, the skill chips, the gallery at <c>/portfolio</c> (three to four items each, and
/// NOT on the profile page), and the offer feed at <c>/offers</c> with its five statuses. What it
/// disproved: completion rate and live presence, which §2 recorded as Mostaql-catalog-only, and any
/// price, which appears nowhere on this source except inside prose a bidder typed. A slot with no
/// proven route on this site is not in the list, because inventing one would move the figure with a
/// field nothing can ever fill.
/// </para>
/// <para>
/// <c>/u/&lt;user&gt;</c> needs no session here (R1.2), so unlike Mostaql these read slots are reachable
/// with the HTTP client the app already ships — the gap between the two figures is a fact about the two
/// sites, not about the code.
/// </para>
/// </summary>
public static class NafezlyProfileCanon
{
    private const string FileAxis = "ملف";
    private const string WorkAxis = "أعمال";
    private const string ProjectsAxis = "مشاريع";
    private const string DeclaredAxis = "ما تُدخله أنت";

    public static ProfileCanon Build { get; } = new(
    [
        new ProfileCanonField
        {
            Key = "name",
            LabelAr = "الاسم على المنصة",
            AxisAr = FileAxis,
            Fill = ProfileCanonFill.PublicRead,
            // D12's one derived shape, from either side: the read projects the name into the profile row
            // and also leaves it in the raw field set.
            IsFilled = facts => !string.IsNullOrWhiteSpace(facts.Profile.Username) || facts.HasScraped("name"),
        },
        new ProfileCanonField
        {
            Key = "bio",
            LabelAr = "النبذة",
            AxisAr = FileAxis,
        },
        new ProfileCanonField
        {
            Key = "skills",
            LabelAr = "المهارات",
            AxisAr = FileAxis,
            Fill = ProfileCanonFill.UserEdits,
            IsFilled = facts => facts.Profile.Skills.Count > 0,
        },
        new ProfileCanonField
        {
            // §3: the gallery is its own page on this source, so the count is a separate read from the
            // file page — and a separate slot, because a user can have one without the other.
            Key = "portfolio_count",
            LabelAr = "معرض الأعمال",
            AxisAr = WorkAxis,
            ShownAsFact = true,
        },
        new ProfileCanonField
        {
            Key = "offers_count",
            LabelAr = "سجل العروض",
            AxisAr = ProjectsAxis,
        },
        new ProfileCanonField
        {
            Key = "completed_offers_count",
            LabelAr = "العروض المكتملة",
            AxisAr = ProjectsAxis,
            ShownAsFact = true,
        },
        new ProfileCanonField
        {
            Key = "target_band",
            LabelAr = "نطاقك السعري",
            AxisAr = DeclaredAxis,
            Fill = ProfileCanonFill.UserEdits,
            IsFilled = facts => !string.IsNullOrWhiteSpace(facts.Profile.TargetBand),
        },
        new ProfileCanonField
        {
            Key = "usual_speed_days",
            LabelAr = "تسليمك المعتاد",
            AxisAr = DeclaredAxis,
            Fill = ProfileCanonFill.UserEdits,
            IsFilled = facts => facts.Profile.UsualSpeedDays is > 0,
        },
        new ProfileCanonField
        {
            Key = "availability",
            LabelAr = "متاح الآن",
            AxisAr = DeclaredAxis,
            Fill = ProfileCanonFill.UserEdits,
            IsFilled = facts => !string.IsNullOrWhiteSpace(facts.Profile.Availability),
        },
    ]);
}
