using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>
/// Single-origin access-snapshot error factories (ACC-001..008). Expected
/// failures return <see cref="DomainError"/> — never thrown, never
/// stringly-typed. Souls treat any error as "no commercial data" and fail
/// closed per their tier contract.
/// </summary>
public static class AccessErrors
{
    private const string CodeSnapshotUnavailable = "ACC-001";
    private const string CodeSnapshotCorrupt = "ACC-002";
    private const string CodePlanUnknown = "ACC-003";
    private const string CodeQuotaWindowInvalid = "ACC-004";
    private const string CodeSubjectUnknown = "ACC-005";
    private const string CodeProviderUnreachable = "ACC-006";
    private const string CodeSnapshotStale = "ACC-007";
    private const string CodeInternal = "ACC-008";

    private static DomainError Make(string code, string internalMessage, string externalMessageAr, string fixMessageAr, Exception? cause) =>
        new(
            NonEmptyString.From(PlainString.From(code)),
            NonEmptyString.From(PlainString.From(internalMessage)),
            NonEmptyString.From(PlainString.From(externalMessageAr)),
            NonEmptyString.From(PlainString.From(fixMessageAr)),
            cause);

    /// <summary>ACC-001 — snapshot store unreachable.</summary>
    public static DomainError SnapshotUnavailable(Exception? cause = null) =>
        Make(
            CodeSnapshotUnavailable,
            "The entitlement/quota snapshot store is unavailable.",
            "تعذّر الوصول إلى مخزن الباقات وحدود الاستخدام حاليًا.",
            "تحقّق من الاتصال أو أعد المحاولة بعد قليل.",
            cause);

    /// <summary>ACC-002 — snapshot payload corrupt or unparseable.</summary>
    public static DomainError SnapshotCorrupt(Exception? cause = null) =>
        Make(
            CodeSnapshotCorrupt,
            "The entitlement/quota snapshot payload is corrupt.",
            "بيانات لقطة الباقة المحفوظة تالفة ولا يمكن قراءتها.",
            "تم الاحتفاظ بالملف للتشخيص؛ حدّث الاتصال لإعادة جلب اللقطة.",
            cause);

    /// <summary>ACC-003 — plan tier referenced by the snapshot is unknown.</summary>
    public static DomainError PlanUnknown(Exception? cause = null) =>
        Make(
            CodePlanUnknown,
            "The snapshot references an unknown plan tier.",
            "تشير اللقطة إلى باقة غير معروفة.",
            "حدّث التطبيق أو راجع إعدادات الباقة في لوحة التحكم.",
            cause);

    /// <summary>ACC-004 — quota metering window is invalid (start &gt;= reset).</summary>
    public static DomainError QuotaWindowInvalid(Exception? cause = null) =>
        Make(
            CodeQuotaWindowInvalid,
            "The quota snapshot window is invalid.",
            "نافذة قياس حد الاستخدام غير صالحة.",
            "تحقّق من ضبط الوقت وأعد تحديث اللقطة.",
            cause);

    /// <summary>ACC-005 — subject identity cannot be resolved.</summary>
    public static DomainError SubjectUnknown(Exception? cause = null) =>
        Make(
            CodeSubjectUnknown,
            "The subject identity cannot be resolved.",
            "تعذّر تحديد هوية الحساب المطلوب.",
            "سجّل الدخول مجددًا أو تحقّق من معرّف العميل.",
            cause);

    /// <summary>ACC-006 — remote billing/quota provider unreachable.</summary>
    public static DomainError ProviderUnreachable(Exception? cause = null) =>
        Make(
            CodeProviderUnreachable,
            "The remote billing/quota provider is unreachable.",
            "تعذّر الاتصال بخدمة الباقات والحدود.",
            "تحقّق من اتصال الشبكة؛ سيتم استخدام آخر لقطة صالحة إن توفّرت.",
            cause);

    /// <summary>ACC-007 — snapshot is stale beyond the allowed grace window.</summary>
    public static DomainError SnapshotStale(Exception? cause = null) =>
        Make(
            CodeSnapshotStale,
            "The snapshot is stale beyond the allowed grace window.",
            "انتهت صلاحية بيانات الباقة المحفوظة محليًا.",
            "اتصل بالإنترنت لتحديث حالة الباقة وحدود الاستخدام.",
            cause);

    /// <summary>ACC-008 — internal snapshot pipeline failure.</summary>
    public static DomainError Internal(Exception? cause = null) =>
        Make(
            CodeInternal,
            "An internal snapshot pipeline failure occurred.",
            "حدث خطأ داخلي أثناء معالجة بيانات الوصول.",
            "أعد المحاولة، وإذا تكرّر الخطأ راجع سجل الأعطال.",
            cause);
}
