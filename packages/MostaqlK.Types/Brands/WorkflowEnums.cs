using System.Text.Json;
using System.Text.Json.Serialization;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Closed DWRR scheduling lane enum for ingestion work items.
/// </summary>
[JsonConverter(typeof(WorkLaneJsonConverter))]
public enum WorkLane
{
    /// <summary>Lane 1 — newly discovered project enrichment.</summary>
    Discovery = 1,

    /// <summary>Lane 2 — warm active-project lifecycle polling.</summary>
    Warm = 2,

    /// <summary>Lane 3 — cold dormant-tail or completion watcher checks.</summary>
    Cold = 3,
}

/// <summary>Wire and integer conversions for <see cref="WorkLane"/>.</summary>
public static class WorkLaneExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier.</summary>
    public static LowercaseString ToWire(this WorkLane lane) => lane switch
    {
        WorkLane.Discovery => LowercaseString.FromNormalized(PlainString.From("discovery")),
        WorkLane.Warm => LowercaseString.FromNormalized(PlainString.From("warm")),
        WorkLane.Cold => LowercaseString.FromNormalized(PlainString.From("cold")),
        _ => throw new ArgumentOutOfRangeException(nameof(lane), lane, "Unknown WorkLane value."),
    };

    /// <summary>Returns the 1-based SQLite lane integer (<c>1</c>, <c>2</c>, or <c>3</c>).</summary>
    public static PositiveInt ToLaneNumber(this WorkLane lane) =>
        PositiveInt.From(PlainInt.From((int)lane));

    /// <summary>Parses a SQLite integer lane value into a defined <see cref="WorkLane"/>.</summary>
    public static WorkLane FromLaneNumber(PositiveInt number) => number.Value switch
    {
        1 => WorkLane.Discovery,
        2 => WorkLane.Warm,
        3 => WorkLane.Cold,
        _ => throw new ArgumentOutOfRangeException(nameof(number), number.Value, "Unknown WorkLane number."),
    };

    /// <summary>Attempts to parse a wire name into <see cref="WorkLane"/>.</summary>
    public static bool TryParse(PlainString raw, out WorkLane lane) =>
        EnumPrimitives.TryParse(raw, out lane);

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static WorkLane ParseOrDefault(PlainString raw, WorkLane fallback = WorkLane.Discovery) =>
        EnumPrimitives.TryParseOrDefault(raw, fallback);
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="WorkLane"/> as its wire name.</summary>
public sealed class WorkLaneJsonConverter : CanonicalBrandJsonConverter<WorkLane>
{
    /// <inheritdoc />
    protected override WorkLane ParseFromJson(PlainString raw) =>
        WorkLaneExtensions.TryParse(raw, out WorkLane parsed)
            ? parsed
            : throw new JsonException($"Invalid WorkLane '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(WorkLane value) => value.ToWire();
}

/// <summary>
/// Closed Admin dashboard export file format enum.
/// </summary>
[JsonConverter(typeof(ExportFormatJsonConverter))]
public enum ExportFormat
{
    /// <summary>Comma-separated values (<c>csv</c>).</summary>
    Csv,

    /// <summary>Apache Parquet column archive (<c>parquet</c>).</summary>
    Parquet,
}

/// <summary>Wire conversions for <see cref="ExportFormat"/>.</summary>
public static class ExportFormatExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier (<c>csv</c> or <c>parquet</c>).</summary>
    public static LowercaseString ToWire(this ExportFormat format) => format switch
    {
        ExportFormat.Csv => LowercaseString.FromNormalized(PlainString.From("csv")),
        ExportFormat.Parquet => LowercaseString.FromNormalized(PlainString.From("parquet")),
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown ExportFormat value."),
    };

    /// <summary>Attempts to parse <paramref name="raw"/> into an <see cref="ExportFormat"/>.</summary>
    public static bool TryParse(PlainString raw, out ExportFormat format) =>
        EnumPrimitives.TryParse(raw, out format);
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ExportFormat"/> as a flat lowercase string.</summary>
public sealed class ExportFormatJsonConverter : CanonicalBrandJsonConverter<ExportFormat>
{
    /// <inheritdoc />
    protected override ExportFormat ParseFromJson(PlainString raw) =>
        ExportFormatExtensions.TryParse(raw, out ExportFormat parsed)
            ? parsed
            : throw new JsonException($"Invalid ExportFormat '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(ExportFormat value) => value.ToWire();
}

/// <summary>
/// Closed source access/authentication mode enum.
/// </summary>
[JsonConverter(typeof(AuthModeJsonConverter))]
public enum AuthMode
{
    /// <summary>No session/credential configured yet (<c>unconfigured</c>).</summary>
    Unconfigured,

