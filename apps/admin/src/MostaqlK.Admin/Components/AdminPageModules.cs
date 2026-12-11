using MostaqlK.Admin.Contracts;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Components;

/// <summary>
/// Shared literal coercion for page modules (mirrors the catalog's former private helper).
/// </summary>
internal static class AdminModuleText
{
    public static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));
}

/// <summary>The shipped page modules, in <see cref="AdminPages.All"/> order. DI registration iterates this list; tests reuse it directly.</summary>
public static class AdminPageModules
{
    public static IReadOnlyList<IAdminPageModule> All { get; } =
    [
        new OverviewPageModule(),
        new LifecyclePageModule(),
        new EconomicsPageModule(),
        new SkillsPageModule(),
        new ClientsPageModule(),
        new FreelancersPageModule(),
        new TimingPageModule(),
        new ContentPageModule(),
        new ScoringPageModule(),
        new TelemetryPageModule(),
        new SettingsPageModule(),
    ];
}

/// <summary>Exclusive (single-platform) chart modules. None ship yet; the seam is frozen for feature agents.</summary>
public static class AdminExclusiveChartModules
{
    public static IReadOnlyList<IExclusiveChartModule> All { get; } = [];
}

public sealed class OverviewPageModule : IAdminPageModule
{
    private static readonly NonEmptyString SubtitleText = AdminModuleText.Text("Daily summary of marketplace activity, matured hiring momentum, and scraper health.");
    private static readonly AdminPageEmptyState Empty = new(
        AdminModuleText.Text("No market data recorded yet"),
        AdminModuleText.Text("Daily summaries and system alerts appear after the first ingestion pass."),
        AdminModuleText.Text("Check scraper status"),
        AdminPageKey.Telemetry);

    public AdminPageKey PageKey => AdminPageKey.Overview;
    public NonEmptyString? Subtitle => SubtitleText;
    public AdminPageEmptyState? EmptyState => Empty;
    public IReadOnlyList<AdminChartDefinition> Charts { get; } =
    [
        new("chart-overview-pulse", "Recent Market Pulse", "First-observed projects, awards occurring, and same-day award conversion rate by week.", AdminChartKind.MixedPulse, 0, 3, "Projects", 340)
    ];
}

public sealed class LifecyclePageModule : IAdminPageModule
{
    private static readonly NonEmptyString SubtitleText = AdminModuleText.Text("Track how long projects stay open, how fast proposals arrive, and where the golden submission window closes.");
    private static readonly AdminPageEmptyState Empty = new(
        AdminModuleText.Text("Waiting for multi-snapshot history"),
        AdminModuleText.Text("Survival curves and time-to-hire distributions populate after lifecycle tracking records award or expiry."),
        AdminModuleText.Text("Review settings"),
        AdminPageKey.Settings);

    public AdminPageKey PageKey => AdminPageKey.Lifecycle;
    public NonEmptyString? Subtitle => SubtitleText;
    public AdminPageEmptyState? EmptyState => Empty;
    public IReadOnlyList<AdminChartDefinition> Charts { get; } =
    [
        new("chart-lc-survival", "Project Survival Curve", "Share of observed projects still open across elapsed age buckets.", AdminChartKind.Stepline, 0, 3, "Still open (%)", 330),
        new("chart-lc-velocity", "Proposal Velocity", "Median and P75 cumulative proposal counts across observation age buckets.", AdminChartKind.Area, 3, 2, "Cumulative proposals", 320),
        new("chart-lc-funnel", "Status Outcomes", "Observed project counts by current lifecycle status.", AdminChartKind.OutcomeBars, 5, 1, "Projects", 340),
        new("chart-lc-boxplot", "Time-to-Hire Distribution", "Observed hours from first discovery to award across budget tiers.", AdminChartKind.Distribution, 6, 1, "Hours to award", 320)
    ];
}

public sealed class EconomicsPageModule : IAdminPageModule
{
    private static readonly NonEmptyString SubtitleText = AdminModuleText.Text("Compare posted budgets against realized awards, daily rate benchmarks, and long-term budget tier shifts.");
    private static readonly AdminPageEmptyState Empty = new(
        AdminModuleText.Text("No normalized pricing records yet"),
        AdminModuleText.Text("GMV comparisons and rate benchmarks require enriched projects with parsed budget ranges."),
        AdminModuleText.Text("Inspect ingestion pipeline"),
        AdminPageKey.Telemetry);

    public AdminPageKey PageKey => AdminPageKey.Economics;
    public NonEmptyString? Subtitle => SubtitleText;
    public AdminPageEmptyState? EmptyState => Empty;
    public IReadOnlyList<AdminChartDefinition> Charts { get; } =
    [
        new("chart-econ-gmv", "Calendar Estimated GMV Flow", "Estimated posted, awarded, and completed budget midpoints by week.", AdminChartKind.GroupedBar, 0, 3, "Estimated GMV", 320),
        new("chart-econ-migration", "Budget Tier Migration", "Weekly share of postings across source-currency budget bands.", AdminChartKind.PercentArea, 3, 5, "Share of postings (%)", 320)
    ];
}

