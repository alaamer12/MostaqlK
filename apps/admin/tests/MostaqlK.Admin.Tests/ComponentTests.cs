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
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MudBlazor;
using MudBlazor.Services;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

[assembly: Parallelization(Mode = ParallelMode.Collections)]

namespace MostaqlK.Admin.Tests;

public sealed class ComponentTests
{
    private static readonly AdminPageCatalog Catalog = new(AdminPageModules.All, AdminExclusiveChartModules.All, []);

    [Fact]
    public async Task NavigationUsesAllElevenFrozenRoutesAndMarksTheActiveRoute()
    {
        await using var context = CreateContext();
        var cut = context.Render<AdminNavigation>(parameters => parameters
            .Add(p => p.Pages, AdminPages.All)
            .Add(p => p.CurrentPath, "/admin/overview"));

        var links = cut.FindAll("a.nav-link[href^='/admin/']");
        Assert.Equal(11, links.Count);
        Assert.Contains(links, link => string.Equals(link.GetAttribute("aria-current"), "page", StringComparison.Ordinal) && string.Equals(link.GetAttribute("href"), "/admin/overview", StringComparison.Ordinal));
        var groups = cut.FindAll("h2.nav-group-label").Select(label => label.TextContent).ToArray();
        Assert.Contains("Market Overview", groups, StringComparer.Ordinal);
        Assert.Contains("Supply & Demand", groups, StringComparer.Ordinal);
        Assert.Contains("Intelligence", groups, StringComparer.Ordinal);
        Assert.Contains("Operations", groups, StringComparer.Ordinal);
    }

    [Fact]
    public void CatalogDefinesTwentyChartPositionsAcrossElevenPages()
    {
        Assert.Equal(11, AdminPages.All.Count);
        Assert.Equal(20, AdminPages.All.Sum(page => Catalog.ChartsFor(page.Key).Count));
        Assert.All(AdminPages.All.SelectMany(page => Catalog.ChartsFor(page.Key)), chart => Assert.False(string.IsNullOrWhiteSpace(chart.Id)));
    }

    [Fact]
    public async Task DashboardShowsLoadingUntilTheServiceCompletes()
    {
        var completion = new TaskCompletionSource<Result<QueryEnvelope<DashboardPayload>>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dashboard = new FakeDashboardService((_, _) => completion.Task);
        await using var context = CreateContext(dashboard);
        var shell = new AdminShellState();

        var cut = RenderDashboard(context, shell, "overview");
        Assert.Contains("Loading dashboard", cut.Markup);

        completion.SetResult(Result<QueryEnvelope<DashboardPayload>>.Ok(Envelope(PopulatedPayload(), EnvelopeStatus.Ok)));
        await cut.WaitForAssertionAsync(() => Assert.Contains("Key metrics", cut.Markup));
    }

