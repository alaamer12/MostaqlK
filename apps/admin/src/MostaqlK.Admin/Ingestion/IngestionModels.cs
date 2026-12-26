using MostaqlK.Core;
using MostaqlK.Core.ConfigBounds;
using MostaqlK.Core.Configuration;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using static MostaqlK.Admin.Analytics.TypedArgs;

namespace MostaqlK.Admin.Ingestion;

public enum IngestionWorkKind
{
    Enrichment,
    Lifecycle,
}

/// <summary>
/// Claim priority for an <c>admin_work_items</c> row. Ordering is intra-lane only:
/// an expedited item wins the next claim inside its lane but never bypasses the
/// DWRR lane scheduler or the source rate budget.
/// </summary>
public enum WorkPriority
{
    Normal = 0,
    Expedited = 1,
}

/// <summary>
/// Result of an operator- or instrument-initiated enrichment request against
/// <see cref="AdminIngestionStore.RequestEnrichmentAsync"/>.
/// </summary>
public enum EnrichmentRequestOutcome
{
    /// <summary>The work item was queued (or re-queued) for immediate processing.</summary>
    Requested,

    /// <summary>A live lease already holds the item; the in-flight run was left untouched.</summary>
    AlreadyRunning,

    /// <summary>No <c>admin_project_state</c> row exists for the project; it must be discovered first.</summary>
    ProjectUnknown,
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
    FencingToken FencingToken,
    UtcTimestamp StartedAtUtc,
    UtcTimestamp LeaseUntilUtc);

public sealed record WorkLease(
    WorkItemId WorkItemId,
    SourceId Source,
    SiteProjectId ProjectId,
    IngestionWorkKind Kind,
    WorkLane Lane,
    NonNegativeInt Attempt,
    FencingToken FencingToken,
    UtcTimestamp ObservedAtUtc,
    UtcTimestamp FirstObservedAtUtc,
    UtcTimestamp? ReopenedAtUtc,
    NonEmptyString? CurrentStatus,
    ProposalCount CurrentProposalCount,
    TrackingState TrackingState,
    NonNegativeInt UnchangedStreak,
    NonNegativeInt MissingCount);

public sealed record LifecycleDecision(
    TrackingState State,
    WorkLane Lane,
    NonNegativeDouble IntervalMinutes,
    UtcTimestamp? NextCheckAtUtc,
    NonNegativeInt UnchangedStreak,
    NonEmptyString? CloseReason = null);

public sealed record CommitOutcome(PlainBool Fenced, PlainBool EnrichmentFailed)
{
    public PlainBool Committed => !Fenced;
}

public sealed record DiscoveryBatchOutcome(
    NonNegativeInt Seen,
    NonNegativeInt New,
    NonNegativeInt Reopened,
    PlainBool Fenced = default);

public sealed record SourceOperationalSnapshot(
    SourceId Source,
    UtcTimestamp? LastDiscoveryAtUtc,
    UtcTimestamp? LastSuccessAtUtc,
    FailureCode? LastErrorCode,
    AuthMode AuthMode,
    NonNegativeDouble EffectiveRpm,
    UtcTimestamp? DiscoveryLeaseUntilUtc,
    NonNegativeInt QueueDepth);

public sealed record JobRunSnapshot(
    OperationId LogicalRunKey,
    NonEmptyString Kind,
    SourceId? Source,
    NonEmptyString? HangfireJobId,
    JobRunStatus Status,
    UtcTimestamp CreatedAtUtc,
    FailureCode? ErrorCode);

public sealed record JobRunLease(
    OperationId LogicalRunKey,
    FencingToken? FencingToken,
    PlainBool CanExecute,
    JobRunStatus Status,
    UtcTimestamp CreatedAtUtc);

public interface IIngestionJobDispatcher
{
    public Task ExecutePipelineAsync(
        OperationId logicalRunKey,
        SourceId? source,
        NonEmptyString? hangfireJobId,
        CancellationToken cancellationToken);

    public Task ExecuteLifecycleAsync(
        OperationId logicalRunKey,
        SourceId? source,
        NonEmptyString? hangfireJobId,
        CancellationToken cancellationToken);
}

public static class IngestionErrors
{
    /// <summary>Admin surface-envelope RPM ceiling — the bound every source RPM resolves under (ADR-0021).</summary>
    private static readonly int AdminRpmCeiling = SurfaceConfigEnvelopes.Admin.Bounds
        .First(row => row.Key == SettingsKeys.MaxRequestsPerMinute).Bound.Max!.Value.Value;

    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    public static DomainError SourceUnknown(PlainString source) => new(
        Code: Text("INGEST-SOURCE-001"),
        InternalMessage: Text($"Source '{source.Value}' is not registered."),
        ExternalMessage: Text("المصدر غير معروف."),
        FixMessage: Text("اختر مصدراً مسجلاً ثم حاول مرة أخرى."));

    public static DomainError SourceIdentityMismatch(SourceId expected, SourceId actual) => new(
        Code: Text("INGEST-SOURCE-002"),
        InternalMessage: Text($"Source service returned '{actual.ToString()}' while processing '{expected.ToString()}'."),
        ExternalMessage: Text("أعاد المصدر بيانات لهوية مختلفة."),
        FixMessage: Text("راجع سجل المصدر؛ تم إيقاف هذه المحاولة دون حفظ بيانات مزيفة."));

