using MostaqlK.Core;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Background;

/// <summary>
/// Domain error factory for mobile background polling and notification service operations.
/// Every error carries an Arabic <see cref="DomainError.ExternalMessage"/> and actionable
/// <see cref="DomainError.FixMessage"/> for direct display in the Mobile settings UI.
/// </summary>
public static class BackgroundErrors
{
    /// <summary>OS context or scheduler service is unavailable.</summary>
    public static DomainError ServiceUnavailable(PlainString operation, Exception? cause = null) => new(
        Code: NonEmptyString.From(PlainString.From("BG-001")),
        InternalMessage: NonEmptyString.From(PlainString.From($"Background service unavailable during {operation.Value}.")),
        ExternalMessage: NonEmptyString.From(PlainString.From("تعذر الوصول إلى خدمة المراقبة في الخلفية على هذا الجهاز.")),
        FixMessage: NonEmptyString.From(PlainString.From("أعد فتح التطبيق وحاول مرة أخرى.")),
        Cause: cause);

    /// <summary>Failed to start, stop, or schedule the background polling mechanism.</summary>
    public static DomainError SyncFailed(PlainString operation, Exception cause) => new(
        Code: NonEmptyString.From(PlainString.From("BG-002")),
        InternalMessage: NonEmptyString.From(PlainString.From($"Background polling {operation.Value} failed: {cause.Message}")),
        ExternalMessage: NonEmptyString.From(PlainString.From("تعذر تحديث حالة المراقبة في الخلفية.")),
        FixMessage: NonEmptyString.From(PlainString.From("تأكد من صلاحيات الإشعارات وإعدادات البطارية ثم حاول مرة أخرى.")),
        Cause: cause);

    /// <summary>Requested battery optimization exemption could not be launched.</summary>
    public static DomainError BatteryExemptionFailed(Exception cause) => new(
        Code: NonEmptyString.From(PlainString.From("BG-003")),
        InternalMessage: NonEmptyString.From(PlainString.From($"Failed to open battery optimization exemption dialog: {cause.Message}")),
        ExternalMessage: NonEmptyString.From(PlainString.From("تعذر فتح إعدادات استثناء البطارية تلقائياً.")),
        FixMessage: NonEmptyString.From(PlainString.From("افتح إعدادات الهاتف ← التطبيقات ← البطارية ← اختر بدون قيود.")),
        Cause: cause);

    /// <summary>Requested mode is unsupported on this OS (e.g. persistent FGS on iOS).</summary>
    public static DomainError ModeUnsupported(NonEmptyString reasonAr) => new(
        Code: NonEmptyString.From(PlainString.From("BG-004")),
        InternalMessage: NonEmptyString.From(PlainString.From("Requested MobileBackgroundMode is not supported by this OS.")),
        ExternalMessage: reasonAr,
        FixMessage: NonEmptyString.From(PlainString.From("سيتم استخدام الوضع المتوافق مع النظام تلقائياً.")));
}
