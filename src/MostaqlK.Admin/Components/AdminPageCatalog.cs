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
                new("chart-overview-pulse", "Recent Market Pulse", "First-observed project counts by source and week. Award and same-day conversion series are not available.", AdminChartKind.MixedPulse, 0, 3, "Projects", 340)
            ],
            ["lifecycle"] =
            [
                new("chart-lc-survival", "Project Survival Curve", "Requires source-authored open, award, and close events; projection observations are not substituted.", AdminChartKind.Stepline, 0, 3, "Still open (%)", 330),
                new("chart-lc-velocity", "Proposal Velocity", "Requires timestamped proposal snapshots and an observed golden-window cutoff.", AdminChartKind.Area, 3, 2, "Cumulative proposals", 320),
                new("chart-lc-funnel", "Status Outcomes", "Requires authoritative lifecycle transitions; current status rows are not treated as a funnel.", AdminChartKind.OutcomeBars, 5, 1, "Projects", 340),
                new("chart-lc-boxplot", "Time-to-Hire Distribution", "Requires exact publication and award timestamps; current projection medians are not substituted.", AdminChartKind.Distribution, 6, 1, "Hours to award", 320)
            ],
            ["economics"] =
            [
                new("chart-econ-gmv", "Calendar Estimated GMV Flow", "Requires event-dated posted, awarded, and completed series. Current per-source posted estimates remain in the cards and table.", AdminChartKind.GroupedBar, 0, 3, "Estimated GMV", 320),
                new("chart-econ-migration", "Budget Tier Migration", "Requires longitudinal budget-band shares; current cross-sectional bands remain in the table.", AdminChartKind.PercentArea, 3, 5, "Share of postings (%)", 320)
            ],
            ["skills"] =
            [
                new("chart-skills-bubble", "Opportunity Matrix", "Median budget versus normalized competition. Per-skill volume is not part of the current point contract.", AdminChartKind.OpportunityMatrix, 0, 1, "Budget / bids per currency 100", 340),
                new("chart-skills-dumbbell", "Co-Occurrence Price Bridge", "Standalone and bundle medians supplied by the analytics service.", AdminChartKind.PriceBridge, 1, 2, "Median budget", 310)
            ],
            ["clients"] =
            [
                new("chart-clients-segments", "Client Segment Composition", "Aggregate account share compared with awarded estimated GMV share.", AdminChartKind.SegmentBar, 0, 2, "Share (%)", 320)
            ],
            ["freelancers"] =
            [
                new("chart-fr-mix", "Bidder Quality Mix", "Point-in-time bidder rating composition by budget tier.", AdminChartKind.PercentBar, 0, 4, "Share of bids (%)", 330),
                new("chart-fr-speed", "Inter-Arrival Cadence", "Bid arrival timing and inter-arrival gaps for the selected rating scope.", AdminChartKind.CadenceLine, 4, 3, "Median elapsed minutes", 310)
            ],
            ["timing"] =
            [
                new("chart-timing-heatmap", "Weekly Activity Heatmap", "Day-by-hour counts of UTC first observations for the selected metric layer.", AdminChartKind.Heatmap, 0, 7, "Selected metric", 340),
                new("chart-timing-payday", "Payday Cycle Effect", "Posting counts and median budget use separate axes.", AdminChartKind.DualAxisBar, 7, 2, "Postings / median budget", 300)
            ],
            ["content"] =
            [
                new("chart-content-attach", "Attachment Conversion", "Requires matured outcomes by attachment type; attachment metadata alone is not conversion evidence.", AdminChartKind.AttachmentBar, 0, 2, "Fill rate / median budget", 310),
                new("chart-content-length", "Brief Length and Attachment Coverage", "Project and attachment counts by description-length bucket. Bilingual conversion is unavailable.", AdminChartKind.LengthBar, 2, 2, "Projects", 310)
            ],
            ["scoring"] =
            [
                new("chart-scoring-hist", "Evidence Score Distribution", "Histogram derived from real evidence-completeness rows; this is not a predictive sniper score.", AdminChartKind.Histogram, 0, 1, "Open projects", 310),
                new("chart-scoring-calib", "Fill Probability Calibration", "Requires matured realized outcomes and a versioned predictive model; none are fabricated.", AdminChartKind.CalibrationLine, 1, 2, "Realized fill (%)", 310)
            ],
            ["telemetry"] =
            [
                new("chart-tel-drift", "Parser DOM Drift", "Requires parser fallback events. Persisted backlog counts are not relabeled as drift.", AdminChartKind.DriftLine, 0, 4, "Fallback rate (%)", 320)
            ],
            ["settings"] =
            [
                new("chart-settings-storage", "Storage and Archive Growth", "Requires historical disk-usage series. Current non-secret storage and resource values remain in the settings table.", AdminChartKind.StorageArea, 0, 3, "Disk usage (MB)", 310)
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
        || envelope.Warnings.Any(w => w.Contains("partial", StringComparison.OrdinalIgnoreCase)
            || w.Contains("unavailable", StringComparison.OrdinalIgnoreCase)
            || w.Contains("incomplete", StringComparison.OrdinalIgnoreCase));

    public static bool HasData(DashboardPayload payload) =>
        payload.Cards.Count > 0
        || payload.Series.Any(s => s.Points.Any(p => p.Value.HasValue))
        || payload.Categories.Count > 0
        || payload.Table?.Rows.Count > 0;
}