    /// <summary>Public anonymous crawling without session cookies (<c>anonymous</c>).</summary>
    Anonymous,

    /// <summary>Authenticated session cookies active (<c>authenticated</c>).</summary>
    Authenticated,
}

/// <summary>Wire conversions for <see cref="AuthMode"/>.</summary>
public static class AuthModeExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier.</summary>
    public static LowercaseString ToWire(this AuthMode mode) => mode switch
    {
        AuthMode.Unconfigured => LowercaseString.FromNormalized(PlainString.From("unconfigured")),
        AuthMode.Anonymous => LowercaseString.FromNormalized(PlainString.From("anonymous")),
        AuthMode.Authenticated => LowercaseString.FromNormalized(PlainString.From("authenticated")),
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown AuthMode value."),
    };

    /// <summary>Attempts to parse <paramref name="raw"/> into <see cref="AuthMode"/>.</summary>
    public static bool TryParse(PlainString raw, out AuthMode mode) =>
        EnumPrimitives.TryParse(raw, out mode);

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static AuthMode ParseOrDefault(PlainString raw, AuthMode fallback = AuthMode.Unconfigured) =>
        EnumPrimitives.TryParseOrDefault(raw, fallback);
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="AuthMode"/> as a flat lowercase string.</summary>
public sealed class AuthModeJsonConverter : CanonicalBrandJsonConverter<AuthMode>
{
    /// <inheritdoc />
    protected override AuthMode ParseFromJson(PlainString raw) =>
        AuthModeExtensions.TryParse(raw, out AuthMode parsed)
            ? parsed
            : throw new JsonException($"Invalid AuthMode '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(AuthMode value) => value.ToWire();
}

/// <summary>
/// Closed Admin dashboard response envelope status enum.
/// </summary>
[JsonConverter(typeof(EnvelopeStatusJsonConverter))]
public enum EnvelopeStatus
{
    /// <summary>Fresh complete data (<c>ok</c>).</summary>
    Ok,

    /// <summary>Query returned zero matching rows (<c>empty</c>).</summary>
    Empty,

    /// <summary>Response contains partial source data (<c>partial</c>).</summary>
    Partial,

    /// <summary>Projection data exceeds staleness SLA (<c>stale</c>).</summary>
    Stale,

    /// <summary>One or more subsystems degraded (<c>degraded</c>).</summary>
    Degraded,

    /// <summary>Analytics projection currently unavailable (<c>unavailable</c>).</summary>
    Unavailable,
}

/// <summary>Wire conversions for <see cref="EnvelopeStatus"/>.</summary>
public static class EnvelopeStatusExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier.</summary>
    public static LowercaseString ToWire(this EnvelopeStatus status) => status switch
    {
        EnvelopeStatus.Ok => LowercaseString.FromNormalized(PlainString.From("ok")),
        EnvelopeStatus.Empty => LowercaseString.FromNormalized(PlainString.From("empty")),
        EnvelopeStatus.Partial => LowercaseString.FromNormalized(PlainString.From("partial")),
        EnvelopeStatus.Stale => LowercaseString.FromNormalized(PlainString.From("stale")),
        EnvelopeStatus.Degraded => LowercaseString.FromNormalized(PlainString.From("degraded")),
        EnvelopeStatus.Unavailable => LowercaseString.FromNormalized(PlainString.From("unavailable")),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown EnvelopeStatus value."),
    };

    /// <summary>Attempts to parse <paramref name="raw"/> into <see cref="EnvelopeStatus"/>.</summary>
    public static bool TryParse(PlainString raw, out EnvelopeStatus status) =>
        EnumPrimitives.TryParse(raw, out status);
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="EnvelopeStatus"/> as a flat lowercase string.</summary>
public sealed class EnvelopeStatusJsonConverter : CanonicalBrandJsonConverter<EnvelopeStatus>
{
    /// <inheritdoc />
    protected override EnvelopeStatus ParseFromJson(PlainString raw) =>
        EnvelopeStatusExtensions.TryParse(raw, out EnvelopeStatus parsed)
            ? parsed
            : throw new JsonException($"Invalid EnvelopeStatus '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(EnvelopeStatus value) => value.ToWire();
}

/// <summary>
/// Closed Admin dashboard metric card severity/readiness status enum.
/// </summary>
[JsonConverter(typeof(MetricStatusJsonConverter))]
public enum MetricStatus
{
    /// <summary>Informational / baseline metric (<c>neutral</c>).</summary>
    Neutral,

