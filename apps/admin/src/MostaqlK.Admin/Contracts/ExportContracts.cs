using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Contracts;

public sealed record ExportRequest(
    AdminPageKey Page,
    ExportFormat Format,
    SourceId? Source = null,
    UtcTimestamp? FromUtc = null,
    UtcTimestamp? ToUtc = null,
    AnalyticsCohort Cohort = AnalyticsCohort.All,
    IReadOnlyDictionary<FilterKey, NonEmptyString>? Filters = null,
    IReadOnlyList<SourceId>? Sources = null);

public sealed record ExportFile(
    // boundary: byte[] is the serialized export payload (Parquet/CSV bytes) crossing the HTTP edge.
    byte[] Content,
    NonEmptyString FileName,
    NonEmptyString ContentType,
    OperationId? OperationId = null);
