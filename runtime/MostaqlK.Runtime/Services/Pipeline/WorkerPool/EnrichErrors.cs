using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline.WorkerPool;

/// <summary>
/// Error factory for <see cref="EnrichmentWorker"/> permanent-failure outcomes. Codes use
/// the "ENRICH" domain (see <see cref="ErrorCodeRegistry"/>).
/// </summary>
public static class EnrichErrors
{
    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    public static DomainError MaxAttemptsExhausted(SourceProjectId projectId, PositiveInt attempts, DomainError lastError) => new(
        Code: Text("ENRICH-001"),
        InternalMessage: Text($"Project {projectId.Source.ToString()}/{projectId.ProjectId} failed enrichment after {attempts.Value} attempts. Last error: {lastError.InternalMessage.Value}"),
        ExternalMessage: Text("تعذر جلب تفاصيل المشروع بعد عدة محاولات."),
        FixMessage: Text("تم حفظ المشروع كفشل نهائي في قائمة الانتظار؛ راجع سجل الأحداث قبل إعادة المحاولة."),
        Cause: lastError.Cause);

    /// <summary>
    /// An exception escaping the whole per-project block in <c>EnrichmentWorker.RunAsync</c>
    /// (not a failing <c>Result</c>). The worker logs this and moves on to the next project
    /// instead of ending its loop.
    /// </summary>
    public static DomainError Unexpected(SourceProjectId projectId, Exception cause) => new(
        Code: Text("ENRICH-002"),
        InternalMessage: Text($"Unexpected exception while enriching project {projectId.Source.ToString()}/{projectId.ProjectId}: {cause.Message}"),
        ExternalMessage: Text("حدث خطأ غير متوقع أثناء معالجة أحد المشاريع."),
        FixMessage: Text("تم حفظ المشروع كمحاولة قابلة لإعادة التشغيل؛ راجع سجل الأحداث للتفاصيل."),
        Cause: cause);

    /// <summary>
    /// An exception escaping pool startup for <paramref name="source"/>.
    /// </summary>
    public static DomainError Unexpected(SourceId source, Exception cause) => new(
        Code: Text("ENRICH-002"),
        InternalMessage: Text($"Unexpected exception in enrichment worker pool for '{source}': {cause.Message}"),
        ExternalMessage: Text("حدث خطأ غير متوقع أثناء تشغيل معالجة المشاريع."),
        FixMessage: Text("راجع سجل الأحداث للتفاصيل."),
        Cause: cause);

    /// <summary>
    /// The detail page was reachable and parsed, but the source contract gate rejected it —
    /// a required detail field stayed unresolved (<see cref="MostaqlK.Models.ProjectDetails.EnrichmentStatus"/>
    /// is <c>Failed</c>). Terminal by design: retrying the same markup cannot produce the
    /// missing fact, so the row is kept inspectable instead of looping the backlog.
    /// </summary>
    public static DomainError DetailsIncomplete(SourceProjectId projectId) => new(
        Code: Text("ENRICH-003"),
        InternalMessage: Text($"Project {projectId.Source.ToString()}/{projectId.ProjectId} detail parse failed the required-field contract."),
        ExternalMessage: Text("لم تكتمل تفاصيل المشروع من المصدر."),
        FixMessage: Text("حُفظت البيانات المتاحة وحالة الفشل للمعاينة؛ أعد المحاولة بعد تغيير صفحة المصدر."));
}
