using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Contracts;

public static class AdminPages
{
    public static readonly IReadOnlyList<AdminPageDefinition> All =
    [
        new(AdminPageKey.Overview.ToString(), "Overview", "Market Overview", "layout-grid"),
        new(AdminPageKey.Lifecycle.ToString(), "Lifecycle & Velocity", "Market Overview", "clock"),
        new(AdminPageKey.Economics.ToString(), "Economics & Pricing", "Market Overview", "trending-up"),
        new(AdminPageKey.Skills.ToString(), "Skills & Niches", "Supply & Demand", "scatter-chart"),
        new(AdminPageKey.Clients.ToString(), "Clients & Owners", "Supply & Demand", "building-2"),
        new(AdminPageKey.Freelancers.ToString(), "Freelancers & Bidders", "Supply & Demand", "users"),
        new(AdminPageKey.Timing.ToString(), "Timing & Heatmaps", "Intelligence", "calendar-clock"),
        new(AdminPageKey.Content.ToString(), "Content & Briefs", "Intelligence", "file-text"),
        new(AdminPageKey.Scoring.ToString(), "Sniper & Scoring", "Intelligence", "crosshair"),
        new(AdminPageKey.Telemetry.ToString(), "Scraper & Telemetry", "Operations", "activity"),
        new(AdminPageKey.Settings.ToString(), "Settings & Storage", "Operations", "sliders-horizontal"),
    ];

    public static string Route(string key) =>
        AdminPageKey.TryFrom(PlainString.From(key), out AdminPageKey pageKey)
            ? pageKey.ToRoute().Value
            : $"/admin/{key}";
}

public sealed record AdminPageDefinition(string Key, string Title, string Group, string Icon);