    [Fact]
    public async Task DashboardShowsRouteSpecificEmptyState()
    {
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(Envelope(EmptyPayload(), EnvelopeStatus.Ok, sampleCount: 0))));
        await using var context = CreateContext(dashboard);

        var cut = RenderDashboard(context, new AdminShellState(), "overview");
        await cut.WaitForAssertionAsync(() => Assert.Contains("No market data recorded yet", cut.Markup));
        Assert.Contains("Check scraper status", cut.Markup);
    }

    [Fact]
    public async Task DashboardShowsSafeErrorAndRetry()
    {
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Err(
            new DomainError(
                NonEmptyString.From(PlainString.From("analytics.unavailable")),
                NonEmptyString.From(PlainString.From("internal diagnostic")),
                NonEmptyString.From(PlainString.From("Analytics is temporarily unavailable."))))));
        await using var context = CreateContext(dashboard);

        var cut = RenderDashboard(context, new AdminShellState(), "overview");
        await cut.WaitForAssertionAsync(() => Assert.Contains("Dashboard data could not be loaded", cut.Markup));
        Assert.Contains("Analytics is temporarily unavailable.", cut.Markup);
        Assert.DoesNotContain("internal diagnostic", cut.Markup);
        Assert.Contains("Retry", cut.Markup);
    }

    [Fact]
    public async Task DashboardShowsStaleProjectionAndWarnings()
    {
        var payload = EmptyPayload();
        var envelope = Envelope(payload, EnvelopeStatus.Stale, projectionLag: TimeSpan.FromMinutes(42), warnings: [NonEmptyString.From(PlainString.From("Cohort history is incomplete"))]);
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(envelope)));
        await using var context = CreateContext(dashboard);

        var cut = RenderDashboard(context, new AdminShellState(), "overview");
        await cut.WaitForAssertionAsync(() => Assert.Contains("Stale projection", cut.Markup));
        Assert.Contains("Partial result", cut.Markup);
        Assert.Contains("Cohort history is incomplete", cut.Markup);
        Assert.Contains("42.0 minutes", cut.Markup);
    }

    [Fact]
    public async Task DashboardShowsPermissionStateFromEnvelopeStatus()
    {
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Err(
            new DomainError(
                NonEmptyString.From(PlainString.From("forbidden")),
                NonEmptyString.From(PlainString.From("forbidden")),
                NonEmptyString.From(PlainString.From("Administrator access required."))))));
        await using var context = CreateContext(dashboard);

        var cut = RenderDashboard(context, new AdminShellState(), "overview");
        await cut.WaitForAssertionAsync(() => Assert.Contains("Administrator access required", cut.Markup));
    }

    [Fact]
    public async Task DateAndCohortFiltersReinvokeTheService()
    {
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(Envelope(PopulatedPayload(), EnvelopeStatus.Ok))));
        await using var context = CreateContext(dashboard);
        var provider = context.Render<MudDialogProvider>();

        var cut = RenderDashboard(context, new AdminShellState(), "overview");
        await cut.WaitForAssertionAsync(() => Assert.Contains("Key metrics", cut.Markup));
        cut.FindAll("button").First(b => b.TextContent.Contains("Filters", StringComparison.Ordinal)).Click();
        await provider.WaitForAssertionAsync(() => Assert.NotEmpty(provider.FindAll("input[type='date']")));
        provider.FindAll("input[type='date']")[0].Change("2026-01-01");
        await cut.WaitForAssertionAsync(() => Assert.NotNull(dashboard.Queries[^1].FromUtc));

        var cohort = provider.FindAll("select").Single(select => select.QuerySelector("option[value='observed14']") is not null);
        cohort.Change("observed14");
        await cut.WaitForAssertionAsync(() => Assert.Equal(AnalyticsCohort.Observed14, dashboard.Queries[^1].Cohort));
    }

    [Fact]
    public async Task ClientsPageRendersOwnerFilterAndReinvokesTheService()
    {
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(Envelope(PopulatedPayload(), EnvelopeStatus.Ok))));
        await using var context = CreateContext(dashboard);
        var provider = context.Render<MudDialogProvider>();

        var cut = RenderDashboard(context, new AdminShellState(), "clients");
        await cut.WaitForAssertionAsync(() => Assert.Contains("Key metrics", cut.Markup));
        cut.FindAll("button").First(b => b.TextContent.Contains("Filters", StringComparison.Ordinal)).Click();
        await provider.WaitForAssertionAsync(() => Assert.NotEmpty(provider.FindAll("input[placeholder='Exact projected owner key']")));
        provider.Find("input[placeholder='Exact projected owner key']").Change("owner-42");

        await cut.WaitForAssertionAsync(() => Assert.Equal("owner-42", dashboard.Queries[^1].Filters?[FilterKey.OwnerKey].Value));
    }

    [Fact]
    public async Task TelemetryPageRendersBacklogStatusFilterAndReinvokesTheService()
    {
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(Envelope(PopulatedPayload(), EnvelopeStatus.Ok))));
        await using var context = CreateContext(dashboard);
        var provider = context.Render<MudDialogProvider>();

        var cut = RenderDashboard(context, new AdminShellState(), "telemetry");
        await cut.WaitForAssertionAsync(() => Assert.Contains("Key metrics", cut.Markup));
        cut.FindAll("button").First(b => b.TextContent.Contains("Filters", StringComparison.Ordinal)).Click();
        await provider.WaitForAssertionAsync(() => Assert.NotEmpty(provider.FindAll("input[list='status-options']")));
        provider.Find("input[list='status-options']").Change("failed");

        await cut.WaitForAssertionAsync(() => Assert.Equal("failed", dashboard.Queries[^1].Filters?[FilterKey.Status].Value));
    }

    [Theory]
    [InlineData("mostaql", "mostaql")]
    [InlineData("all", null)]
    public async Task DeepLinkedSourceSynchronizesTheShellWithoutARefreshLoop(string sourceParameter, string? expectedSource) // boundary: xUnit InlineData supplies raw literals
    {
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(Envelope(PopulatedPayload(), EnvelopeStatus.Ok))));
        await using var context = CreateContext(dashboard, registry: new SourceRegistry([MostaqlSource.Instance]));
        var shell = new AdminShellState { Source = SourceId.From(PlainString.From("prior-source")) };

        var cut = RenderDashboard(context, shell, "overview", sourceParameter);
        await cut.WaitForAssertionAsync(() => Assert.Single(dashboard.Queries));

        SourceId? expected = expectedSource is null ? null : SourceId.From(PlainString.From(expectedSource));
        Assert.Equal(expected, shell.Source);
        Assert.Equal(expected, dashboard.Queries[0].Source);
    }

    [Fact]
    public async Task DeepLinkUrlEnhancementFailureKeepsTheLoadedDataVisible()
    {
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(Envelope(PopulatedPayload(), EnvelopeStatus.Ok))));
        var js = new FakeAdminInterop
        {
            UrlFailure = new InvalidOperationException("JavaScript interop calls cannot be issued at this time.")
        };
        await using var context = CreateContext(dashboard, registry: new SourceRegistry([MostaqlSource.Instance]), js: js);

        var cut = RenderDashboard(context, new AdminShellState(), "overview", sourceParameter: "all");
        await cut.WaitForAssertionAsync(() => Assert.Contains("Key metrics", cut.Markup));

        Assert.Contains("adminInterop.replaceUrl", js.Identifiers, StringComparer.Ordinal);
        Assert.DoesNotContain("inline-notice error", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("failed unexpectedly", cut.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Dashboard data could not be loaded", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExportFailureIsReportedInsteadOfASuccessToast()
    {
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(Envelope(PopulatedPayload(), EnvelopeStatus.Ok))));
        var js = new FakeAdminInterop
        {
            ExportResult = new AdminExportDownload(PlainBool.From(false), PlainInt.From(401), PlainString.From("Analytics request failed"))
        };
        await using var context = CreateContext(dashboard, js: js);

        var cut = RenderDashboard(context, new AdminShellState(), "overview");
        await cut.WaitForAssertionAsync(() => Assert.Contains("Key metrics", cut.Markup));
        cut.FindAll("button").Single(button => button.TextContent.Contains("Export CSV")).Click();

        await cut.WaitForAssertionAsync(() => Assert.Contains("adminInterop.downloadExport", js.Identifiers, StringComparer.Ordinal));
        cut.WaitForAssertion(() => Assert.Contains("The export failed with status 401. Analytics request failed", cut.Markup));
        Assert.Contains("Key metrics", cut.Markup);
        Assert.DoesNotContain("Export request sent", cut.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Export complete", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ScoringCapIsLabeledAsTopLoadedRowsWithoutKeysetPromises()
    {
        var rows = Enumerable.Range(0, 100).Select(index => new TableRow(new Dictionary<NonEmptyString, PlainString?>
        {
            [NonEmptyString.From(PlainString.From("score"))] = PlainString.From(index.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            [NonEmptyString.From(PlainString.From("sort:score"))] = PlainString.From(index.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        })).ToArray();
        var payload = new DashboardPayload([], [], [],
            new DataTable(
                [new TableColumn(
                    NonEmptyString.From(PlainString.From("score")),
                    NonEmptyString.From(PlainString.From("Score")),
                    NonEmptyString.From(PlainString.From("numeric")))],
                rows,
                NonNegativeInt.From(PlainInt.From(500))),
            []);
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(Envelope(payload, EnvelopeStatus.Partial, sampleCount: 500))));
        await using var context = CreateContext(dashboard);

        var cut = RenderDashboard(context, new AdminShellState(), "scoring");
        await cut.WaitForAssertionAsync(() => Assert.Contains("Top 100 loaded records", cut.Markup));
        Assert.Contains("Showing 100 of 500 matching rows (loaded cap)", cut.Markup);
        Assert.DoesNotContain("Keyset pagination", cut.Markup);
    }

    [Fact]
    public async Task LifecycleTierFilterReinvokesTheServiceWithTheRealQueryFilter()
    {
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(
            Envelope(LifecyclePayload(), EnvelopeStatus.Ok))));
        await using var context = CreateContext(dashboard);
        var provider = context.Render<MudDialogProvider>();

        var cut = RenderDashboard(context, new AdminShellState(), "lifecycle");
        await cut.WaitForAssertionAsync(() => Assert.Contains("Lifecycle &amp; Velocity records", cut.Markup));
        cut.FindAll("button").First(b => b.TextContent.Contains("Filters", StringComparison.Ordinal)).Click();
        await provider.WaitForAssertionAsync(() => Assert.True(provider.Markup.Contains("lt_100", StringComparison.Ordinal), provider.Markup));
        var tierButton = provider.Find("option[value='lt_100']").ParentElement;
        Assert.NotNull(tierButton);
        tierButton.Change("lt_100");

        await cut.WaitForAssertionAsync(() =>
        {
            Assert.True(dashboard.Queries.Count >= 2);
            Assert.Equal("lt_100", dashboard.Queries[^1].Filters?[FilterKey.BudgetBand].Value);
            Assert.Equal(AdminPageKey.Lifecycle, dashboard.Queries[^1].Page);
        });
    }

    [Fact]
    public async Task ScoringInspectUsesTheSelectedServiceRow()
    {
        var payload = new DashboardPayload([], [], [], ScoringTable(), [NonEmptyString.From(PlainString.From("Model v1 uses disclosed components"))]);
        var dashboard = new FakeDashboardService((_, _) => Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(Envelope(payload, EnvelopeStatus.Ok))));
        await using var context = CreateContext(dashboard);
        var provider = context.Render<MudDialogProvider>();

        var cut = RenderDashboard(context, new AdminShellState(), "scoring");
        await cut.WaitForAssertionAsync(() => Assert.Contains("Inspect", cut.Markup));
        cut.FindAll("button").Single(button => button.TextContent.Contains("Inspect")).Click();
        await provider.WaitForAssertionAsync(() => Assert.Contains("Inspect opportunity", provider.Markup));
        Assert.Contains("Real opportunity title", provider.Markup);
        Assert.Contains("94", provider.Markup);
    }

    [Fact]
    public async Task TelemetryDisablesCommandsWhileStatusIsUnavailable()
    {
        var completion = new TaskCompletionSource<Result<PipelineStatus>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pipeline = new FakePipelineCoordinator { StatusHandler = _ => completion.Task };
        await using var context = CreateContext(pipeline: pipeline);

        var cut = RenderTelemetry(context, new AdminShellState());
        var runButton = cut.FindAll("button").Single(button => button.TextContent.Contains("Run poll now"));
        Assert.True(runButton.HasAttribute("disabled"));
        completion.SetResult(Result<PipelineStatus>.Ok(new PipelineStatus(
            PlainBool.True,
            PositiveInt.From(PlainInt.From(2)),
            NonNegativeInt.From(PlainInt.From(1)),
            NonNegativeInt.From(PlainInt.From(4)),
            NonNegativeDouble.From(PlainDouble.From(2.5)),
            UtcTimestamp.Now(),
            null,
            [new SourcePipelineStatus(SourceId.Mostaql, PlainBool.True, PlainBool.False, NonNegativeInt.From(PlainInt.From(4)), NonNegativeInt.From(PlainInt.From(1)), NonNegativeDouble.From(PlainDouble.From(2.5)), UtcTimestamp.Now(), null)])));
        await cut.WaitForAssertionAsync(() => Assert.False(cut.FindAll("button")
            .Single(button => button.TextContent.Contains("Run poll now"))
            .HasAttribute("disabled")));
    }

    [Fact]
    public async Task TelemetryScopeCopyDistinguishesPollTargetFromGlobalPause()
    {
        var pipeline = new FakePipelineCoordinator();
        await using var context = CreateContext(pipeline: pipeline);

        var cut = RenderTelemetry(context, new AdminShellState());
        await cut.WaitForAssertionAsync(() => Assert.Contains("Queue depth", cut.Markup));
        Assert.Contains("Poll target", cut.Markup);
        Assert.Contains("Pause pipeline globally", cut.Markup);
        Assert.Contains("Pause/resume and status refresh apply to the global pipeline", cut.Markup);

        cut.FindAll("button").Single(button => button.TextContent.Contains("Pause pipeline globally")).Click();
        await cut.WaitForAssertionAsync(() => Assert.Equal(PlainBool.False, Assert.Single(pipeline.SetRunningCalls)));
    }

    [Fact]
    public async Task TelemetryCommandFailureIsVisibleAndDoesNotClaimSuccess()
    {
        var pipeline = new FakePipelineCoordinator
        {
            StatusHandler = _ => Task.FromResult(Result<PipelineStatus>.Ok(new PipelineStatus(
                PlainBool.True,
                PositiveInt.From(PlainInt.From(2)),
                NonNegativeInt.From(PlainInt.From(1)),
                NonNegativeInt.From(PlainInt.From(4)),
                NonNegativeDouble.From(PlainDouble.From(2.5)),
                UtcTimestamp.Now(),
                null,
                [new SourcePipelineStatus(SourceId.Mostaql, PlainBool.True, PlainBool.False, NonNegativeInt.From(PlainInt.From(4)), NonNegativeInt.From(PlainInt.From(1)), NonNegativeDouble.From(PlainDouble.From(2.5)), UtcTimestamp.Now(), null)]))),
            RunHandler = (source, _) => Task.FromResult(Result<OperationReference>.Err(new DomainError(
                NonEmptyString.From(PlainString.From("pipeline.busy")),
                NonEmptyString.From(PlainString.From("internal")),
                NonEmptyString.From(PlainString.From("The pipeline is already running a poll.")))))
        };
        await using var context = CreateContext(pipeline: pipeline);

        var cut = RenderTelemetry(context, new AdminShellState());
        await cut.WaitForAssertionAsync(() => Assert.Contains("Queue depth", cut.Markup));
        cut.FindAll("button").Single(button => button.TextContent.Contains("Run poll now")).Click();
        await cut.WaitForAssertionAsync(() => Assert.Contains("The pipeline is already running a poll.", cut.Markup));
        Assert.DoesNotContain("Poll request accepted", cut.Markup);
    }

    [Fact]
    public async Task SettingsEditorRejectsCrossFieldValidationBeforeSaving()
    {
        var settings = new FakeSettingsRepository();
        await using var context = CreateContext(settings: settings);
        var cut = context.Render<SettingsEditor>();

        var autoClose = cut.FindAll("div.filter-field")[7].QuerySelector("input")!;
        await autoClose.InputAsync("10");
        cut.Find("button[type='submit']").Click();

        await cut.WaitForAssertionAsync(() => Assert.Contains("auto-close check must be after the active cutoff", cut.Markup.ToLowerInvariant()));
        Assert.False(settings.Global.ContainsKey(AdminRuntimeSettings.StorageKey));
    }

    [Fact]
    public void RuntimeSettingsValidatorAcceptsSafeBoundariesAndRejectsUnsafeValues()
    {
        var valid = new AdminRuntimeSettings();
        Assert.Empty(valid.Validate());

        valid.AutoCloseCheckDays = 10;
        Assert.Contains(valid.Validate(), error => error.Primitive.Value.Contains("after the active cutoff", StringComparison.OrdinalIgnoreCase));

        valid.AutoCloseCheckDays = 21.5;
        valid.SteadyMaxRpm = 29;
        Assert.Contains(valid.Validate(), error => error.Primitive.Value.Contains("between 1 and 28", StringComparison.OrdinalIgnoreCase));
    }

    private static BunitContext CreateContext(
        FakeDashboardService? dashboard = null,
        FakePipelineCoordinator? pipeline = null,
        FakeSettingsRepository? settings = null,
        SourceRegistry? registry = null,
        FakeAdminInterop? js = null)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var services = new ServiceCollection();
        services.AddHttpClient();
        services.AddMudServices();
        services.AddApexCharts();
        services.AddSingleton<IDashboardQueryService>(dashboard ?? new FakeDashboardService((_, _) =>
            Task.FromResult(Result<QueryEnvelope<DashboardPayload>>.Ok(Envelope(EmptyPayload(), EnvelopeStatus.Ok, sampleCount: 0)))));
        services.AddSingleton<IExportService>(new FakeExportService());
        services.AddSingleton<IPipelineCoordinator>(pipeline ?? new FakePipelineCoordinator());
        services.AddSingleton<ISettingsRepository>(settings ?? new FakeSettingsRepository());
        services.AddSingleton<IAdminAuditService, FakeAuditService>();
        services.AddSingleton(registry ?? new SourceRegistry([]));
        services.AddSingleton(Catalog);
        if (js is not null)
        {
            services.AddSingleton<IJSRuntime>(js);
        }

        foreach (var descriptor in services)
        {
            context.Services.Add(descriptor);
        }

        context.Render<MudThemeProvider>();
        return context;
    }

    private static IRenderedComponent<IComponent> RenderDashboard(BunitContext context, AdminShellState shell, string pageKey, string? sourceParameter = null)
    {
        if (sourceParameter is not null)
        {
            context.Services.GetRequiredService<NavigationManager>().NavigateTo(
                $"/admin/{pageKey}?source={Uri.EscapeDataString(sourceParameter)}");
        }

        RenderFragment content = builder =>
        {
            builder.OpenComponent<CascadingValue<AdminShellState>>(0);
            builder.AddAttribute(1, "Value", shell);
            builder.AddAttribute(2, "ChildContent", (RenderFragment)(child =>
            {
                child.OpenComponent<DashboardPage>(0);
                child.AddAttribute(1, "PageKey", AdminPageKey.From(PlainString.From(pageKey)));
                child.CloseComponent();
            }));
            builder.CloseComponent();
        };
        return context.Render(content);
    }

    private static IRenderedComponent<IComponent> RenderTelemetry(BunitContext context, AdminShellState shell)
    {
        RenderFragment content = builder =>
        {
            builder.OpenComponent<CascadingValue<AdminShellState>>(0);
            builder.AddAttribute(1, "Value", shell);
            builder.AddAttribute(2, "ChildContent", (RenderFragment)(child =>
            {
                child.OpenComponent<TelemetryControls>(0);
                child.CloseComponent();
            }));
            builder.CloseComponent();
        };
        return context.Render(content);
    }

    private static QueryEnvelope<DashboardPayload> Envelope(
        DashboardPayload payload,
        EnvelopeStatus status,
        TimeSpan? projectionLag = null,
        IReadOnlyList<NonEmptyString>? warnings = null,
        int sampleCount = 120) => new(
        payload,
        NonEmptyString.From(PlainString.From("mostaql")),
        NonEmptyString.From(PlainString.From("SAR")),
        UtcTimestamp.Now(),
        projectionLag ?? TimeSpan.FromSeconds(4),
        NonNegativeInt.From(PlainInt.From(sampleCount)),
        AnalyticsCohort.Observed21,
        NonEmptyString.From(PlainString.From("Fixture-backed component-test envelope; not production evidence.")),
        warnings ?? [],
        status);

    private static DashboardPayload EmptyPayload() => new([], [], [], null, []);

    private static DashboardPayload PopulatedPayload() => new(
        [new MetricCard(
            NonEmptyString.From(PlainString.From("discoveries")),
            NonEmptyString.From(PlainString.From("Discoveries")),
            NonEmptyString.From(PlainString.From("124")),
            NonEmptyString.From(PlainString.From("+6.9%")),
            MetricStatus.Positive,
            NonEmptyString.From(PlainString.From("Distinct projects first observed in 24 hours")))],
        [],
        [],
        new DataTable(
            [new TableColumn(NonEmptyString.From(PlainString.From("project")), NonEmptyString.From(PlainString.From("Project")))],
            [new TableRow(new Dictionary<NonEmptyString, PlainString?> { [NonEmptyString.From(PlainString.From("project"))] = PlainString.From("Fixture project") })],
            NonNegativeInt.From(PlainInt.From(1))),
        [NonEmptyString.From(PlainString.From("Parser fallback elevated on hire_rate"))]);

    private static DashboardPayload LifecyclePayload()
    {
        var payload = PopulatedPayload();
        return payload with
        {
            Series = []
        };
    }

    private static DataTable ScoringTable() => new(
        [
            new TableColumn(NonEmptyString.From(PlainString.From("title")), NonEmptyString.From(PlainString.From("Project"))),
            new TableColumn(NonEmptyString.From(PlainString.From("score")), NonEmptyString.From(PlainString.From("Score"))),
            new TableColumn(NonEmptyString.From(PlainString.From("seriousness")), NonEmptyString.From(PlainString.From("Client seriousness")))
        ],
        [new TableRow(new Dictionary<NonEmptyString, PlainString?>
        {
            [NonEmptyString.From(PlainString.From("title"))] = PlainString.From("Real opportunity title"),
            [NonEmptyString.From(PlainString.From("score"))] = PlainString.From("94"),
            [NonEmptyString.From(PlainString.From("seriousness"))] = PlainString.From("96"),
        })],
        NonNegativeInt.From(PlainInt.From(1)));

    private sealed class FakeDashboardService(Func<DashboardQuery, CancellationToken, Task<Result<QueryEnvelope<DashboardPayload>>>> handler) : IDashboardQueryService
    {
        public List<DashboardQuery> Queries { get; } = [];
        public Task<Result<QueryEnvelope<DashboardPayload>>> QueryAsync(DashboardQuery query, CancellationToken cancellationToken = default)
        {
            Queries.Add(query);
            return handler(query, cancellationToken);
        }
    }

    private sealed class FakeAdminInterop : IJSRuntime
    {
        public Exception? UrlFailure { get; set; }
        public AdminExportDownload? ExportResult { get; set; }
        // boundary: Blazor IJSRuntime interop identifiers are raw strings
        public List<string> Identifiers { get; } = [];

        // boundary: Blazor IJSRuntime interop signature
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            Invoke<TValue>(identifier);

        // boundary: Blazor IJSRuntime interop signature
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            Invoke<TValue>(identifier);

        private ValueTask<TValue> Invoke<TValue>(string identifier)
        {
            Identifiers.Add(identifier);
            if (string.Equals(identifier, "adminInterop.replaceUrl", StringComparison.Ordinal) && UrlFailure is not null)
            {
                return ValueTask.FromException<TValue>(UrlFailure);
            }

            if (string.Equals(identifier, "adminInterop.downloadExport", StringComparison.Ordinal))
            {
                return ValueTask.FromResult((TValue)(object?)ExportResult!);
            }

            if (typeof(TValue) == typeof(IJSObjectReference))
            {
                return ValueTask.FromResult((TValue)(object)new FakeModule());
            }

            return ValueTask.FromResult(default(TValue)!);
        }

        private sealed class FakeModule : IJSObjectReference
        {
            // boundary: Blazor IJSObjectReference interop signature
            public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
                ValueTask.FromResult(default(TValue)!);

            // boundary: Blazor IJSObjectReference interop signature
            public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
                ValueTask.FromResult(default(TValue)!);

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class FakeExportService : IExportService
    {
        public Task<Result<ExportFile>> ExportAsync(ExportRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<ExportFile>.Ok(new ExportFile(
                "test"u8.ToArray(),
                NonEmptyString.From(PlainString.From("fixture.csv")),
                NonEmptyString.From(PlainString.From("text/csv")))));
    }

    private sealed class FakePipelineCoordinator : IPipelineCoordinator
    {
        public Func<CancellationToken, Task<Result<PipelineStatus>>> StatusHandler { get; set; } = _ => Task.FromResult(Result<PipelineStatus>.Ok(
            new PipelineStatus(PlainBool.True, PositiveInt.From(PlainInt.From(2)), NonNegativeInt.Zero, NonNegativeInt.Zero, NonNegativeDouble.Zero, null, null, [])));
        public Func<SourceId?, CancellationToken, Task<Result<OperationReference>>> RunHandler { get; set; } = (source, _) => Task.FromResult(
            Result<OperationReference>.Ok(new OperationReference(OperationId.From(PlainString.From($"op-{source}")), JobRunStatus.Queued, UtcTimestamp.Now())));
        public List<PlainBool> SetRunningCalls { get; } = [];

        public Task<Result<PipelineStatus>> GetStatusAsync(CancellationToken cancellationToken = default) => StatusHandler(cancellationToken);
        public Task<Result<OperationReference>> RunNowAsync(SourceId? source, CancellationToken cancellationToken = default) => RunHandler(source, cancellationToken);
        public Task<Result<PlainBool>> SetRunningAsync(PlainBool isRunning, CancellationToken cancellationToken = default)
        {
            SetRunningCalls.Add(isRunning);
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }
        public Task<Result<PlainBool>> SetSourceEnabledAsync(SourceId source, PlainBool enabled, CancellationToken cancellationToken = default) => Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
    }

    private sealed class FakeAuditService : IAdminAuditService
    {
        // boundary: IAdminAuditService contract is raw-string (src-owned interface)
        public Task RecordAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        // boundary: IAdminAuditService contract is raw-string (src-owned interface)
        public Task RecordSystemAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        // boundary: test settings container keyed by raw storage strings holding arbitrary typed values
        public Dictionary<string, object> Global { get; } = new(StringComparer.Ordinal);
        public T Get<T>(SourceId source, SettingKey key, T fallback) => fallback;
        public void Set<T>(SourceId source, SettingKey key, T value) => throw new NotSupportedException();
        public PlainBool Contains(SourceId source, SettingKey key) => PlainBool.False;
        public T GetGlobal<T>(SettingKey key, T fallback) => Global.TryGetValue(key.ToString(), out var value) && value is T typed ? typed : fallback;
        public void SetGlobal<T>(SettingKey key, T value) => Global[key.ToString()] = value!;
        public PlainBool ContainsGlobal(SettingKey key) => PlainBool.From(Global.ContainsKey(key.ToString()));
    }
}
