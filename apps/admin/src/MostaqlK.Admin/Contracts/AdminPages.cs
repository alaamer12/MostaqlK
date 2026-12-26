using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using static MostaqlK.Admin.Analytics.TypedArgs;

namespace MostaqlK.Admin.Contracts;

public static class AdminPages
{
    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    public static readonly IReadOnlyList<AdminPageDefinition> All =
    [
        new(AdminPageKey.Overview, Text("Overview"), Text("Market Overview"), Text("layout-grid")),
        new(AdminPageKey.Lifecycle, Text("Lifecycle & Velocity"), Text("Market Overview"), Text("clock")),
        new(AdminPageKey.Economics, Text("Economics & Pricing"), Text("Market Overview"), Text("trending-up")),
        new(AdminPageKey.Skills, Text("Skills & Niches"), Text("Supply & Demand"), Text("scatter-chart")),
        new(AdminPageKey.Clients, Text("Clients & Owners"), Text("Supply & Demand"), Text("building-2")),
        new(AdminPageKey.Freelancers, Text("Freelancers & Bidders"), Text("Supply & Demand"), Text("users")),
        new(AdminPageKey.Timing, Text("Timing & Heatmaps"), Text("Intelligence"), Text("calendar-clock")),
        new(AdminPageKey.Content, Text("Content & Briefs"), Text("Intelligence"), Text("file-text")),
        new(AdminPageKey.Scoring, Text("Sniper & Scoring"), Text("Intelligence"), Text("crosshair")),
        new(AdminPageKey.Telemetry, Text("Scraper & Telemetry"), Text("Operations"), Text("activity")),
        new(AdminPageKey.Settings, Text("Settings & Storage"), Text("Operations"), Text("sliders-horizontal")),
        new(AdminPageKey.Parity, Text("Capability Parity"), Text("Operations"), Text("database")),
        new(AdminPageKey.Access, Text("Access & Plans"), Text("Operations"), Text("shield-check")),
    ];

    public static NonEmptyString Route(AdminPageKey key) => key.ToRoute();
}

public sealed record AdminPageDefinition(AdminPageKey Key, NonEmptyString Title, NonEmptyString Group, NonEmptyString Icon);
