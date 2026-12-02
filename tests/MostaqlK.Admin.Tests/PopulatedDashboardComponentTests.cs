using System.Text.Json;
using ApexCharts;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MostaqlK.Admin.Components;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Security;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MudBlazor;
using MudBlazor.Services;

namespace MostaqlK.Admin.Tests;

public sealed class PopulatedDashboardComponentTests
{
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
    public async Task Populated_fixture_renders_terminal_cards_every_chart_and_table_rows(string page)
    {
        var envelope = LoadEnvelope(page);
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(
            Result<QueryEnvelope<DashboardPayload>>.Ok(envelope)));
        await using var context = CreateContext(dashboard);

        var cut = RenderDashboard(context, new AdminShellState(), page);
        await cut.WaitForAssertionAsync(() =>
        {
            Assert.Equal(envelope.Status, cut.Find(".query-status .status-badge").TextContent.Trim(), ignoreCase: true);
            Assert.NotEmpty(cut.FindAll(".chart-panel"));
        }, TimeSpan.FromSeconds(10));

        Assert.DoesNotContain("loading-state", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("state-panel error", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Dashboard data could not be loaded", cut.Markup, StringComparison.OrdinalIgnoreCase);

        var charts = cut.FindAll(".chart-panel");
        Assert.Equal(AdminPageCatalog.ChartsFor(page).Count, charts.Count);
        var populatedCharts = charts.Count(chart => chart.QuerySelectorAll(".chart-empty").Length == 0);
        foreach (var chart in charts.Where(chart => chart.QuerySelectorAll(".chart-empty").Length == 0))
        {
            Assert.True(chart.QuerySelectorAll(".chart-data-details tbody tr").Length > 0);
            Assert.True(chart.QuerySelectorAll(".apex-chart, .matrix-chart, .bridge-chart, .distribution-chart").Length > 0,
                $"{page}/{chart.QuerySelector("h3")?.TextContent} rendered no chart surface.");
        }

        // The badge must be backed by what the panels show, exactly as DashboardQueryService computes it.
        switch (envelope.Status?.ToLowerInvariant())
        {
            case "unavailable":
                Assert.Contains("capability is unavailable", cut.Find(".state-panel").TextContent, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(0, populatedCharts);
                Assert.Empty(cut.FindAll(".table-zone tbody tr"));
                break;
            case "partial":
                // Partial can be partial inside one chart position: the series exists but the
                // service has no fact for some labels, which the data table prints as the marker.
                var missingCells = cut.FindAll(".chart-data-details tbody td")
                    .Count(cell => cell.TextContent.Trim() == "—");
                Assert.True(populatedCharts > 0, $"{page} is partial but no chart position holds data.");
                Assert.True(populatedCharts < charts.Count || missingCells > 0,
                    $"{page} is partial although every chart position and value cell is populated.");
                Assert.NotEmpty(cut.FindAll(".table-zone tbody tr"));
                break;
            default:
                var cards = cut.FindAll(".metric-card");
                Assert.NotEmpty(cards);
                Assert.All(cards, card => Assert.False(string.IsNullOrWhiteSpace(card.QuerySelector(".metric-value")?.TextContent)));
                Assert.Equal(charts.Count, populatedCharts);
                if (page != "settings")
                {
                    Assert.NotEmpty(cut.FindAll(".table-zone tbody tr"));
                }

                break;
        }
    }

    [Fact]
    public void Populated_fixture_covers_the_complete_route_and_chart_catalog()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(FixturePath()));
        Assert.Equal(11, document.RootElement.EnumerateObject().Count());
        var expectedStatus = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["overview"] = "partial",
            ["lifecycle"] = "partial",
            ["economics"] = "ok",
            ["skills"] = "ok",
            ["clients"] = "ok",
            ["freelancers"] = "unavailable",
            ["timing"] = "ok",
            ["content"] = "ok",
            ["scoring"] = "partial",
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
            chartCount += AdminPageCatalog.ChartsFor(page).Count;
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
        services.AddSingleton<ISettingsRepository>(new FakeSettingsRepository());
        services.AddSingleton<IAdminAuditService, FakeAuditService>();
        services.AddSingleton(new SourceRegistry([]));
        foreach (var descriptor in services)
        {
            context.Services.Add(descriptor);
        }

        context.Render<MudThemeProvider>();
        return context;
    }

    private static IRenderedComponent<IComponent> RenderDashboard(BunitContext context, AdminShellState shell, string pageKey)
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

    private sealed class FakeDashboardService(Func<DashboardQuery, CancellationToken, Task<Result<QueryEnvelope<DashboardPayload>>>> handler)
        : IDashboardQueryService
    {
        public Task<Result<QueryEnvelope<DashboardPayload>>> QueryAsync(
            DashboardQuery query,
            CancellationToken cancellationToken = default) => handler(query, cancellationToken);
    }

    private sealed class FakeExportService : IExportService
    {
        public Task<Result<ExportFile>> ExportAsync(ExportRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<ExportFile>.Ok(new ExportFile("test"u8.ToArray(), "fixture.csv", "text/csv")));
    }

    private sealed class FakePipelineCoordinator : IPipelineCoordinator
    {
        public Task<Result<PipelineStatus>> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<PipelineStatus>.Ok(new PipelineStatus(true, 2, 0, 0, 0, null, null, [])));
        public Task<Result<OperationReference>> RunNowAsync(string source, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<OperationReference>.Ok(new OperationReference($"op-{source}", "queued", DateTimeOffset.UtcNow)));
        public Task<Result<bool>> SetRunningAsync(bool isRunning, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<bool>.Ok(true));
        public Task<Result<bool>> SetSourceEnabledAsync(string source, bool enabled, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<bool>.Ok(true));
    }

    private sealed class FakeAuditService : IAdminAuditService
    {
        public Task RecordAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task RecordSystemAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        public T Get<T>(SourceId source, string key, T fallback) => fallback;
        public void Set<T>(SourceId source, string key, T value) => throw new NotSupportedException();
        public bool Contains(SourceId source, string key) => false;
        public T GetGlobal<T>(string key, T fallback) => fallback;
        public void SetGlobal<T>(string key, T value) => throw new NotSupportedException();
        public bool ContainsGlobal(string key) => false;
    }
}
