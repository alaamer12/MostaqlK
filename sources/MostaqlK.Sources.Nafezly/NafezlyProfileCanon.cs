using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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
/// What the anonymous path actually yields here was measured on a live profile page on 2026-11-06
/// (107,894 bytes): a JSON-LD <c>Person</c> with name, url and avatar, and nothing else — the bio is a
/// tab link behind an app-gate overlay («حساب المنفذ متاح على التطبيق»), and no count of any kind is
/// printed. So <c>name</c> is the only public slot and the rest wait on a session, which is the opposite
/// of what §3's older scrape recorded (C19). Nafezly needs no JS engine for either route, so unlike
/// Mostaql the gap here is the site's own gate, not the app's plumbing.
/// </para>
/// </summary>
public static class NafezlyProfileCanon
{
    private static ProfileCanonKey K(string value) => ProfileCanonKey.From(PlainString.From(value));
    private static NonEmptyString N(string value) => NonEmptyString.From(PlainString.From(value));

    private static readonly NonEmptyString FileAxis = N("ملف");
    private static readonly NonEmptyString WorkAxis = N("أعمال");
    private static readonly NonEmptyString ProjectsAxis = N("مشاريع");
    private static readonly NonEmptyString DeclaredAxis = N("ما تُدخله أنت");

    public static ProfileCanon Build { get; } = new(
    [
        new ProfileCanonField
        {
            Key = K("name"),
            LabelAr = N("الاسم على المنصة"),
            AxisAr = FileAxis,
            Fill = ProfileCanonFill.PublicRead,
            // D12's one derived shape, from either side: the read projects the name into the profile row
            // and also leaves it in the raw field set.
            IsFilled = facts => PlainBool.From(facts.Profile.Username is not null || facts.HasScraped(K("name")).Value),
        },
        new ProfileCanonField
        {
            Key = K("bio"),
            LabelAr = N("النبذة"),
            AxisAr = FileAxis,
            // Measured 2026-11-06 on a live public profile (107,894 bytes): «نبذة عني» is a tab link, not
            // content, and the page now shows an app-gate overlay («حساب المنفذ متاح على التطبيق»).
            // §3's bio finding predates that gate, so the slot is locked rather than assumed readable.
            Fill = ProfileCanonFill.SessionRead,
        },
        new ProfileCanonField
        {
            Key = K("skills"),
            LabelAr = N("المهارات"),
            AxisAr = FileAxis,
            Fill = ProfileCanonFill.UserEdits,
            IsFilled = facts => PlainBool.From(facts.Profile.Skills.Count > 0),
        },
        new ProfileCanonField
        {
            // §3: the gallery is its own page on this source, so the count is a separate read from the
            // file page — and a separate slot, because a user can have one without the other.
            Key = K("portfolio_count"),
            LabelAr = N("معرض الأعمال"),
            AxisAr = WorkAxis,
            ShownAsFact = PlainBool.True,
            // §3 measured the gallery at /portfolio with the owner's session, and the anonymous profile
            // page carries no count at all — so this is a session slot, not a public one (C19).
            Fill = ProfileCanonFill.SessionRead,
        },
        new ProfileCanonField
        {
            Key = K("offers_count"),
            LabelAr = N("سجل العروض"),
            AxisAr = ProjectsAxis,
            // §3 read the offer feed's rows (title, status, project URL, relative time) from the
            // owner's own /offers page — a session route. Nothing anonymous produces this count.
            Fill = ProfileCanonFill.SessionRead,
        },
        new ProfileCanonField
        {
            Key = K("completed_offers_count"),
            LabelAr = N("العروض المكتملة"),
            AxisAr = ProjectsAxis,
            ShownAsFact = PlainBool.True,
            // The five offer statuses are §3's proven /offers rows, and the win/loss-by-band reading
            // that came with them is INFERRED, high confidence — inferred availability is still a
            // session route's output, so the slot waits on a session like its siblings.
            Fill = ProfileCanonFill.SessionRead,
        },
        new ProfileCanonField
        {
            Key = K("target_band"),
            LabelAr = N("نطاقك السعري"),
            AxisAr = DeclaredAxis,
            Fill = ProfileCanonFill.UserEdits,
            IsFilled = facts => PlainBool.From(facts.Profile.TargetBand is not null),
        },
        new ProfileCanonField
        {
            Key = K("usual_speed_days"),
            LabelAr = N("تسليمك المعتاد"),
            AxisAr = DeclaredAxis,
            Fill = ProfileCanonFill.UserEdits,
            IsFilled = facts => PlainBool.From(facts.Profile.UsualSpeedDays is { } speed && speed.Primitive.Value > 0),
        },
        new ProfileCanonField
        {
            Key = K("availability"),
            LabelAr = N("متاح الآن"),
            AxisAr = DeclaredAxis,
            Fill = ProfileCanonFill.UserEdits,
            IsFilled = facts => PlainBool.From(facts.Profile.Availability is not null),
        },
    ]);
}
