using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// Mostaql's reference profile — the canon of R2.4/D4, and it is a real field set rather than an ideal
/// one: these are the slots the owner's own directory-scale extractor defines for this site
/// (<c>mostaql_f_scraper</c>, <c>src/models.py:93-139</c>, enumerated in v4 §4.8), plus the three
/// self-declared facts of R1.1's thin layer, which no site page carries and the form owns.
/// <para>
/// Deliberately absent, each for a stated reason: <c>avatar_url</c> (D52 — no axis is a photo, so a
/// picture must not move the figure); <c>skills_count</c> and <c>skills_str</c>, and
/// <c>member_since</c> (derived duplicates of <c>skills</c> and <c>registration_date</c> — counting one
/// fact three times would weight it three times); <c>metadata</c>, <c>rank</c>, <c>scraped_at</c>
/// (extractor plumbing, never a fact about the person); and the services group, which §3 found empty in
/// every one of the ten files analysed — a slot nothing ever fills subtracts from everyone while
/// measuring nothing.
/// </para>
/// <para>
/// <c>aws-waf-token</c> is what stands between this site's profile fields and an HTTP client (§4.8), so
/// every read slot below is a slot the app cannot fill until R1.10 lands. That is the honest reading of a
/// low figure on this source, and the missing list says which reason each gap has.
/// </para>
/// </summary>
public static class MostaqlProfileCanon
{
    private static ProfileCanonKey K(string value) => ProfileCanonKey.From(PlainString.From(value));
    private static NonEmptyString N(string value) => NonEmptyString.From(PlainString.From(value));

    private static readonly NonEmptyString FileAxis = N("ملف");
    private static readonly NonEmptyString WorkAxis = N("أعمال");
    private static readonly NonEmptyString VerificationAxis = N("توثيق");
    private static readonly NonEmptyString ProjectsAxis = N("مشاريع");
    private static readonly NonEmptyString PremiumAxis = N("حساب متميز");
    private static readonly NonEmptyString DeclaredAxis = N("ما تُدخله أنت");

    public static ProfileCanon Build { get; } = new(
    [
        new ProfileCanonField
        {
            Key = K("name"),
            LabelAr = N("الاسم على المنصة"),
            AxisAr = FileAxis,
            Fill = ProfileCanonFill.PublicRead,
            // D12's one derived shape, judged from either side of it: a read projects the name into
            // UserProfile.Username and also leaves it in the raw field set, and either is proof.
            IsFilled = facts => PlainBool.From(facts.Profile.Username is not null || facts.HasScraped(K("name")).Value),
        },
        new ProfileCanonField
        {
            Key = K("title"),
            LabelAr = N("المسمى المهني"),
            AxisAr = FileAxis,
        },
        new ProfileCanonField
        {
            Key = K("category"),
            LabelAr = N("التصنيف"),
            AxisAr = FileAxis,
        },
        new ProfileCanonField
        {
            Key = K("location"),
            LabelAr = N("الموقع"),
            AxisAr = FileAxis,
        },
        new ProfileCanonField
        {
            Key = K("bio"),
            LabelAr = N("النبذة"),
            AxisAr = FileAxis,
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
            Key = K("registration_date"),
            LabelAr = N("تاريخ التسجيل"),
            AxisAr = FileAxis,
        },
        new ProfileCanonField
        {
            Key = K("last_seen"),
            LabelAr = N("آخر تواجد"),
            AxisAr = FileAxis,
        },
        new ProfileCanonField
        {
            Key = K("portfolio_count"),
            LabelAr = N("معرض الأعمال"),
            AxisAr = WorkAxis,
            ShownAsFact = PlainBool.True,
        },
        new ProfileCanonField
        {
            Key = K("verifications"),
            LabelAr = N("التوثيقات (بريد/هاتف/هوية)"),
            AxisAr = VerificationAxis,
        },
        new ProfileCanonField
        {
            Key = K("badges"),
            LabelAr = N("الأوسمة"),
            AxisAr = PremiumAxis,
        },
        new ProfileCanonField
        {
            Key = K("rating"),
            LabelAr = N("التقييم"),
            AxisAr = ProjectsAxis,
            ShownAsFact = PlainBool.True,
        },
        new ProfileCanonField
        {
            Key = K("reviews_count"),
            LabelAr = N("عدد التقييمات"),
            AxisAr = ProjectsAxis,
            ShownAsFact = PlainBool.True,
        },
        new ProfileCanonField
        {
            Key = K("total_completed_projects"),
            LabelAr = N("المشاريع المكتملة"),
            AxisAr = ProjectsAxis,
            ShownAsFact = PlainBool.True,
        },
        new ProfileCanonField
        {
            Key = K("active_projects"),
            LabelAr = N("المشاريع النشطة"),
            AxisAr = ProjectsAxis,
            ShownAsFact = PlainBool.True,
        },
        new ProfileCanonField
        {
            Key = K("received_projects"),
            LabelAr = N("المشاريع التي استلمتها"),
            AxisAr = ProjectsAxis,
        },
        new ProfileCanonField
        {
            Key = K("completion_rate"),
            LabelAr = N("إكمال المشاريع"),
            AxisAr = ProjectsAxis,
            ShownAsFact = PlainBool.True,
        },
        new ProfileCanonField
        {
            Key = K("ontime_delivery_rate"),
            LabelAr = N("التسليم بالموعد"),
            AxisAr = ProjectsAxis,
        },
        new ProfileCanonField
        {
            Key = K("rehire_rate"),
            LabelAr = N("إعادة التوظيف"),
            AxisAr = ProjectsAxis,
        },
        new ProfileCanonField
        {
            Key = K("communication_success_rate"),
            LabelAr = N("نجاح التواصلات"),
            AxisAr = ProjectsAxis,
        },
        new ProfileCanonField
        {
            // Peter's normaliser files 1440 minutes for "never measured" (§4.8). An extractor that
            // stored that default would fill the slot with a guess, so the read must omit the field
            // instead — and this slot stays missing until a real measurement exists.
            Key = K("avg_response_time_minutes"),
            LabelAr = N("متوسط سرعة الرد"),
            AxisAr = ProjectsAxis,
        },
        new ProfileCanonField
        {
            // Money is the one thing this site never sends an anonymous reader (§4.6, §2 pass 2):
            // the ledger at /payments is a session route, so this slot is locked, not unfilled.
            Key = K("financial_deals"),
            LabelAr = N("الصفقات المالية"),
            AxisAr = ProjectsAxis,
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
