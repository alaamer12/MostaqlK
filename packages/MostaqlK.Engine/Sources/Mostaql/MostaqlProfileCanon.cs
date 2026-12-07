using MostaqlK.Core.Sources;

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
    private const string FileAxis = "ملف";
    private const string WorkAxis = "أعمال";
    private const string VerificationAxis = "توثيق";
    private const string ProjectsAxis = "مشاريع";
    private const string PremiumAxis = "حساب متميز";
    private const string DeclaredAxis = "ما تُدخله أنت";

    public static ProfileCanon Build { get; } = new(
    [
        new ProfileCanonField
        {
            Key = "name",
            LabelAr = "الاسم على المنصة",
            AxisAr = FileAxis,
            Fill = ProfileCanonFill.PublicRead,
            // D12's one derived shape, judged from either side of it: a read projects the name into
            // UserProfile.Username and also leaves it in the raw field set, and either is proof.
            IsFilled = facts => !string.IsNullOrWhiteSpace(facts.Profile.Username) || facts.HasScraped("name"),
        },
        new ProfileCanonField
        {
            Key = "title",
            LabelAr = "المسمى المهني",
            AxisAr = FileAxis,
        },
        new ProfileCanonField
        {
            Key = "category",
            LabelAr = "التصنيف",
            AxisAr = FileAxis,
        },
        new ProfileCanonField
        {
            Key = "location",
            LabelAr = "الموقع",
            AxisAr = FileAxis,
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
            Key = "registration_date",
            LabelAr = "تاريخ التسجيل",
            AxisAr = FileAxis,
        },
        new ProfileCanonField
        {
            Key = "last_seen",
            LabelAr = "آخر تواجد",
            AxisAr = FileAxis,
        },
        new ProfileCanonField
        {
            Key = "portfolio_count",
            LabelAr = "معرض الأعمال",
            AxisAr = WorkAxis,
            ShownAsFact = true,
        },
        new ProfileCanonField
        {
            Key = "verifications",
            LabelAr = "التوثيقات (بريد/هاتف/هوية)",
            AxisAr = VerificationAxis,
        },
        new ProfileCanonField
        {
            Key = "badges",
            LabelAr = "الأوسمة",
            AxisAr = PremiumAxis,
        },
        new ProfileCanonField
        {
            Key = "rating",
            LabelAr = "التقييم",
            AxisAr = ProjectsAxis,
            ShownAsFact = true,
        },
        new ProfileCanonField
        {
            Key = "reviews_count",
            LabelAr = "عدد التقييمات",
            AxisAr = ProjectsAxis,
            ShownAsFact = true,
        },
        new ProfileCanonField
        {
            Key = "total_completed_projects",
            LabelAr = "المشاريع المكتملة",
            AxisAr = ProjectsAxis,
            ShownAsFact = true,
        },
        new ProfileCanonField
        {
            Key = "active_projects",
            LabelAr = "المشاريع النشطة",
            AxisAr = ProjectsAxis,
            ShownAsFact = true,
        },
        new ProfileCanonField
        {
            Key = "received_projects",
            LabelAr = "المشاريع التي استلمتها",
            AxisAr = ProjectsAxis,
        },
        new ProfileCanonField
        {
            Key = "completion_rate",
            LabelAr = "إكمال المشاريع",
            AxisAr = ProjectsAxis,
            ShownAsFact = true,
        },
        new ProfileCanonField
        {
            Key = "ontime_delivery_rate",
            LabelAr = "التسليم بالموعد",
            AxisAr = ProjectsAxis,
        },
        new ProfileCanonField
        {
            Key = "rehire_rate",
            LabelAr = "إعادة التوظيف",
            AxisAr = ProjectsAxis,
        },
        new ProfileCanonField
        {
            Key = "communication_success_rate",
            LabelAr = "نجاح التواصلات",
            AxisAr = ProjectsAxis,
        },
        new ProfileCanonField
        {
            // Peter's normaliser files 1440 minutes for "never measured" (§4.8). An extractor that
            // stored that default would fill the slot with a guess, so the read must omit the field
            // instead — and this slot stays missing until a real measurement exists.
            Key = "avg_response_time_minutes",
            LabelAr = "متوسط سرعة الرد",
            AxisAr = ProjectsAxis,
        },
        new ProfileCanonField
        {
            // Money is the one thing this site never sends an anonymous reader (§4.6, §2 pass 2):
            // the ledger at /payments is a session route, so this slot is locked, not unfilled.
            Key = "financial_deals",
            LabelAr = "الصفقات المالية",
            AxisAr = ProjectsAxis,
            Fill = ProfileCanonFill.SessionRead,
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