    /// <summary>Healthy / nominal metric (<c>ok</c>).</summary>
    Ok,

    /// <summary>Healthy or sufficient-sample metric (<c>positive</c>).</summary>
    Positive,

    /// <summary>Attention or threshold warning (<c>warning</c>).</summary>
    Warning,

    /// <summary>Sample size below display floor (<c>insufficient</c>).</summary>
    Insufficient,

    /// <summary>Metric temporarily unavailable (<c>unavailable</c>).</summary>
    Unavailable,
}

/// <summary>Wire conversions for <see cref="MetricStatus"/>.</summary>
public static class MetricStatusExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier.</summary>
    public static LowercaseString ToWire(this MetricStatus status) => status switch
    {
        MetricStatus.Neutral => LowercaseString.FromNormalized(PlainString.From("neutral")),
        MetricStatus.Ok => LowercaseString.FromNormalized(PlainString.From("ok")),
        MetricStatus.Positive => LowercaseString.FromNormalized(PlainString.From("positive")),
        MetricStatus.Warning => LowercaseString.FromNormalized(PlainString.From("warning")),
        MetricStatus.Insufficient => LowercaseString.FromNormalized(PlainString.From("insufficient")),
        MetricStatus.Unavailable => LowercaseString.FromNormalized(PlainString.From("unavailable")),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown MetricStatus value."),
    };

    /// <summary>Attempts to parse <paramref name="raw"/> into <see cref="MetricStatus"/>.</summary>
    public static bool TryParse(PlainString raw, out MetricStatus status) =>
        EnumPrimitives.TryParse(raw, out status);
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="MetricStatus"/> as a flat lowercase string.</summary>
public sealed class MetricStatusJsonConverter : CanonicalBrandJsonConverter<MetricStatus>
{
    /// <inheritdoc />
    protected override MetricStatus ParseFromJson(PlainString raw) =>
        MetricStatusExtensions.TryParse(raw, out MetricStatus parsed)
            ? parsed
            : throw new JsonException($"Invalid MetricStatus '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(MetricStatus value) => value.ToWire();
}

/// <summary>
/// Closed background job lifecycle status enum.
/// </summary>
[JsonConverter(typeof(JobRunStatusJsonConverter))]
public enum JobRunStatus
{
    /// <summary>Enqueued and awaiting worker pickup (<c>queued</c>).</summary>
    Queued,

    /// <summary>Currently executing (<c>running</c>).</summary>
    Running,

    /// <summary>Finished without error (<c>succeeded</c>).</summary>
    Succeeded,

    /// <summary>Completed run record (<c>completed</c>).</summary>
    Completed,

    /// <summary>Finished with partial items processed (<c>partial</c>).</summary>
    Partial,

    /// <summary>Bypassed due to fence/precondition (<c>skipped</c>).</summary>
    Skipped,

    /// <summary>Terminated with failure (<c>failed</c>).</summary>
    Failed,

    /// <summary>Cancelled before completion (<c>cancelled</c>).</summary>
    Cancelled,
}

/// <summary>Wire conversions for <see cref="JobRunStatus"/>.</summary>
public static class JobRunStatusExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier.</summary>
    public static LowercaseString ToWire(this JobRunStatus status) => status switch
    {
        JobRunStatus.Queued => LowercaseString.FromNormalized(PlainString.From("queued")),
        JobRunStatus.Running => LowercaseString.FromNormalized(PlainString.From("running")),
        JobRunStatus.Succeeded => LowercaseString.FromNormalized(PlainString.From("succeeded")),
        JobRunStatus.Completed => LowercaseString.FromNormalized(PlainString.From("completed")),
        JobRunStatus.Partial => LowercaseString.FromNormalized(PlainString.From("partial")),
        JobRunStatus.Skipped => LowercaseString.FromNormalized(PlainString.From("skipped")),
        JobRunStatus.Failed => LowercaseString.FromNormalized(PlainString.From("failed")),
        JobRunStatus.Cancelled => LowercaseString.FromNormalized(PlainString.From("cancelled")),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown JobRunStatus value."),
    };

