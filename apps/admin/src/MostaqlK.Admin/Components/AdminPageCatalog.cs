using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Contracts;

namespace MostaqlK.Admin.Components;

public enum AdminChartKind
{
    MixedPulse,
    Stepline,
    Area,
    OutcomeBars,
    Distribution,
    GroupedBar,
    PercentArea,
    OpportunityMatrix,
    PriceBridge,
    SegmentBar,
    PercentBar,
    CadenceLine,
    Heatmap,
    DualAxisBar,
    AttachmentBar,
    LengthBar,
    Histogram,
    CalibrationLine,
    DriftLine,
    StorageArea
}

public sealed record AdminChartDefinition(
    string Id,
    string Title,
    string Subtitle,
    AdminChartKind Kind,
    int SeriesStart,
    int SeriesCount,
    string? AxisTitle = null,
    int Height = 320);

public static class AdminPageCatalog
{
    private static readonly Dictionary<string, string> Subtitles = new(StringComparer.Ordinal)
    {
        ["overview"] = "Daily summary of marketplace activity, matured hiring momentum, and scraper health.",
        ["lifecycle"] = "Track how long projects stay open, how fast proposals arrive, and where the golden submission window closes.",
        ["economics"] = "Compare posted budgets against realized awards, daily rate benchmarks, and long-term budget tier shifts.",
        ["skills"] = "Spot blue-ocean skills with strong budgets and lighter competition, plus high-value skill combinations.",
        ["clients"] = "Separate repeat whale clients from window shoppers, track posting cadence, and spot re-posted projects.",
        ["freelancers"] = "Examine bidder quality across budget tiers, five-star participation, inter-bid intervals, and competition strength.",
        ["timing"] = "Pinpoint peak posting hours, quiet bidding windows, monthly payday cycles, and statistical anomalies.",
        ["content"] = "Measure how attachments, brief length, urgency phrasing, and bilingual technical terms influence hiring.",
        ["scoring"] = "Rank live open opportunities by client seriousness, budget strength, low bidder competition, and fill likelihood.",
        ["telemetry"] = "Monitor pipeline queues, worker concurrency, HTTP status health, and parser DOM drift per field.",
        ["settings"] = "Configure rate budgets, lifecycle intervals, encrypted session cookies, and analytics storage."
    };

    private static readonly Dictionary<string, (string Title, string Description, string Action, string? Route)> EmptyStates = new(StringComparer.Ordinal)
    {
        ["overview"] = ("No market data recorded yet", "Daily summaries and system alerts appear after the first ingestion pass.", "Check scraper status", "telemetry"),
        ["lifecycle"] = ("Waiting for multi-snapshot history", "Survival curves and time-to-hire distributions populate after lifecycle tracking records award or expiry.", "Review settings", "settings"),
        ["economics"] = ("No normalized pricing records yet", "GMV comparisons and rate benchmarks require enriched projects with parsed budget ranges.", "Inspect ingestion pipeline", "telemetry"),
        ["skills"] = ("Skill graph below minimum sample threshold", "Opportunity metrics activate once enough normalized skill tags meet the minimum sample rule.", "Back to overview", "overview"),
        ["clients"] = ("No client cohorts profiled yet", "Owner segmentation and cohort performance populate as project detail pages are enriched.", "Check scraper status", "telemetry"),
        ["freelancers"] = ("Bidder pool awaiting capture", "Supply-side analytics appear only when bid observations are stored for the selected source.", "Open settings", "settings"),
        ["timing"] = ("Need multi-day timestamps for heatmaps", "Day-by-hour activity grids appear after several days of UTC timestamps are available.", "Back to overview", "overview"),
        ["content"] = ("No brief forensics indexed yet", "Attachment, length, and bilingual-term analytics populate as full descriptions and assets are parsed.", "Inspect parser telemetry", "telemetry"),
        ["scoring"] = ("Scoring models awaiting baseline cohorts", "Scores and calibration require a versioned model and matured outcome history.", "Review lifecycle data", "lifecycle"),
        ["telemetry"] = ("Telemetry stream is currently idle", "Queue, worker, parser, and projection metrics appear after the pipeline runs.", "Open settings and storage", "settings"),
        ["settings"] = ("Using default runtime configuration", "No Admin runtime overrides are saved yet. Validated changes are persisted through the settings repository.", "Return to overview", "overview")
    };