    public static DomainError SessionRequired(SourceId source) => new(
        Code: Text("INGEST-SESSION-001"),
        InternalMessage: Text($"Source '{source.ToString()}' requires an authorized session for full enrichment."),
        ExternalMessage: Text("يلزم جلسة مصرح بها لإكمال جلب التفاصيل."),
        FixMessage: Text("احفظ ملف جلسة صالحاً لهذا المصدر ثم أعد المحاولة."));

    public static DomainError ReadinessFailed(Exception cause) => new(
        Code: Text("INGEST-READY-001"),
        InternalMessage: Text("Source readiness failed before network access."),
        ExternalMessage: Text("لم تكتمل تهيئة المصادر بعد."),
        FixMessage: Text("راجع سجل بدء التشغيل قبل إعادة المحاولة."),
        Cause: cause);

    public static DomainError DiscoveryFailed(Exception cause) => new(
        Code: Text("INGEST-DISCOVERY-001"),
        InternalMessage: Text("Admin discovery failed."),
        ExternalMessage: Text("تعذر جلب قائمة المشاريع."),
        FixMessage: Text("ستبقى البيانات السابقة محفوظة وستتم إعادة المحاولة."),
        Cause: cause);

    public static DomainError DiscoveryLeaseLost() => new(
        Code: Text("INGEST-DISCOVERY-002"),
        InternalMessage: Text("The discovery fencing token no longer owns the source lease."),
        ExternalMessage: Text("انتهت صلاحية محاولة الاكتشاف ولم تُحفظ نتيجتها."),
        FixMessage: Text("ستتم إعادة الجدولة تلقائياً دون إعادة تشغيل الدورة القديمة."));

    public static DomainError EnrichmentFailed(Exception cause) => new(
        Code: Text("INGEST-ENRICH-001"),
        InternalMessage: Text("Admin enrichment failed."),
        ExternalMessage: Text("تعذر جلب تفاصيل المشروع."),
        FixMessage: Text("حُفظت محاولة قابلة لإعادة التشغيل ولم تُحذف بيانات المشروع."),
        Cause: cause);

    public static DomainError DetailsIncomplete() => new(
        Code: Text("INGEST-ENRICH-002"),
        InternalMessage: Text("The source returned a summary without complete detail facts."),
        ExternalMessage: Text("لم تكتمل تفاصيل المشروع من المصدر."),
        FixMessage: Text("حُفظت الملخصات المتاحة كفشل نهائي قابل للفحص."));

    public static DomainError RateBudgetExhausted() => new(
        Code: Text("INGEST-RATE-001"),
        InternalMessage: Text("The source's reserved discovery budget leaves no detail-request budget."),
        ExternalMessage: Text("ميزانية الطلبات الحالية مخصصة للاكتشاف."),
        FixMessage: Text($"ارفع ميزانية المصدر صراحةً ضمن سقف {AdminRpmCeiling} طلباً في الدقيقة لتمكين جلب التفاصيل."));

    public static DomainError Cancelled() => new(
        Code: Text("INGEST-CANCEL-001"),
        InternalMessage: Text("Ingestion work was cancelled and its lease was released."),
        ExternalMessage: Text("تم إيقاف العمل بأمان."));

    public static DomainError Paused() => new(
        Code: Text("INGEST-PAUSE-001"),
        InternalMessage: Text("Ingestion was paused before network access."),
        ExternalMessage: Text("خط الأنابيب متوقف."));

    public static DomainError Disabled() => new(
        Code: Text("INGEST-DISABLED-001"),
        InternalMessage: Text("The source is disabled; no network request was made."),
        ExternalMessage: Text("المصدر معطل."));

    public static DomainError PersistenceFailed(Exception cause) => new(
        Code: Text("INGEST-STORE-001"),
        InternalMessage: Text("The Admin operational store rejected an ingestion operation."),
        ExternalMessage: Text("تعذر حفظ حالة خط الأنابيب."),
        FixMessage: Text("لم تُحذف البيانات؛ راجع مساحة القرص وسجل قاعدة البيانات."),
        Cause: cause);

    public static DomainError EnqueueFailed(Exception cause) => new(
        Code: Text("INGEST-JOB-001"),
        InternalMessage: Text("Hangfire rejected the manual pipeline job."),
        ExternalMessage: Text("تعذر جدولة تشغيل خط الأنابيب."),
        FixMessage: Text("تم حفظ مرجع العملية لكن لم يتم إدراجها في Hangfire."),
        Cause: cause);

    public static DomainError AuditFailed(Exception? cause = null) => new(
        Code: Text("INGEST-AUDIT-001"),
        InternalMessage: Text("The command could not obtain its required audit record."),
        ExternalMessage: Text("The command could not be fully audited. Verify the resulting state before retrying."),
        FixMessage: Text("راجع صحة مخزن البيانات وسجل التدقيق."),
        Cause: cause);

    public static DomainError LastEnabledSource() => new(
        Code: Text("INGEST-SOURCE-003"),
        InternalMessage: Text("The last enabled source cannot be disabled."),
        ExternalMessage: Text("يجب إبقاء مصدر واحد على الأقل مفعّلاً."),
        FixMessage: Text("فعّل مصدراً آخر قبل تعطيل هذا المصدر."));
}
