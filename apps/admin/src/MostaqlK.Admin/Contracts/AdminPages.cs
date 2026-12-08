using MostaqlK.Core.Types.Brands;

namespace MostaqlK.Admin.Contracts;

public static class AdminPages
{
    public static readonly IReadOnlyList<AdminPageDefinition> All =
    [
        new(AdminPageKey.Overview.Value, "Overview", "Market Overview", "layout-grid"),
        new(AdminPageKey.Lifecycle.Value, "Lifecycle & Velocity", "Market Overview", "clock"),
        new(AdminPageKey.Economics.Value, "Economics & Pricing", "Market Overview", "trending-up"),
        new(AdminPageKey.Skills.Value, "Skills & Niches", "Supply & Demand", "scatter-chart"),
        new(AdminPageKey.Clients.Value, "Clients & Owners", "Supply & Demand", "building-2"),
        new(AdminPageKey.Freelancers.Value, "Freelancers & Bidders", "Supply & Demand", "users"),
        new(AdminPageKey.Timing.Value, "Timing & Heatmaps", "Intelligence", "calendar-clock"),
        new(AdminPageKey.Content.Value, "Content & Briefs", "Intelligence", "file-text"),
        new(AdminPageKey.Scoring.Value, "Sniper & Scoring", "Intelligence", "crosshair"),
        new(AdminPageKey.Telemetry.Value, "Scraper & Telemetry", "Operations", "activity"),
        new(AdminPageKey.Settings.Value, "Settings & Storage", "Operations", "sliders-horizontal"),
    ];

    public static string Route(string key) =>
        AdminPageKey.TryFrom(key, out AdminPageKey pageKey)
            ? pageKey.ToRoute()
            : $"/admin/{key}";
}

public sealed record AdminPageDefinition(string Key, string Title, string Group, string Icon);
