using System.Text.Json;
using ApexCharts;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MostaqlK.Admin.Components;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Security;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MudBlazor;
using MudBlazor.Services;

namespace MostaqlK.Admin.Tests;

public sealed class PopulatedDashboardComponentTests
{
    private static readonly AdminPageCatalog Catalog = new(AdminPageModules.All, AdminExclusiveChartModules.All, []);

    private static readonly string[] Pages =
    [
        "overview", "lifecycle", "economics", "skills", "clients", "freelancers",
        "timing", "content", "scoring", "telemetry", "settings",
    ];

    [Theory]
    [InlineData("overview")]
    [InlineData("lifecycle")]
    [InlineData("economics")]
    [InlineData("skills")]
    [InlineData("clients")]
    [InlineData("freelancers")]
    [InlineData("timing")]
    [InlineData("content")]
    [InlineData("scoring")]
    [InlineData("telemetry")]
    [InlineData("settings")]
    public async Task Populated_fixture_renders_terminal_cards_every_chart_and_table_rows(string page) // boundary: xUnit MemberData supplies raw literals
    {
        var envelope = LoadEnvelope(page);
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(
            Result<QueryEnvelope<DashboardPayload>>.Ok(envelope)));
        await using var context = CreateContext(dashboard);

        var pageKey = AdminPageKey.From(PlainString.From(page));
        var cut = RenderDashboard(context, new AdminShellState(), pageKey);
        await cut.WaitForAssertionAsync(() =>
        {
            Assert.Equal(envelope.Status.ToWire().Value, cut.Find(".query-status .status-badge").TextContent.Trim(), ignoreCase: true);
            Assert.NotEmpty(cut.FindAll(".chart-panel"));
        }, TimeSpan.FromSeconds(10));

        Assert.DoesNotContain("loading-state", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("state-panel error", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Dashboard data could not be loaded", cut.Markup, StringComparison.OrdinalIgnoreCase);

        var charts = cut.FindAll(".chart-panel");
        Assert.Equal(Catalog.ChartsFor(pageKey).Count, charts.Count);
        var populatedCharts = charts.Count(chart => chart.QuerySelectorAll(".chart-empty").Length == 0);
        foreach (var chart in charts)
        {
            Assert.Empty(chart.QuerySelectorAll(".chart-empty"));
            Assert.True(chart.QuerySelectorAll(".chart-data-details tbody tr").Length > 0);
            Assert.True(chart.QuerySelectorAll(".apex-chart").Length > 0,
                $"{page}/{chart.QuerySelector("h3")?.TextContent} rendered no Apex chart surface.");
        }

        Assert.DoesNotContain("Partial result", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Stale projection", cut.Markup, StringComparison.Ordinal);

        var cards = cut.FindAll(".metric-card");
        Assert.NotEmpty(cards);
        Assert.All(cards, card => Assert.False(string.IsNullOrWhiteSpace(card.QuerySelector(".metric-value")?.TextContent)));
        Assert.Equal(charts.Count, populatedCharts);
        Assert.NotEmpty(cut.FindAll(".table-zone tbody tr"));
    }

    [Fact]
    public void Populated_fixture_covers_the_complete_route_and_chart_catalog()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(FixturePath()));
        Assert.Equal(11, document.RootElement.EnumerateObject().Count());
        var expectedStatus = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["overview"] = "ok",
            ["lifecycle"] = "ok",
            ["economics"] = "ok",
            ["skills"] = "ok",
            ["clients"] = "ok",
            ["freelancers"] = "ok",
            ["timing"] = "ok",
            ["content"] = "ok",
            ["scoring"] = "ok",
            ["telemetry"] = "ok",
            ["settings"] = "ok",
        };
        var chartCount = 0;
        foreach (var page in Pages)
        {
            var envelope = document.RootElement.GetProperty(page);
            // Pinned to the switch in DashboardQueryService, which the every-page status theory asserts.
            Assert.Equal(expectedStatus[page], envelope.GetProperty("status").GetString());
            Assert.True(envelope.GetProperty("sampleCount").GetInt32() > 0);
            Assert.True(envelope.GetProperty("data").GetProperty("cards").GetArrayLength() >= 4);
            chartCount += Catalog.ChartsFor(AdminPageKey.From(PlainString.From(page))).Count;
        }

        Assert.Equal(20, chartCount);
    }

    private static QueryEnvelope<DashboardPayload> LoadEnvelope(string page)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(FixturePath()));
        return JsonSerializer.Deserialize<QueryEnvelope<DashboardPayload>>(
            document.RootElement.GetProperty(page).GetRawText(),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })
            ?? throw new InvalidDataException($"Missing populated fixture for {page}.");
    }

    private static string FixturePath()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "tests", "Fixtures", "populated-dashboard.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new FileNotFoundException("Could not locate tests/Fixtures/populated-dashboard.json.");
    }

    private static BunitContext CreateContext(IDashboardQueryService dashboard)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var services = new ServiceCollection();
        services.AddHttpClient();
        services.AddMudServices();
        services.AddApexCharts();
        services.AddSingleton(dashboard);
        services.AddSingleton<IExportService>(new FakeExportService());
        services.AddSingleton<IPipelineCoordinator>(new FakePipelineCoordinator());
        services.AddSingleton<ISettingsRepository>(new MemorySettingsRepository());
        services.AddSingleton<IAdminAuditService, RecordingAuditService>();
        services.AddSingleton(new SourceRegistry([]));
        services.AddSingleton(Catalog);
        foreach (var descriptor in services)
        {
            context.Services.Add(descriptor);
        }

        context.Render<MudThemeProvider>();
        return context;
    }

    private static IRenderedComponent<IComponent> RenderDashboard(BunitContext context, AdminShellState shell, AdminPageKey pageKey)
    {
        RenderFragment content = builder =>
        {
            builder.OpenComponent<CascadingValue<AdminShellState>>(0);
            builder.AddAttribute(1, "Value", shell);
            builder.AddAttribute(2, "ChildContent", (RenderFragment)(child =>
            {
                child.OpenComponent<DashboardPage>(0);
                child.AddAttribute(1, "PageKey", pageKey);
                child.CloseComponent();
            }));
            builder.CloseComponent();
        };
        return context.Render(content);
    }

}
