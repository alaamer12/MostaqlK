using MostaqlK.Core;

namespace MostaqlK.Admin.Analytics;

public static class AnalyticsErrors
{
    public static DomainError InvalidPage(string page) => new(
        "analytics.invalid_page",
        "Dashboard page is not allowlisted.",
        $"Unknown analytics page '{page}'.",
        "Choose one of the Admin page keys.");

    public static DomainError InvalidFormat(string format) => new(
        "analytics.invalid_format",
        "Export format is not allowlisted.",
        $"Unsupported export format '{format}'.",
        "Use csv or parquet.");

    public static DomainError InvalidSource(string source) => new(
        "analytics.invalid_source",
        "Source is not registered.",
        $"Unknown source '{source}'.",
        "Choose a registered source or omit the source filter.");

    public static DomainError InvalidDateRange(string reason) => new(
        "analytics.invalid_date_range",
        "Dashboard date range is invalid.",
        reason,
        $"Use an inclusive UTC start and exclusive UTC end no more than {AnalyticsLimits.MaxDateRangeDays} days apart.");

    public static DomainError InvalidCohort(string cohort) => new(
        "analytics.invalid_cohort",
        "Cohort selector is invalid.",
        $"Unsupported cohort '{cohort}'.",
        "Use all, observed14, or observed21. Publication-age cohorts are unavailable.");

    public static DomainError InvalidFilter(string reason) => new(
        "analytics.invalid_filter",
        "Dashboard filter is invalid.",
        reason,
        "Use only the documented filter keys and bounded values.");

    public static DomainError InvalidLimit(string reason) => new(
        "analytics.invalid_limit",
        "Export limit is invalid.",
        reason,
        $"Rows must be 1..{AnalyticsLimits.MaxExportRows} and bytes 1024..{AnalyticsLimits.MaxExportBytes}.");

    public static DomainError ExportBusy() => new(
        "analytics.export_busy",
        "Another exclusive export is active.",
        "Another export is already running. Try again when it finishes.",
        "Only one bounded export runs at a time.");

    public static DomainError MemoryPressure() => new(
        "analytics.memory_pressure",
        "Memory governor is in hard-pressure state.",
        "Analytics export is temporarily unavailable under memory pressure.",
        "Retry after memory usage recovers.");

    public static DomainError DiskPressure() => new(
        "analytics.disk_pressure",
        "Disk governor is in critical state.",
        "Analytics export is temporarily unavailable because free disk space is critically low.",
        "Free disk space or run bounded maintenance before retrying.");

    public static DomainError ProjectionStale() => new(
        "analytics.projection_stale",
        "Projection freshness could not be restored within the stale threshold.",
        "Export is temporarily unavailable because the analytics projection is stale.",
        "Retry after SQLite and the projection refresh recover.");

    public static DomainError ExportTooLarge() => new(
        "analytics.export_too_large",
        "Export exceeds the configured byte budget.",
        "The requested export exceeds the server byte limit.",
        "Narrow the date range or filters and retry.");

    public static DomainError ProjectionUnavailable(string operation, Exception exception) => new(
        "analytics.projection_unavailable",
        $"{operation} failed ({exception.GetType().Name}).",
        "The analytics projection is temporarily unavailable. No source data was changed.",
        "Retry the operation or rebuild the projection from SQLite.",
        Cause: exception);

    public static DomainError ArchiveFailed(string operation, Exception exception) => new(
        "analytics.archive_failed",
        $"{operation} failed ({exception.GetType().Name}).",
        "The Parquet archive operation failed. Source observations were not discarded.",
        "Inspect the safe operation log and retry after resolving the storage error.");
}
