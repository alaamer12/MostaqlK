using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Infrastructure.Http;

/// <summary>
/// Error factory for the transport ladder (<c>Requests</c>/<c>Cffi</c>/<c>Custom</c>/<c>Auto</c>).
/// Codes use the "TR" domain (see <see cref="ErrorCodeRegistry"/>). Callers choose
/// <c>Throw</c> for programmer-contract violations (<c>TR-001</c>/<c>TR-002</c>) and
/// <c>Result.Err</c> for runtime transport failures.
/// </summary>
public static class TransportErrors
{
    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    /// <summary><c>TR-001</c> — <see cref="TransportTier.Custom"/> declared without a valid <see cref="TransportPluginKey"/> (Throw).</summary>
    public static DomainError MissingCustomPluginKey(TransportRequirement requirement) => new(
        Code: Text("TR-001"),
        InternalMessage: Text($"Transport tier 'custom' requires a valid CustomPluginKey; got '{requirement.CustomPluginKey}'."),
        ExternalMessage: Text("إعدادات النقل المخصصة غير مكتملة."),
        FixMessage: Text("حدد مفتاح إضافة نقل صالحاً أو أعد المستوى إلى Requests/Auto."));

    /// <summary><c>TR-002</c> — two plugins claim the same <see cref="TransportPluginKey"/> (Throw).</summary>
    public static DomainError DuplicateCustomPluginKey(TransportPluginKey key) => new(
        Code: Text("TR-002"),
        InternalMessage: Text($"Duplicate transport plugin key '{key}'."),
        ExternalMessage: Text("تعارض في إضافات النقل المسجلة."),
        FixMessage: Text("أزل إحدى الإضافات المكررة من سجل النقل."));

    /// <summary><c>TR-003</c> — <c>Cffi</c> unavailable under <c>Auto</c>; ladder stays on <c>Requests</c> (Warning, non-fatal).</summary>
    public static DomainError CffiUnavailableUnderAuto() => new(
        Code: Text("TR-003"),
        InternalMessage: Text("ICffiHttpEngine is unavailable; Auto ladder degrades to Requests-only."),
        ExternalMessage: Text("محرك المتصفح غير متاح؛ سيتم استخدام الاتصال العادي."));

    /// <summary><c>TR-004</c> — mandatory <c>Cffi</c> requested but <c>ICffiHttpEngine</c> unavailable on this host (<c>Result.Err</c>).</summary>
    public static DomainError MandatoryCffiUnavailable() => new(
        Code: Text("TR-004"),
        InternalMessage: Text("Transport tier 'cffi' is mandatory but ICffiHttpEngine is unavailable on this host."),
        ExternalMessage: Text("محرك المتصفح المطلوب غير متوفر على هذا الجهاز."),
        FixMessage: Text("ثبّت مكونات المحرك أو أعد مستوى النقل إلى Auto/Requests."));

    /// <summary><c>TR-005</c> — TLS/WAF block classified as <see cref="TransportSignalKind.TlsOrWafBlocked"/> (<c>Result.Err</c>).</summary>
    public static DomainError TlsOrWafBlocked(HttpUrl url, NonEmptyString siteName) => new(
        Code: Text("TR-005"),
        InternalMessage: Text($"Request to '{url}' blocked by TLS/WAF fingerprinting."),
        ExternalMessage: Text($"حظر موقع {siteName} طلب الاتصال الآلي."),
        FixMessage: Text("تعذر تجاوز حماية الموقع عبر مستوى النقل الحالي؛ فعّل التصعيد إلى محرك المتصفح أو حاول لاحقاً."));

    /// <summary><c>TR-006</c> — <c>ICffiHttpEngine</c> adapter failure (<c>Result.Err</c>).</summary>
    public static DomainError CffiEngineFailure(Exception cause, NonEmptyString siteName) => new(
        Code: Text("TR-006"),
        InternalMessage: Text($"ICffiHttpEngine request failed: {cause.Message}"),
        ExternalMessage: Text($"فشل الاتصال عبر محرك المتصفح بموقع {siteName}."),
        Cause: cause);

    /// <summary><c>TR-007</c> — SSRF/redirect/HTTPS-downgrade security violation; never retried (<c>Result.Err</c>).</summary>
    public static DomainError SecurityViolation(NonEmptyString rawTarget, NonEmptyString detail) => new(
        Code: Text("TR-007"),
        InternalMessage: Text($"Security violation for '{rawTarget}': {detail}."),
        ExternalMessage: Text("تم رفض طلب غير آمن."),
        FixMessage: Text("راجع إعدادات مصدر البيانات."));

    /// <summary><c>TR-008</c> — response body exceeded the 8 MiB cap (<c>Result.Err</c>).</summary>
    public static DomainError ResponseTooLarge(HttpUrl url, ByteSize bytesRead) => new(
        Code: Text("TR-008"),
        InternalMessage: Text($"Response from '{url}' exceeded the 8 MiB cap ({bytesRead.Primitive.Value} bytes read)."),
        ExternalMessage: Text("حجم الاستجابة أكبر من الحد المسموح."),
        FixMessage: Text("حاول مرة أخرى لاحقاً أو راجع إعدادات المصدر."));

    /// <summary><c>TR-009</c> — transport ladder budget guard denied the attempt (<c>Result.Err</c>).</summary>
    public static DomainError BudgetExhausted(LadderRuleId ruleId) => new(
        Code: Text("TR-009"),
        InternalMessage: Text($"Transport budget guard '{ruleId}' denied the attempt."),
        ExternalMessage: Text("انتهت ميزانية طلبات النقل للوقت الحالي."),
        FixMessage: Text("انتظر قليلاً ثم أعد المحاولة."));
}