    /// <summary>Attempts to parse <paramref name="raw"/> into <see cref="JobRunStatus"/>.</summary>
    public static bool TryParse(PlainString raw, out JobRunStatus status) =>
        EnumPrimitives.TryParse(raw, out status);

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static JobRunStatus ParseOrDefault(PlainString raw, JobRunStatus fallback = JobRunStatus.Queued) =>
        EnumPrimitives.TryParseOrDefault(raw, fallback);
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="JobRunStatus"/> as a flat lowercase string.</summary>
public sealed class JobRunStatusJsonConverter : CanonicalBrandJsonConverter<JobRunStatus>
{
    /// <inheritdoc />
    protected override JobRunStatus ParseFromJson(PlainString raw) =>
        JobRunStatusExtensions.TryParse(raw, out JobRunStatus parsed)
            ? parsed
            : throw new JsonException($"Invalid JobRunStatus '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(JobRunStatus value) => value.ToWire();
}

/// <summary>
/// Closed Admin DuckDB maintenance command enum.
/// </summary>
[JsonConverter(typeof(MaintenanceOperationJsonConverter))]
public enum MaintenanceOperation
{
    /// <summary>Full projection rebuild (<c>rebuild</c>).</summary>
    Rebuild,

    /// <summary>Parquet partition archive compaction (<c>archive</c>).</summary>
    Archive,

    /// <summary>Incremental maintenance pass (<c>maintain</c>).</summary>
    Maintain,

    /// <summary>Rollup materialized summary refresh (<c>rollups</c>).</summary>
    Rollups,
}

/// <summary>Wire conversions for <see cref="MaintenanceOperation"/>.</summary>
public static class MaintenanceOperationExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier.</summary>
    public static LowercaseString ToWire(this MaintenanceOperation op) => op switch
    {
        MaintenanceOperation.Rebuild => LowercaseString.FromNormalized(PlainString.From("rebuild")),
        MaintenanceOperation.Archive => LowercaseString.FromNormalized(PlainString.From("archive")),
        MaintenanceOperation.Maintain => LowercaseString.FromNormalized(PlainString.From("maintain")),
        MaintenanceOperation.Rollups => LowercaseString.FromNormalized(PlainString.From("rollups")),
        _ => throw new ArgumentOutOfRangeException(nameof(op), op, "Unknown MaintenanceOperation value."),
    };

    /// <summary>Attempts to parse <paramref name="raw"/> into <see cref="MaintenanceOperation"/>.</summary>
    public static bool TryParse(PlainString raw, out MaintenanceOperation op) =>
        EnumPrimitives.TryParse(raw, out op);
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="MaintenanceOperation"/> as a flat lowercase string.</summary>
public sealed class MaintenanceOperationJsonConverter : CanonicalBrandJsonConverter<MaintenanceOperation>
{
    /// <inheritdoc />
    protected override MaintenanceOperation ParseFromJson(PlainString raw) =>
        MaintenanceOperationExtensions.TryParse(raw, out MaintenanceOperation parsed)
            ? parsed
            : throw new JsonException($"Invalid MaintenanceOperation '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(MaintenanceOperation value) => value.ToWire();
}

/// <summary>
/// Closed profile snapshot read failure category enum (<c>session_expired</c>, <c>waf_challenge</c>, <c>not_found</c>, <c>network</c>, <c>parse_empty</c>).
/// </summary>
[JsonConverter(typeof(ProfileReadErrorKindJsonConverter))]
public enum ProfileReadErrorKind
{
    /// <summary>Session cookie expired or unauthenticated redirect (<c>session_expired</c>).</summary>
    SessionExpired,

    /// <summary>Web application firewall / bot challenge (<c>waf_challenge</c>).</summary>
    WafChallenge,

    /// <summary>Profile page returned HTTP 404 or missing (<c>not_found</c>).</summary>
    NotFound,

    /// <summary>Transport / timeout / DNS / TLS failure (<c>network</c>).</summary>
    Network,

