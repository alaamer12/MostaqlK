using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;

namespace MostaqlK.Admin.Ingestion;

public enum IngestionWorkKind
{
    Enrichment,
    Lifecycle,
}

public enum TrackingState
{
    Active,
    DormantTail,
    PostCloseAudit,
    CompletionWatcher,
    Settled,
}

public sealed record DiscoveryLease(
    SourceId Source,
    string FencingToken,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset LeaseUntilUtc);

public sealed record WorkLease(
    long WorkItemId,
    SourceId Source,
    long ProjectId,
    IngestionWorkKind Kind,
    int Lane,
    int Attempt,
    string FencingToken,
    DateTimeOffset ObservedAtUtc,
    DateTimeOffset FirstObservedAtUtc,
    DateTimeOffset? ReopenedAtUtc,
    string? CurrentStatus,
    int CurrentProposalCount,
    TrackingState TrackingState,
    int UnchangedStreak,
    int MissingCount);

public sealed record LifecycleDecision(
    TrackingState State,
    int Lane,
    double IntervalMinutes,
    DateTimeOffset? NextCheckAtUtc,
    int UnchangedStreak,
    string? CloseReason = null);

public sealed record CommitOutcome(bool Fenced, bool EnrichmentFailed)
{
    public bool Committed => !Fenced;
}

public sealed record DiscoveryBatchOutcome(int Seen, int New, int Reopened, bool Fenced = false);

public sealed record SourceOperationalSnapshot(
    SourceId Source,
    DateTimeOffset? LastDiscoveryAtUtc,
    DateTimeOffset? LastSuccessAtUtc,
    string? LastErrorCode,
    string AuthMode,
    double EffectiveRpm,
    DateTimeOffset? DiscoveryLeaseUntilUtc,
    int QueueDepth);

public sealed record JobRunSnapshot(
    string LogicalRunKey,
    string Kind,
    string? Source,
    string? HangfireJobId,
    string Status,
    DateTimeOffset CreatedAtUtc,
    string? ErrorCode);

public sealed record JobRunLease(
    string LogicalRunKey,
    string FencingToken,
    bool CanExecute,
    string Status,
    DateTimeOffset CreatedAtUtc);

public interface IIngestionJobDispatcher
{
    public Task ExecutePipelineAsync(
        string logicalRunKey,
        string? source,
        string? hangfireJobId,
        CancellationToken cancellationToken);

    public Task ExecuteLifecycleAsync(
        string logicalRunKey,
        string? source,
        string? hangfireJobId,
        CancellationToken cancellationToken);
}

public static class IngestionErrors
{
    public static DomainError SourceUnknown(string source) => new(
        Code: "INGEST-SOURCE-001",
        InternalMessage: $"Source '{source}' is not registered.",
        ExternalMessage: "المصدر غير معروف.",
        FixMessage: "اختر مصدراً مسجلاً ثم حاول مرة أخرى.");

    public static DomainError SourceIdentityMismatch(SourceId expected, SourceId actual) => new(
        Code: "INGEST-SOURCE-002",
        InternalMessage: $"Source service returned '{actual.ToString()}' while processing '{expected.ToString()}'.",
        ExternalMessage: "أعاد المصدر بيانات لهوية مختلفة.",
        FixMessage: "راجع سجل المصدر؛ تم إيقاف هذه المحاولة دون حفظ بيانات مزيفة.");

    public static DomainError SessionRequired(SourceId source) => new(
        Code: "INGEST-SESSION-001",
        InternalMessage: $"Source '{source.ToString()}' requires an authorized session for full enrichment.",
        ExternalMessage: "يلزم جلسة مصرح بها لإكمال جلب التفاصيل.",
        FixMessage: "احفظ ملف جلسة صالحاً لهذا المصدر ثم أعد المحاولة.");

    public static DomainError ReadinessFailed(Exception cause) => new(
        Code: "INGEST-READY-001",
        InternalMessage: "Source readiness failed before network access.",
        ExternalMessage: "لم تكتمل تهيئة المصادر بعد.",
        FixMessage: "راجع سجل بدء التشغيل قبل إعادة المحاولة.",
        Cause: cause);

