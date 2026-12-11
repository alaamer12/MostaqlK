using MostaqlK.Core;
using MostaqlK.Types.Primitives;
using static MostaqlK.Admin.Analytics.TypedArgs;

namespace MostaqlK.Admin.Analytics;

public static class AnalyticsErrors
{
    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    public static DomainError InvalidPage(PlainString page) => new(
        Text("analytics.invalid_page"),
        Text("Dashboard page is not allowlisted."),
        Text($"Unknown analytics page '{page}'."),
        Text("Choose one of the Admin page keys."));

    public static DomainError InvalidFormat(PlainString format) => new(
        Text("analytics.invalid_format"),
        Text("Export format is not allowlisted."),
        Text($"Unsupported export format '{format}'."),
        Text("Use csv or parquet."));

    public static DomainError InvalidSource(PlainString source) => new(
        Text("analytics.invalid_source"),
        Text("Source is not registered."),
        Text($"Unknown source '{source}'."),
        Text("Choose a registered source or omit the source filter."));

    public static DomainError InvalidDateRange(NonEmptyString reason) => new(
        Text("analytics.invalid_date_range"),
        Text("Dashboard date range is invalid."),
        reason,
        Text($"Use an inclusive UTC start and exclusive UTC end no more than {AnalyticsLimits.MaxDateRangeDays} days apart."));

    public static DomainError InvalidCohort(PlainString cohort) => new(
        Text("analytics.invalid_cohort"),
        Text("Cohort selector is invalid."),
        Text($"Unsupported cohort '{cohort}'."),
        Text("Use all, observed14, or observed21. Publication-age cohorts are unavailable."));

    public static DomainError InvalidFilter(NonEmptyString reason) => new(
        Text("analytics.invalid_filter"),
        Text("Dashboard filter is invalid."),
        reason,
        Text("Use only the documented filter keys and bounded values."));

    public static DomainError InvalidLimit(NonEmptyString reason) => new(
        Text("analytics.invalid_limit"),
        Text("Export limit is invalid."),
        reason,
        Text($"Rows must be 1..{AnalyticsLimits.MaxExportRows} and bytes 1024..{AnalyticsLimits.MaxExportBytes}."));

    public static DomainError ExportBusy() => new(
        Text("analytics.export_busy"),
        Text("Another exclusive export is active."),
        Text("Another export is already running. Try again when it finishes."),
        Text("Only one bounded export runs at a time."));

    public static DomainError MemoryPressure() => new(
        Text("analytics.memory_pressure"),
        Text("Memory governor is in hard-pressure state."),
        Text("Analytics export is temporarily unavailable under memory pressure."),
        Text("Retry after memory usage recovers."));

    public static DomainError DiskPressure() => new(
        Text("analytics.disk_pressure"),
        Text("Disk governor is in critical state."),
        Text("Analytics export is temporarily unavailable because free disk space is critically low."),
        Text("Free disk space or run bounded maintenance before retrying."));

    public static DomainError ProjectionStale() => new(
        Text("analytics.projection_stale"),
        Text("Projection freshness could not be restored within the stale threshold."),
        Text("Export is temporarily unavailable because the analytics projection is stale."),
        Text("Retry after SQLite and the projection refresh recover."));

    public static DomainError ExportTooLarge() => new(
        Text("analytics.export_too_large"),
        Text("Export exceeds the configured byte budget."),
        Text("The requested export exceeds the server byte limit."),
        Text("Narrow the date range or filters and retry."));

    public static DomainError ReaderNotImplemented(PlainString reader) => new(
        Text("analytics.reader_not_implemented"),
        Text("Dashboard reader is not implemented yet."),
        Text($"The '{reader}' dashboard reader is a registered contract seam without an implementation."),
        Text("This surface is not user-visible; wire a real reader before exposing it."));

    public static DomainError ProjectionUnavailable(NonEmptyString operation, Exception exception) => new(
        Text("analytics.projection_unavailable"),
        Text($"{operation} failed ({exception.GetType().Name})."),
        Text("The analytics projection is temporarily unavailable. No source data was changed."),
        Text("Retry the operation or rebuild the projection from SQLite."),
        Cause: exception);

    public static DomainError ArchiveFailed(NonEmptyString operation, Exception exception) => new(
        Text("analytics.archive_failed"),
        Text($"{operation} failed ({exception.GetType().Name})."),
        Text("The Parquet archive operation failed. Source observations were not discarded."),
        Text("Inspect the safe operation log and retry after resolving the storage error."));
}