public sealed class SkillsPageModule : IAdminPageModule
{
    private static readonly NonEmptyString SubtitleText = AdminModuleText.Text("Spot blue-ocean skills with strong budgets and lighter competition, plus high-value skill combinations.");
    private static readonly AdminPageEmptyState Empty = new(
        AdminModuleText.Text("Skill graph below minimum sample threshold"),
        AdminModuleText.Text("Opportunity metrics activate once enough normalized skill tags meet the minimum sample rule."),
        AdminModuleText.Text("Back to overview"),
        AdminPageKey.Overview);

    public AdminPageKey PageKey => AdminPageKey.Skills;
    public NonEmptyString? Subtitle => SubtitleText;
    public AdminPageEmptyState? EmptyState => Empty;
    public IReadOnlyList<AdminChartDefinition> Charts { get; } =
    [
        new("chart-skills-bubble", "Opportunity Matrix", "Median budget versus normalized competition (bids per 100 currency); bubble size reflects project volume.", AdminChartKind.OpportunityMatrix, 0, 1, "Median budget", 340),
        new("chart-skills-dumbbell", "Co-Occurrence Price Bridge", "Standalone skill median compared with bundled co-occurrence median.", AdminChartKind.PriceBridge, 1, 2, "Median budget", 310)
    ];
}

public sealed class ClientsPageModule : IAdminPageModule
{
    private static readonly NonEmptyString SubtitleText = AdminModuleText.Text("Separate repeat whale clients from window shoppers, track posting cadence, and spot re-posted projects.");
    private static readonly AdminPageEmptyState Empty = new(
        AdminModuleText.Text("No client cohorts profiled yet"),
        AdminModuleText.Text("Owner segmentation and cohort performance populate as project detail pages are enriched."),
        AdminModuleText.Text("Check scraper status"),
        AdminPageKey.Telemetry);

    public AdminPageKey PageKey => AdminPageKey.Clients;
    public NonEmptyString? Subtitle => SubtitleText;
    public AdminPageEmptyState? EmptyState => Empty;
    public IReadOnlyList<AdminChartDefinition> Charts { get; } =
    [
        new("chart-clients-segments", "Client Segment Composition", "Aggregate account share compared with awarded estimated GMV share.", AdminChartKind.SegmentBar, 0, 2, "Share (%)", 320)
    ];
}

public sealed class FreelancersPageModule : IAdminPageModule
{
    private static readonly NonEmptyString SubtitleText = AdminModuleText.Text("Examine bidder quality across budget tiers, five-star participation, inter-bid intervals, and competition strength.");
    private static readonly AdminPageEmptyState Empty = new(
        AdminModuleText.Text("Bidder pool awaiting capture"),
        AdminModuleText.Text("Supply-side analytics appear only when bid observations are stored for the selected source."),
        AdminModuleText.Text("Open settings"),
        AdminPageKey.Settings);

    public AdminPageKey PageKey => AdminPageKey.Freelancers;
    public NonEmptyString? Subtitle => SubtitleText;
    public AdminPageEmptyState? EmptyState => Empty;
    public IReadOnlyList<AdminChartDefinition> Charts { get; } =
    [
        new("chart-fr-mix", "Bidder Quality Mix", "Observed bidder rating composition by project budget tier.", AdminChartKind.PercentBar, 0, 4, "Share of bids (%)", 330),
        new("chart-fr-speed", "Inter-Arrival Cadence", "Elapsed minutes between discovery and observed bid ranks (Median, P25, P75).", AdminChartKind.CadenceLine, 4, 3, "Elapsed minutes", 310)
    ];
}

public sealed class TimingPageModule : IAdminPageModule
{
    private static readonly NonEmptyString SubtitleText = AdminModuleText.Text("Pinpoint peak posting hours, quiet bidding windows, monthly payday cycles, and statistical anomalies.");
    private static readonly AdminPageEmptyState Empty = new(
        AdminModuleText.Text("Need multi-day timestamps for heatmaps"),
        AdminModuleText.Text("Day-by-hour activity grids appear after several days of UTC timestamps are available."),
        AdminModuleText.Text("Back to overview"),
        AdminPageKey.Overview);

    public AdminPageKey PageKey => AdminPageKey.Timing;
    public NonEmptyString? Subtitle => SubtitleText;
    public AdminPageEmptyState? EmptyState => Empty;
    public IReadOnlyList<AdminChartDefinition> Charts { get; } =
    [
        new("chart-timing-heatmap", "Weekly Activity Heatmap", "Day-by-hour counts of UTC first observations.", AdminChartKind.Heatmap, 0, 7, "Projects", 340),
        new("chart-timing-payday", "Payday Cycle Effect", "Posting counts and median budget across day-of-month buckets.", AdminChartKind.DualAxisBar, 7, 2, "Postings / median budget", 300)
    ];
}

