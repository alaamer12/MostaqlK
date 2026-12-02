namespace MostaqlK.Admin.Contracts;

public static class AdminPages
{
    public static readonly IReadOnlyList<AdminPageDefinition> All =
    [
        new("overview", "Overview", "Market Overview", "layout-grid"),
        new("lifecycle", "Lifecycle & Velocity", "Market Overview", "clock"),
        new("economics", "Economics & Pricing", "Market Overview", "trending-up"),
        new("skills", "Skills & Niches", "Supply & Demand", "scatter-chart"),
        new("clients", "Clients & Owners", "Supply & Demand", "building-2"),
        new("freelancers", "Freelancers & Bidders", "Supply & Demand", "users"),
        new("timing", "Timing & Heatmaps", "Intelligence", "calendar-clock"),
        new("content", "Content & Briefs", "Intelligence", "file-text"),
        new("scoring", "Sniper & Scoring", "Intelligence", "crosshair"),
        new("telemetry", "Scraper & Telemetry", "Operations", "activity"),
        new("settings", "Settings & Storage", "Operations", "sliders-horizontal"),
    ];

    public static string Route(string key) => $"/admin/{key}";
}

public sealed record AdminPageDefinition(string Key, string Title, string Group, string Icon);
