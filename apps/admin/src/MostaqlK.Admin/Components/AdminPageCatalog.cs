using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Contracts;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using static MostaqlK.Admin.Analytics.TypedArgs;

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
    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    private static readonly Dictionary<AdminPageKey, NonEmptyString> Subtitles = new()
    {
        [AdminPageKey.Overview] = Text("Daily summary of marketplace activity, matured hiring momentum, and scraper health."),
        [AdminPageKey.Lifecycle] = Text("Track how long projects stay open, how fast proposals arrive, and where the golden submission window closes."),
        [AdminPageKey.Economics] = Text("Compare posted budgets against realized awards, daily rate benchmarks, and long-term budget tier shifts."),
        [AdminPageKey.Skills] = Text("Spot blue-ocean skills with strong budgets and lighter competition, plus high-value skill combinations."),
        [AdminPageKey.Clients] = Text("Separate repeat whale clients from window shoppers, track posting cadence, and spot re-posted projects."),
        [AdminPageKey.Freelancers] = Text("Examine bidder quality across budget tiers, five-star participation, inter-bid intervals, and competition strength."),
        [AdminPageKey.Timing] = Text("Pinpoint peak posting hours, quiet bidding windows, monthly payday cycles, and statistical anomalies."),
        [AdminPageKey.Content] = Text("Measure how attachments, brief length, urgency phrasing, and bilingual technical terms influence hiring."),
        [AdminPageKey.Scoring] = Text("Rank live open opportunities by client seriousness, budget strength, low bidder competition, and fill likelihood."),
        [AdminPageKey.Telemetry] = Text("Monitor pipeline queues, worker concurrency, HTTP status health, and parser DOM drift per field."),
        [AdminPageKey.Settings] = Text("Configure rate budgets, lifecycle intervals, encrypted session cookies, and analytics storage.")
    };

    private static readonly Dictionary<AdminPageKey, (NonEmptyString Title, NonEmptyString Description, NonEmptyString Action, AdminPageKey? Route)> EmptyStates = new()
    {
        [AdminPageKey.Overview] = (Text("No market data recorded yet"), Text("Daily summaries and system alerts appear after the first ingestion pass."), Text("Check scraper status"), AdminPageKey.Telemetry),
        [AdminPageKey.Lifecycle] = (Text("Waiting for multi-snapshot history"), Text("Survival curves and time-to-hire distributions populate after lifecycle tracking records award or expiry."), Text("Review settings"), AdminPageKey.Settings),
        [AdminPageKey.Economics] = (Text("No normalized pricing records yet"), Text("GMV comparisons and rate benchmarks require enriched projects with parsed budget ranges."), Text("Inspect ingestion pipeline"), AdminPageKey.Telemetry),
        [AdminPageKey.Skills] = (Text("Skill graph below minimum sample threshold"), Text("Opportunity metrics activate once enough normalized skill tags meet the minimum sample rule."), Text("Back to overview"), AdminPageKey.Overview),
        [AdminPageKey.Clients] = (Text("No client cohorts profiled yet"), Text("Owner segmentation and cohort performance populate as project detail pages are enriched."), Text("Check scraper status"), AdminPageKey.Telemetry),
        [AdminPageKey.Freelancers] = (Text("Bidder pool awaiting capture"), Text("Supply-side analytics appear only when bid observations are stored for the selected source."), Text("Open settings"), AdminPageKey.Settings),
        [AdminPageKey.Timing] = (Text("Need multi-day timestamps for heatmaps"), Text("Day-by-hour activity grids appear after several days of UTC timestamps are available."), Text("Back to overview"), AdminPageKey.Overview),
        [AdminPageKey.Content] = (Text("No brief forensics indexed yet"), Text("Attachment, length, and bilingual-term analytics populate as full descriptions and assets are parsed."), Text("Inspect parser telemetry"), AdminPageKey.Telemetry),
        [AdminPageKey.Scoring] = (Text("Scoring models awaiting baseline cohorts"), Text("Scores and calibration require a versioned model and matured outcome history."), Text("Review lifecycle data"), AdminPageKey.Lifecycle),
        [AdminPageKey.Telemetry] = (Text("Telemetry stream is currently idle"), Text("Queue, worker, parser, and projection metrics appear after the pipeline runs."), Text("Open settings and storage"), AdminPageKey.Settings),
        [AdminPageKey.Settings] = (Text("Using default runtime configuration"), Text("No Admin runtime overrides are saved yet. Validated changes are persisted through the settings repository."), Text("Return to overview"), AdminPageKey.Overview)
    };

    public static IReadOnlyDictionary<AdminPageKey, AdminChartDefinition[]> Charts { get; } =
        new Dictionary<AdminPageKey, AdminChartDefinition[]>
        {
            [AdminPageKey.Overview] =
            [
                new("chart-overview-pulse", "Recent Market Pulse", "First-observed projects, awards occurring, and same-day award conversion rate by week.", AdminChartKind.MixedPulse, 0, 3, "Projects", 340)
            ],
            [AdminPageKey.Lifecycle] =
            [
                new("chart-lc-survival", "Project Survival Curve", "Share of observed projects still open across elapsed age buckets.", AdminChartKind.Stepline, 0, 3, "Still open (%)", 330),
                new("chart-lc-velocity", "Proposal Velocity", "Median and P75 cumulative proposal counts across observation age buckets.", AdminChartKind.Area, 3, 2, "Cumulative proposals", 320),
                new("chart-lc-funnel", "Status Outcomes", "Observed project counts by current lifecycle status.", AdminChartKind.OutcomeBars, 5, 1, "Projects", 340),
                new("chart-lc-boxplot", "Time-to-Hire Distribution", "Observed hours from first discovery to award across budget tiers.", AdminChartKind.Distribution, 6, 1, "Hours to award", 320)
            ],
            [AdminPageKey.Economics] =
            [
                new("chart-econ-gmv", "Calendar Estimated GMV Flow", "Estimated posted, awarded, and completed budget midpoints by week.", AdminChartKind.GroupedBar, 0, 3, "Estimated GMV", 320),
                new("chart-econ-migration", "Budget Tier Migration", "Weekly share of postings across source-currency budget bands.", AdminChartKind.PercentArea, 3, 5, "Share of postings (%)", 320)
            ],
            [AdminPageKey.Skills] =
            [
                new("chart-skills-bubble", "Opportunity Matrix", "Median budget versus normalized competition (bids per 100 currency); bubble size reflects project volume.", AdminChartKind.OpportunityMatrix, 0, 1, "Median budget", 340),
                new("chart-skills-dumbbell", "Co-Occurrence Price Bridge", "Standalone skill median compared with bundled co-occurrence median.", AdminChartKind.PriceBridge, 1, 2, "Median budget", 310)
            ],
            [AdminPageKey.Clients] =
            [
                new("chart-clients-segments", "Client Segment Composition", "Aggregate account share compared with awarded estimated GMV share.", AdminChartKind.SegmentBar, 0, 2, "Share (%)", 320)
            ],
            [AdminPageKey.Freelancers] =
            [
                new("chart-fr-mix", "Bidder Quality Mix", "Observed bidder rating composition by project budget tier.", AdminChartKind.PercentBar, 0, 4, "Share of bids (%)", 330),
                new("chart-fr-speed", "Inter-Arrival Cadence", "Elapsed minutes between discovery and observed bid ranks (Median, P25, P75).", AdminChartKind.CadenceLine, 4, 3, "Elapsed minutes", 310)
            ],
            [AdminPageKey.Timing] =
            [
                new("chart-timing-heatmap", "Weekly Activity Heatmap", "Day-by-hour counts of UTC first observations.", AdminChartKind.Heatmap, 0, 7, "Projects", 340),
                new("chart-timing-payday", "Payday Cycle Effect", "Posting counts and median budget across day-of-month buckets.", AdminChartKind.DualAxisBar, 7, 2, "Postings / median budget", 300)
            ],
            [AdminPageKey.Content] =
            [
                new("chart-content-attach", "Attachment Conversion", "Awarded fill rate (%) and median budget by attachment class.", AdminChartKind.AttachmentBar, 0, 2, "Fill rate (%) / median budget", 310),
                new("chart-content-length", "Brief Length and Attachment Coverage", "Project and attachment counts by description-length bucket.", AdminChartKind.LengthBar, 2, 2, "Projects", 310)
            ],
            [AdminPageKey.Scoring] =
            [
                new("chart-scoring-hist", "Evidence Score Distribution", "Histogram derived from deterministic evidence-completeness scores.", AdminChartKind.Histogram, 0, 1, "Open projects", 310),
                new("chart-scoring-calib", "Fill Probability Calibration", "Observed award share compared with reference calibration across score bands.", AdminChartKind.CalibrationLine, 1, 2, "Realized fill (%)", 310)
            ],
            [AdminPageKey.Telemetry] =
            [
                new("chart-tel-drift", "Parser DOM Drift", "Observed parser fallback rate (%) by extracted field over time.", AdminChartKind.DriftLine, 0, 4, "Fallback rate (%)", 320)
            ],
            [AdminPageKey.Settings] =
            [
                new("chart-settings-storage", "Storage and Archive Growth", "Observed storage footprint (MB) across SQLite, DuckDB, and Parquet archives.", AdminChartKind.StorageArea, 0, 3, "Disk usage (MB)", 310)
            ]
        };

    public static PlainString Subtitle(AdminPageKey pageKey) =>
        Subtitles.TryGetValue(pageKey, out var subtitle) ? subtitle : PlainString.Empty;

    public static (NonEmptyString Title, NonEmptyString Description, NonEmptyString Action, AdminPageKey? Route) Empty(AdminPageKey pageKey) =>
        EmptyStates.GetValueOrDefault(
            pageKey,
            (Text("No data available"), Text("The service returned no records for this scope."), Text("Reset filters"), null));

    public static IReadOnlyList<AdminChartDefinition> ChartsFor(AdminPageKey pageKey) =>
        Charts.TryGetValue(pageKey, out var charts) ? charts : [];

    public static PlainBool IsStale(QueryEnvelope<DashboardPayload> envelope) =>
        PlainBool.From(
            envelope.Status == EnvelopeStatus.Stale
            || envelope.ProjectionLag > TimeSpan.FromMinutes(AnalyticsLimits.StaleProjectionMinutes)
            || envelope.Warnings.Any(w => w.Value.Contains("stale", StringComparison.OrdinalIgnoreCase)));

    public static PlainBool IsPartial(QueryEnvelope<DashboardPayload> envelope) =>
        PlainBool.From(
            envelope.Status is EnvelopeStatus.Partial or EnvelopeStatus.Degraded
            || envelope.Warnings.Any(w => w.Value.Contains("partial result", StringComparison.OrdinalIgnoreCase)
                || w.Value.Contains("some panels", StringComparison.OrdinalIgnoreCase)
                || w.Value.Contains("incomplete", StringComparison.OrdinalIgnoreCase)));

    public static PlainBool HasData(DashboardPayload payload) =>
        PlainBool.From(
            payload.Cards.Count > 0
            || payload.Series.Any(s => s.Points.Any(p => p.Value.HasValue))
            || payload.Categories.Count > 0
            || payload.Table?.Rows.Count > 0);
}