public sealed class ContentPageModule : IAdminPageModule
{
    private static readonly NonEmptyString SubtitleText = AdminModuleText.Text("Measure how attachments, brief length, urgency phrasing, and bilingual technical terms influence hiring.");
    private static readonly AdminPageEmptyState Empty = new(
        AdminModuleText.Text("No brief forensics indexed yet"),
        AdminModuleText.Text("Attachment, length, and bilingual-term analytics populate as full descriptions and assets are parsed."),
        AdminModuleText.Text("Inspect parser telemetry"),
        AdminPageKey.Telemetry);

    public AdminPageKey PageKey => AdminPageKey.Content;
    public NonEmptyString? Subtitle => SubtitleText;
    public AdminPageEmptyState? EmptyState => Empty;
    public IReadOnlyList<AdminChartDefinition> Charts { get; } =
    [
        new("chart-content-attach", "Attachment Conversion", "Awarded fill rate (%) and median budget by attachment class.", AdminChartKind.AttachmentBar, 0, 2, "Fill rate (%) / median budget", 310),
        new("chart-content-length", "Brief Length and Attachment Coverage", "Project and attachment counts by description-length bucket.", AdminChartKind.LengthBar, 2, 2, "Projects", 310)
    ];
}

public sealed class ScoringPageModule : IAdminPageModule
{
    private static readonly NonEmptyString SubtitleText = AdminModuleText.Text("Rank live open opportunities by client seriousness, budget strength, low bidder competition, and fill likelihood.");
    private static readonly AdminPageEmptyState Empty = new(
        AdminModuleText.Text("Scoring models awaiting baseline cohorts"),
        AdminModuleText.Text("Scores and calibration require a versioned model and matured outcome history."),
        AdminModuleText.Text("Review lifecycle data"),
        AdminPageKey.Lifecycle);

    public AdminPageKey PageKey => AdminPageKey.Scoring;
    public NonEmptyString? Subtitle => SubtitleText;
    public AdminPageEmptyState? EmptyState => Empty;
    public IReadOnlyList<AdminChartDefinition> Charts { get; } =
    [
        new("chart-scoring-hist", "Evidence Score Distribution", "Histogram derived from deterministic evidence-completeness scores.", AdminChartKind.Histogram, 0, 1, "Open projects", 310),
        new("chart-scoring-calib", "Fill Probability Calibration", "Observed award share compared with reference calibration across score bands.", AdminChartKind.CalibrationLine, 1, 2, "Realized fill (%)", 310)
    ];
}

public sealed class TelemetryPageModule : IAdminPageModule
{
    private static readonly NonEmptyString SubtitleText = AdminModuleText.Text("Monitor pipeline queues, worker concurrency, HTTP status health, and parser DOM drift per field.");
    private static readonly AdminPageEmptyState Empty = new(
        AdminModuleText.Text("Telemetry stream is currently idle"),
        AdminModuleText.Text("Queue, worker, parser, and projection metrics appear after the pipeline runs."),
        AdminModuleText.Text("Open settings and storage"),
        AdminPageKey.Settings);

    public AdminPageKey PageKey => AdminPageKey.Telemetry;
    public NonEmptyString? Subtitle => SubtitleText;
    public AdminPageEmptyState? EmptyState => Empty;
    public IReadOnlyList<AdminChartDefinition> Charts { get; } =
    [
        new("chart-tel-drift", "Parser DOM Drift", "Observed parser fallback rate (%) by extracted field over time.", AdminChartKind.DriftLine, 0, 4, "Fallback rate (%)", 320)
    ];
}

public sealed class SettingsPageModule : IAdminPageModule
{
    private static readonly NonEmptyString SubtitleText = AdminModuleText.Text("Configure rate budgets, lifecycle intervals, encrypted session cookies, and analytics storage.");
    private static readonly AdminPageEmptyState Empty = new(
        AdminModuleText.Text("Using default runtime configuration"),
        AdminModuleText.Text("No Admin runtime overrides are saved yet. Validated changes are persisted through the settings repository."),
        AdminModuleText.Text("Return to overview"),
        AdminPageKey.Overview);

    public AdminPageKey PageKey => AdminPageKey.Settings;
    public NonEmptyString? Subtitle => SubtitleText;
    public AdminPageEmptyState? EmptyState => Empty;
    public IReadOnlyList<AdminChartDefinition> Charts { get; } =
    [
        new("chart-settings-storage", "Storage and Archive Growth", "Observed storage footprint (MB) across SQLite, DuckDB, and Parquet archives.", AdminChartKind.StorageArea, 0, 3, "Disk usage (MB)", 310)
    ];
}
