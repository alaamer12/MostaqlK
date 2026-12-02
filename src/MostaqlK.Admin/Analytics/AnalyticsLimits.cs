namespace MostaqlK.Admin.Analytics;

public static class AnalyticsLimits
{
    public const int ProjectionBatchSize = 500;
    public const int MaxDashboardRows = 512;
    public const int MaxDashboardSamples = 100;
    public const int MaxExportRows = 5_000;
    public const long MaxExportBytes = 16L * 1024 * 1024;
    public const int MaxDateRangeDays = 366;
    public const int MaxFilters = 16;
    public const int MaxFilterKeyLength = 64;
    public const int MaxFilterValueLength = 256;
    public const int CopyBufferBytes = 64 * 1024;
    public const int MinimumProjectSample = 10;
    public const int MinimumBidSample = 30;
    public const int ArchivePartitionsPerRun = 24;
    public const int ArchiveRetentionDays = 90;
    public const int StaleProjectionMinutes = 15;
    public const string DuckDbMemoryLimit = "128MB";
    public const int DuckDbThreads = 2;
    public const string DuckDbTempLimit = "256MB";
}
