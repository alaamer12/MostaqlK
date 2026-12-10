using MostaqlK.Core;
using MostaqlK.Core.Sources;

namespace MostaqlK.Services.Pipeline.WorkerPool;

/// <summary>
/// Error factory for <see cref="EnrichmentWorker"/> permanent-failure outcomes. Codes use
/// the "ENRICH" domain (see <see cref="ErrorCodeRegistry"/>).
/// </summary>
public static class EnrichErrors
{
    public static DomainError MaxAttemptsExhausted(SourceProjectId projectId, int attempts, DomainError lastError) => new(
        Code: "ENRICH-001",
        InternalMessage: $"Project {projectId.Source.ToString()}/{projectId.ProjectId} failed enrichment after {attempts} attempts. Last error: {lastError.InternalMessage}",
        ExternalMessage: "تعذر جلب تفاصيل المشروع بعد عدة محاولات.",
        FixMessage: "تم حفظ المشروع كفشل نهائي في قائمة الانتظار؛ راجع سجل الأحداث قبل إعادة المحاولة.",
        Cause: lastError.Cause);

    /// <summary>
    /// An exception escaping the whole per-project block in <c>EnrichmentWorker.RunAsync</c>
    /// (not a failing <c>Result</c>). The worker logs this and moves on to the next project
    /// instead of ending its loop.
    /// </summary>
    public static DomainError Unexpected(SourceProjectId projectId, Exception cause) => new(
        Code: "ENRICH-002",
        InternalMessage: $"Unexpected exception while enriching project {projectId.Source.ToString()}/{projectId.ProjectId}: {cause.Message}",
        ExternalMessage: "حدث خطأ غير متوقع أثناء معالجة أحد المشاريع.",
        FixMessage: "تم حفظ المشروع كمحاولة قابلة لإعادة التشغيل؛ راجع سجل الأحداث للتفاصيل.",
        Cause: cause);
}