    public static IReadOnlyDictionary<string, AdminChartDefinition[]> Charts { get; } =
        new Dictionary<string, AdminChartDefinition[]>(StringComparer.Ordinal)
        {
            ["overview"] =
            [
                new("chart-overview-pulse", "Recent Market Pulse", "First-observed projects, awards occurring, and same-day award conversion rate by week.", AdminChartKind.MixedPulse, 0, 3, "Projects", 340)
            ],
            ["lifecycle"] =
            [
                new("chart-lc-survival", "Project Survival Curve", "Share of observed projects still open across elapsed age buckets.", AdminChartKind.Stepline, 0, 3, "Still open (%)", 330),
                new("chart-lc-velocity", "Proposal Velocity", "Median and P75 cumulative proposal counts across observation age buckets.", AdminChartKind.Area, 3, 2, "Cumulative proposals", 320),
                new("chart-lc-funnel", "Status Outcomes", "Observed project counts by current lifecycle status.", AdminChartKind.OutcomeBars, 5, 1, "Projects", 340),
                new("chart-lc-boxplot", "Time-to-Hire Distribution", "Observed hours from first discovery to award across budget tiers.", AdminChartKind.Distribution, 6, 1, "Hours to award", 320)
            ],
            ["economics"] =
            [
                new("chart-econ-gmv", "Calendar Estimated GMV Flow", "Estimated posted, awarded, and completed budget midpoints by week.", AdminChartKind.GroupedBar, 0, 3, "Estimated GMV", 320),
                new("chart-econ-migration", "Budget Tier Migration", "Weekly share of postings across source-currency budget bands.", AdminChartKind.PercentArea, 3, 5, "Share of postings (%)", 320)
            ],
            ["skills"] =
            [
                new("chart-skills-bubble", "Opportunity Matrix", "Median budget versus normalized competition (bids per 100 currency); bubble size reflects project volume.", AdminChartKind.OpportunityMatrix, 0, 1, "Median budget", 340),
                new("chart-skills-dumbbell", "Co-Occurrence Price Bridge", "Standalone skill median compared with bundled co-occurrence median.", AdminChartKind.PriceBridge, 1, 2, "Median budget", 310)
            ],
            ["clients"] =
            [
                new("chart-clients-segments", "Client Segment Composition", "Aggregate account share compared with awarded estimated GMV share.", AdminChartKind.SegmentBar, 0, 2, "Share (%)", 320)
            ],
            ["freelancers"] =
            [
                new("chart-fr-mix", "Bidder Quality Mix", "Observed bidder rating composition by project budget tier.", AdminChartKind.PercentBar, 0, 4, "Share of bids (%)", 330),
                new("chart-fr-speed", "Inter-Arrival Cadence", "Elapsed minutes between discovery and observed bid ranks (Median, P25, P75).", AdminChartKind.CadenceLine, 4, 3, "Elapsed minutes", 310)
            ],
            ["timing"] =
            [
                new("chart-timing-heatmap", "Weekly Activity Heatmap", "Day-by-hour counts of UTC first observations.", AdminChartKind.Heatmap, 0, 7, "Projects", 340),
                new("chart-timing-payday", "Payday Cycle Effect", "Posting counts and median budget across day-of-month buckets.", AdminChartKind.DualAxisBar, 7, 2, "Postings / median budget", 300)
            ],
            ["content"] =
            [
                new("chart-content-attach", "Attachment Conversion", "Awarded fill rate (%) and median budget by attachment class.", AdminChartKind.AttachmentBar, 0, 2, "Fill rate (%) / median budget", 310),
                new("chart-content-length", "Brief Length and Attachment Coverage", "Project and attachment counts by description-length bucket.", AdminChartKind.LengthBar, 2, 2, "Projects", 310)
            ],
            ["scoring"] =
            [
                new("chart-scoring-hist", "Evidence Score Distribution", "Histogram derived from deterministic evidence-completeness scores.", AdminChartKind.Histogram, 0, 1, "Open projects", 310),
                new("chart-scoring-calib", "Fill Probability Calibration", "Observed award share compared with reference calibration across score bands.", AdminChartKind.CalibrationLine, 1, 2, "Realized fill (%)", 310)
            ],
            ["telemetry"] =
            [
                new("chart-tel-drift", "Parser DOM Drift", "Observed parser fallback rate (%) by extracted field over time.", AdminChartKind.DriftLine, 0, 4, "Fallback rate (%)", 320)
            ],
            ["settings"] =
            [
                new("chart-settings-storage", "Storage and Archive Growth", "Observed storage footprint (MB) across SQLite, DuckDB, and Parquet archives.", AdminChartKind.StorageArea, 0, 3, "Disk usage (MB)", 310)
            ]
        };

    public static string Subtitle(string pageKey) => Subtitles.GetValueOrDefault(pageKey, string.Empty);

    public static (string Title, string Description, string Action, string? Route) Empty(string pageKey) =>
        EmptyStates.GetValueOrDefault(pageKey, ("No data available", "The service returned no records for this scope.", "Reset filters", null));

    public static IReadOnlyList<AdminChartDefinition> ChartsFor(string pageKey) =>
        Charts.TryGetValue(pageKey, out var charts) ? charts : [];

    public static bool IsStale(QueryEnvelope<DashboardPayload> envelope)
    {
        var status = envelope.Status?.ToLowerInvariant() ?? string.Empty;
        return status.Contains("stale", StringComparison.Ordinal)
            || envelope.ProjectionLag > TimeSpan.FromMinutes(AnalyticsLimits.StaleProjectionMinutes)
            || envelope.Warnings.Any(w => w.Contains("stale", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsPartial(QueryEnvelope<DashboardPayload> envelope) =>
        envelope.Status?.Contains("partial", StringComparison.OrdinalIgnoreCase) == true
        || envelope.Status?.Contains("degraded", StringComparison.OrdinalIgnoreCase) == true
        || envelope.Status?.Contains("insufficient", StringComparison.OrdinalIgnoreCase) == true
        || envelope.Warnings.Any(w => w.Contains("partial result", StringComparison.OrdinalIgnoreCase)
            || w.Contains("some panels", StringComparison.OrdinalIgnoreCase)
            || w.Contains("incomplete", StringComparison.OrdinalIgnoreCase));

    public static bool HasData(DashboardPayload payload) =>
        payload.Cards.Count > 0
        || payload.Series.Any(s => s.Points.Any(p => p.Value.HasValue))
        || payload.Categories.Count > 0
        || payload.Table?.Rows.Count > 0;
}