    /// <summary>HTML page loaded but extracted zero profile facts (<c>parse_empty</c>).</summary>
    ParseEmpty,
}

/// <summary>Snake-case wire conversions for <see cref="ProfileReadErrorKind"/>.</summary>
public static class ProfileReadErrorKindExtensions
{
    /// <summary>Returns the canonical lowercase snake_case wire string.</summary>
    public static LowercaseString ToWire(this ProfileReadErrorKind kind) => kind switch
    {
        ProfileReadErrorKind.SessionExpired => LowercaseString.FromNormalized(PlainString.From("session_expired")),
        ProfileReadErrorKind.WafChallenge => LowercaseString.FromNormalized(PlainString.From("waf_challenge")),
        ProfileReadErrorKind.NotFound => LowercaseString.FromNormalized(PlainString.From("not_found")),
        ProfileReadErrorKind.Network => LowercaseString.FromNormalized(PlainString.From("network")),
        ProfileReadErrorKind.ParseEmpty => LowercaseString.FromNormalized(PlainString.From("parse_empty")),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown ProfileReadErrorKind value."),
    };

    /// <summary>Attempts to parse a snake_case or enum-name string into <see cref="ProfileReadErrorKind"/>.</summary>
    public static bool TryParse(PlainString raw, out ProfileReadErrorKind kind)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            kind = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "session_expired":
                kind = ProfileReadErrorKind.SessionExpired;
                return true;
            case "waf_challenge":
                kind = ProfileReadErrorKind.WafChallenge;
                return true;
            case "not_found":
                kind = ProfileReadErrorKind.NotFound;
                return true;
            case "network":
                kind = ProfileReadErrorKind.Network;
                return true;
            case "parse_empty":
                kind = ProfileReadErrorKind.ParseEmpty;
                return true;
            default:
                return EnumPrimitives.TryParse(raw, out kind);
        }
    }
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ProfileReadErrorKind"/> as snake_case.</summary>
public sealed class ProfileReadErrorKindJsonConverter : CanonicalBrandJsonConverter<ProfileReadErrorKind>
{
    /// <inheritdoc />
    protected override ProfileReadErrorKind ParseFromJson(PlainString raw) =>
        ProfileReadErrorKindExtensions.TryParse(raw, out ProfileReadErrorKind parsed)
            ? parsed
            : throw new JsonException($"Invalid ProfileReadErrorKind '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(ProfileReadErrorKind value) => value.ToWire();
}

/// <summary>
/// Closed failure disposition enum replacing raw <c>bool terminal</c> flags on retry/enrichment error paths.
/// </summary>
[JsonConverter(typeof(FailureDispositionJsonConverter))]
public enum FailureDisposition
{
    /// <summary>Transient fault — item remains eligible for scheduled backoff retry (<c>retryable</c>).</summary>
    Retryable,

    /// <summary>Permanent fault — retries exhausted or resource missing (<c>terminal</c>).</summary>
    Terminal,
}

/// <summary>Wire conversions for <see cref="FailureDisposition"/>.</summary>
public static class FailureDispositionExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier (<c>retryable</c> or <c>terminal</c>).</summary>
    public static LowercaseString ToWire(this FailureDisposition disposition) => disposition switch
    {
        FailureDisposition.Retryable => LowercaseString.FromNormalized(PlainString.From("retryable")),
        FailureDisposition.Terminal => LowercaseString.FromNormalized(PlainString.From("terminal")),
        _ => throw new ArgumentOutOfRangeException(nameof(disposition), disposition, "Unknown FailureDisposition value."),
    };

    /// <summary>Indicates whether <paramref name="disposition"/> is <see cref="FailureDisposition.Terminal"/>.</summary>
    public static PlainBool IsTerminal(this FailureDisposition disposition) =>
        PlainBool.From(disposition == FailureDisposition.Terminal);

    /// <summary>Attempts to parse <paramref name="raw"/> into <see cref="FailureDisposition"/>.</summary>
    public static bool TryParse(PlainString raw, out FailureDisposition disposition) =>
        EnumPrimitives.TryParse(raw, out disposition);
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FailureDisposition"/> as a flat lowercase string.</summary>
public sealed class FailureDispositionJsonConverter : CanonicalBrandJsonConverter<FailureDisposition>
{
    /// <inheritdoc />
    protected override FailureDisposition ParseFromJson(PlainString raw) =>
        FailureDispositionExtensions.TryParse(raw, out FailureDisposition parsed)
            ? parsed
            : throw new JsonException($"Invalid FailureDisposition '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(FailureDisposition value) => value.ToWire();
}