    public static DomainError DiscoveryFailed(Exception cause) => new(
        Code: "INGEST-DISCOVERY-001",
        InternalMessage: "Admin discovery failed.",
        ExternalMessage: "تعذر جلب قائمة المشاريع.",
        FixMessage: "ستبقى البيانات السابقة محفوظة وستتم إعادة المحاولة.",
        Cause: cause);

    public static DomainError DiscoveryLeaseLost() => new(
        Code: "INGEST-DISCOVERY-002",
        InternalMessage: "The discovery fencing token no longer owns the source lease.",
        ExternalMessage: "انتهت صلاحية محاولة الاكتشاف ولم تُحفظ نتيجتها.",
        FixMessage: "ستتم إعادة الجدولة تلقائياً دون إعادة تشغيل الدورة القديمة.");

    public static DomainError EnrichmentFailed(Exception cause) => new(
        Code: "INGEST-ENRICH-001",
        InternalMessage: "Admin enrichment failed.",
        ExternalMessage: "تعذر جلب تفاصيل المشروع.",
        FixMessage: "حُفظت محاولة قابلة لإعادة التشغيل ولم تُحذف بيانات المشروع.",
        Cause: cause);

    public static DomainError DetailsIncomplete() => new(
        Code: "INGEST-ENRICH-002",
        InternalMessage: "The source returned a summary without complete detail facts.",
        ExternalMessage: "لم تكتمل تفاصيل المشروع من المصدر.",
        FixMessage: "حُفظت الملخصات المتاحة كفشل نهائي قابل للفحص.");

    public static DomainError RateBudgetExhausted() => new(
        Code: "INGEST-RATE-001",
        InternalMessage: "The source's reserved discovery budget leaves no detail-request budget.",
        ExternalMessage: "ميزانية الطلبات الحالية مخصصة للاكتشاف.",
        FixMessage: "ارفع ميزانية المصدر صراحةً ضمن سقف 28 طلباً في الدقيقة لتمكين جلب التفاصيل.");

    public static DomainError Cancelled() => new(
        Code: "INGEST-CANCEL-001",
        InternalMessage: "Ingestion work was cancelled and its lease was released.",
        ExternalMessage: "تم إيقاف العمل بأمان.");

    public static DomainError Paused() => new(
        Code: "INGEST-PAUSE-001",
        InternalMessage: "Ingestion was paused before network access.",
        ExternalMessage: "خط الأنابيب متوقف.");

    public static DomainError Disabled() => new(
        Code: "INGEST-DISABLED-001",
        InternalMessage: "The source is disabled; no network request was made.",
        ExternalMessage: "المصدر معطل.");

    public static DomainError PersistenceFailed(Exception cause) => new(
        Code: "INGEST-STORE-001",
        InternalMessage: "The Admin operational store rejected an ingestion operation.",
        ExternalMessage: "تعذر حفظ حالة خط الأنابيب.",
        FixMessage: "لم تُحذف البيانات؛ راجع مساحة القرص وسجل قاعدة البيانات.",
        Cause: cause);

    public static DomainError EnqueueFailed(Exception cause) => new(
        Code: "INGEST-JOB-001",
        InternalMessage: "Hangfire rejected the manual pipeline job.",
        ExternalMessage: "تعذر جدولة تشغيل خط الأنابيب.",
        FixMessage: "تم حفظ مرجع العملية لكن لم يتم إدراجها في Hangfire.",
        Cause: cause);

    public static DomainError AuditFailed(Exception? cause = null) => new(
        Code: "INGEST-AUDIT-001",
        InternalMessage: "The command could not obtain its required audit record.",
        ExternalMessage: "The command could not be fully audited. Verify the resulting state before retrying.",
        FixMessage: "راجع صحة مخزن البيانات وسجل التدقيق.",
        Cause: cause);

    public static DomainError LastEnabledSource() => new(
        Code: "INGEST-SOURCE-003",
        InternalMessage: "The last enabled source cannot be disabled.",
        ExternalMessage: "يجب إبقاء مصدر واحد على الأقل مفعّلاً.",
        FixMessage: "فعّل مصدراً آخر قبل تعطيل هذا المصدر.");
}
