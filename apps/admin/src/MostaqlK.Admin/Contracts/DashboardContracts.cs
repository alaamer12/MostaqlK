using MostaqlK.Types.Brands;

namespace MostaqlK.Admin.Contracts;

/// <summary>
/// Per-source normalization quality and cadence ceiling summary attached to dashboard responses.
/// </summary>
public sealed record SourceLineageSummary(
    string SourceId,
    string CurrencyIso,
    long ValidRows,
    long InferredDriftRows,
    long UnrecoverableRows,
    int PollFloorSeconds,
    int MaxRpm);

public sealed record QueryEnvelope<T>(
    T Data,
    string? Source,
    string Currency,
    DateTimeOffset AsOfUtc,
    TimeSpan ProjectionLag,
    int SampleCount,
    string Cohort,
    string Definition,
    IReadOnlyList<string> Warnings,
    string Status,
    IReadOnlyList<SourceLineageSummary>? SourceLineage = null);

public sealed record DashboardQuery(
    string Page,
    string? Source = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    string Cohort = "all",
    IReadOnlyDictionary<string, string>? Filters = null,
    IReadOnlyList<string>? Sources = null);

public sealed record MetricCard(
    string Key,
    string Label,
    string Value,
    string? Delta = null,
    string Status = "neutral",
    string? Definition = null);

public sealed record SeriesPoint(
    string Label,
    decimal? Value,
    decimal? Low = null,
    decimal? High = null,
    decimal? Min = null,
    decimal? Q1 = null,
    decimal? Q3 = null,
    decimal? Max = null,
    decimal? X = null,
    decimal? Z = null,
    string? Group = null);
public sealed record SeriesDataset(string Label, IReadOnlyList<SeriesPoint> Points);
public sealed record CategoryValue(string Label, decimal Value);
public sealed record TableColumn(string Key, string Label, string? Format = null);
public sealed record TableRow(IReadOnlyDictionary<string, string?> Values);
/// <summary>
/// Rows plus what the service knows about them: <paramref name="TotalCount"/> is the exact number of
/// matching rows when the query can count them, and <paramref name="LoadedCap"/> is the row limit the
/// query applied, so a capped table can say so instead of looking complete.
/// </summary>
public sealed record DataTable(
    IReadOnlyList<TableColumn> Columns,
    IReadOnlyList<TableRow> Rows,
    int TotalCount,
    int LoadedCap = 0);

public sealed record DashboardPayload(
    IReadOnlyList<MetricCard> Cards,
    IReadOnlyList<SeriesDataset> Series,
    IReadOnlyList<CategoryValue> Categories,
    DataTable? Table,
    IReadOnlyList<string> Insights);
