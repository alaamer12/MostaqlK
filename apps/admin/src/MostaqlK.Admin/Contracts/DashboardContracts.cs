using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Contracts;

/// <summary>
/// Per-source normalization quality and cadence ceiling summary attached to dashboard responses.
/// </summary>
public sealed record SourceLineageSummary(
    SourceId SourceId,
    CurrencyIso CurrencyIso,
    NonNegativeLong ValidRows,
    NonNegativeLong InferredDriftRows,
    NonNegativeLong UnrecoverableRows,
    PollIntervalSeconds PollFloorSeconds,
    RateLimitRpm MaxRpm);

public sealed record QueryEnvelope<T>(
    T Data,
    NonEmptyString? Source,
    NonEmptyString Currency,
    UtcTimestamp AsOfUtc,
    TimeSpan ProjectionLag,
    NonNegativeInt SampleCount,
    AnalyticsCohort Cohort,
    NonEmptyString Definition,
    IReadOnlyList<NonEmptyString> Warnings,
    EnvelopeStatus Status,
    IReadOnlyList<SourceLineageSummary>? SourceLineage = null);

public sealed record DashboardQuery(
    AdminPageKey Page,
    SourceId? Source = null,
    UtcTimestamp? FromUtc = null,
    UtcTimestamp? ToUtc = null,
    AnalyticsCohort Cohort = AnalyticsCohort.All,
    IReadOnlyDictionary<FilterKey, NonEmptyString>? Filters = null,
    IReadOnlyList<SourceId>? Sources = null);

public sealed record MetricCard(
    NonEmptyString Key,
    NonEmptyString Label,
    NonEmptyString Value,
    NonEmptyString? Delta = null,
    MetricStatus Status = MetricStatus.Neutral,
    NonEmptyString? Definition = null);

public sealed record SeriesPoint(
    NonEmptyString Label,
    PlainDecimal? Value,
    PlainDecimal? Low = null,
    PlainDecimal? High = null,
    PlainDecimal? Min = null,
    PlainDecimal? Q1 = null,
    PlainDecimal? Q3 = null,
    PlainDecimal? Max = null,
    PlainDecimal? X = null,
    PlainDecimal? Z = null,
    NonEmptyString? Group = null);

public sealed record SeriesDataset(NonEmptyString Label, IReadOnlyList<SeriesPoint> Points);

public sealed record CategoryValue(NonEmptyString Label, PlainDecimal Value);

public sealed record TableColumn(NonEmptyString Key, NonEmptyString Label, NonEmptyString? Format = null);

public sealed record TableRow(IReadOnlyDictionary<NonEmptyString, PlainString?> Values);

/// <summary>
/// Rows plus what the service knows about them: <paramref name="TotalCount"/> is the exact number of
/// matching rows when the query can count them, and <paramref name="LoadedCap"/> is the row limit the
/// query applied, so a capped table can say so instead of looking complete.
/// </summary>
public sealed record DataTable(
    IReadOnlyList<TableColumn> Columns,
    IReadOnlyList<TableRow> Rows,
    NonNegativeInt TotalCount,
    NonNegativeInt LoadedCap = default);

public sealed record DashboardPayload(
    IReadOnlyList<MetricCard> Cards,
    IReadOnlyList<SeriesDataset> Series,
    IReadOnlyList<CategoryValue> Categories,
    DataTable? Table,
    IReadOnlyList<NonEmptyString> Insights);
