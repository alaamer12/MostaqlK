using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Bunit;
using DuckDB.NET.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Components;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace MostaqlK.Admin.Tests;

public sealed class UiDisplayTests
{
    [Fact]
    public void LightSurfaceTokensMeetContrastRequirements()
    {
        var css = File.ReadAllText(RepoFile("src", "MostaqlK.Admin", "wwwroot", "css", "app.css"));
        var tokens = Regex.Matches(css, @"(?<name>--[a-z-]+)\s*:\s*(?<value>#[0-9a-fA-F]{6}|rgba?\([^)]*\))\s*;")
            .ToDictionary(match => match.Groups["name"].Value, match => match.Groups["value"].Value, StringComparer.Ordinal);

        AssertContrast(tokens["--status-ok"], Composite(tokens["--status-ok-bg"], tokens["--zone-bg"]), 4.5);
        AssertContrast(tokens["--status-warn"], Composite(tokens["--status-warn-bg"], tokens["--zone-bg"]), 4.5);
        AssertContrast(tokens["--status-danger"], Composite(tokens["--status-danger-bg"], tokens["--zone-bg"]), 4.5);
        AssertContrast(tokens["--focus-ring"], tokens["--canvas-bg"], 3.0);
        AssertContrast(tokens["--focus-ring"], tokens["--surface-bg"], 3.0);
        AssertContrast(tokens["--rail-focus-ring"], tokens["--rail-bg"], 3.0);
    }

    [Fact]
    public void DrawerInteropTracksTheBreakpointAndKeepsTheClosedDrawerInert()
    {
        var script = File.ReadAllText(RepoFile("src", "MostaqlK.Admin", "wwwroot", "admin-interop.js"));

        Assert.Contains("window.matchMedia('(max-width: 959px)')", script);
        Assert.Contains("function setDrawerHidden(hidden)", script);
        Assert.Contains("drawerState.drawer.setAttribute('inert', '')", script);
        Assert.Contains("drawerState.drawer.setAttribute('aria-hidden', 'true')", script);
        Assert.Contains("if (!event.matches && drawerState.open)", script);
        Assert.Contains("closeDrawer(drawerState.drawer, drawerState.menuButton)", script);
        Assert.Contains("invokeMethodAsync('SetMobileLayout', event.matches)", script);
        Assert.Contains("document.body.style.overflow = drawerState.previousOverflow", script);
    }

    [Fact]
    public void ShortCollapsedRailsScrollAndAutoDirectionIsIsolated()
    {
        var css = File.ReadAllText(RepoFile("src", "MostaqlK.Admin", "wwwroot", "css", "app.css"));

        Assert.Contains("@media (min-width: 960px) and (max-height: 800px)", css);
        Assert.Contains(".is-collapsed .rail-nav { overflow-y: auto; }", css);
        Assert.Contains("[dir=\"rtl\"], [dir=\"auto\"], .arabic-content { unicode-bidi: isolate; }", css);
        Assert.Contains("visibility: hidden;", css);
    }

    [Fact]
    public void NumericTableSortUsesRawValuesAndKeepsMissingValuesLast()
    {
        using var context = CreateComponentContext();
        var table = new DataTable(
            [new TableColumn("score", "Score", "numeric")],
            [
                Row("100", "100"),
                Row("20", "20"),
                Row("—", null),
            ],
            TotalCount: 500);
        var cut = context.Render<AdminDataTable>(parameters => parameters
            .Add(component => component.Table, table)
            .Add(component => component.Caption, "Scores"));

        cut.Find("button.table-sort").Click();
        Assert.Equal(["20", "100", "—"], cut.FindAll("tbody tr").Select(row => row.TextContent.Trim()));

        cut.Find("button.table-sort").Click();
        Assert.Equal(["100", "20", "—"], cut.FindAll("tbody tr").Select(row => row.TextContent.Trim()));
        Assert.Contains("Showing 3 of 500 matching rows (loaded cap)", cut.Markup);
    }

    [Theory]
    [InlineData("empty", "No results")]
    [InlineData("unavailable", "Unavailable")]
    public void EmptyAndUnavailableStatusesAreNotLabeledPartial(string status, string expectedLabel)
    {
        using var context = CreateComponentContext();
        var envelope = StatusEnvelope(status, ["Unavailable: required facts are absent.", "Date filters use first observation."]);
        var cut = context.Render<AdminQueryStatus>(parameters => parameters.Add(component => component.Envelope, envelope));

        Assert.Contains(expectedLabel, cut.Markup);
        Assert.DoesNotContain("Partial result", cut.Markup);
        Assert.Contains("Analytics limitations (2)", cut.Markup);
        Assert.NotNull(cut.Find("details.analytics-limitations"));
        Assert.Contains("dir=\"auto\"", cut.Markup);
    }

    [Fact]
    public void MetricDefinitionTogglesForTouchAndKeyboardAndTheValueIsIsolated()
    {
        using var context = CreateComponentContext();
        var metric = new MetricCard("score", "Evidence score", "94", Definition: "Deterministic completeness score; not predictive.");
        var cut = context.Render<AdminMetricCard>(parameters => parameters.Add(component => component.Metric, metric));
        var button = cut.Find("button.definition-button");

        Assert.True(button.GetAttribute("aria-expanded") == "false", cut.Markup);
        Assert.False(cut.Find("[role='tooltip']").ClassList.Contains("open"));

        button.Click();
        Assert.Equal("true", cut.Find("button.definition-button").GetAttribute("aria-expanded"));
        Assert.True(cut.Find("[role='tooltip']").ClassList.Contains("open"));
        Assert.Equal("auto", cut.Find(".metric-value").GetAttribute("dir"));
    }

    [Fact]
    public async Task ScoringReaderReportsTheLoadedCapInsteadOfTheFullSampleCount()
    {
        var now = DateTimeOffset.UtcNow;
        var rows = Enumerable.Range(0, 100).Select(index => new AnalyticsRow(new Dictionary<string, object?>
        {
            ["project_key"] = $"mostaql:{index}",
            ["source_id"] = "mostaql",
            ["title"] = $"Project {index}",
            ["discovered_at"] = now.UtcDateTime,
            ["budget_mid"] = 100m + index,
            ["proposal_count"] = (long)index,
            ["score"] = (decimal)(100 - index),
        })).ToArray();
        var projection = new ScoringProjection(rows);
        var reader = new DashboardPageReader(projection, null!);
        var scope = new AnalyticsScope("scoring", SourceId.Mostaql, now.AddDays(-1), now, "all", null,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), now);

        var result = await reader.ReadAsync(scope, 500, new ProjectionStatus(true, 1, now, now, 500, 0, 0, null),
            new SourceRegistry([MostaqlSource.Instance]), AnalyticsResourceSnapshot.Unknown("."), CancellationToken.None);

        Assert.False(result.IsError);
        var table = result.Value.Payload.Table!;
        Assert.Equal(100, table.TotalCount);
        Assert.Equal(100, table.Rows.Count);
        Assert.Equal("numeric", table.Columns.Single(column => column.Key == "evidence_score").Format);
        Assert.Equal("100", table.Rows[0].Values["sort:evidence_score"]);
    }

    [Fact]
    public async Task ShellClosedMobileDrawerIsInertAndDesktopBreakpointClearsOpenState()
    {
        await using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddAuthorization(options => options.AddPolicy("Administrator", policy => policy.RequireRole("Administrator")));
        context.Services.AddAuthorizationCore();
        context.Services.AddSingleton<IAuthorizationService>(new AllowAuthorizationService());
        context.Services.AddSingleton<AuthenticationStateProvider>(new AdministratorAuthenticationStateProvider());
        context.Services.AddSingleton<SignInManager<IdentityUser>>(new TestSignInManager());
        context.Services.AddSingleton<IPipelineCoordinator>(new ShellPipelineCoordinator());
        context.Services.AddSingleton(TimeProvider.System);
        context.Services.AddSingleton(new SourceRegistry([MostaqlSource.Instance]));
        context.Services.AddMudServices();
        context.Render<MudThemeProvider>();

        RenderFragment content = builder =>
        {
            builder.OpenComponent<CascadingAuthenticationState>(0);
            builder.AddAttribute(1, "ChildContent", (RenderFragment)(child =>
            {
                child.OpenComponent<AdminShell>(0);
                child.AddAttribute(1, "PageContent", (RenderFragment)(page => page.AddMarkupContent(0, "<h1>Dashboard</h1>")));
                child.CloseComponent();
            }));
            builder.CloseComponent();
        };
        var cut = context.Render(content);
        var shell = cut.FindComponent<AdminShell>();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#sidebar-rail")));
        var drawer = cut.Find("#sidebar-rail");
        // While the viewport is still unknown - the prerendered pass, or a client whose interop never
        // reports - the rail is on screen, so its links and buttons must stay reachable.
        Assert.False(drawer.HasAttribute("inert"));
        Assert.Null(drawer.GetAttribute("aria-hidden"));

        await shell.InvokeAsync(() => shell.Instance.SetMobileLayout(true));
        cut.WaitForAssertion(() => Assert.True(cut.Find("#sidebar-rail").HasAttribute("inert")));

        cut.Find("button.mobile-menu-button").Click();
        cut.WaitForAssertion(() =>
        {
            Assert.False(cut.Find("#sidebar-rail").HasAttribute("inert"));
            Assert.Null(cut.Find("#sidebar-rail").GetAttribute("aria-hidden"));
            Assert.Contains("is-mobile-open", cut.Find(".admin-shell").ClassList);
        });

        await shell.InvokeAsync(() => shell.Instance.SetMobileLayout(false));
        cut.WaitForAssertion(() =>
        {
            Assert.False(cut.Find("#sidebar-rail").HasAttribute("inert"));
            Assert.False(cut.Find(".admin-shell").ClassList.Contains("is-mobile-open"));
        });
    }

    [Fact]
    public async Task ShellStatusTickReAgesTheEnvelopeAndSurfacesStaleness()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero));
        await using var context = CreateShellContext(clock);
        var envelope = new QueryEnvelope<DashboardPayload>(new DashboardPayload([], [], [], null, []),
            "all", "SAR", clock.UtcNow, TimeSpan.FromSeconds(4), 120, "all", "Fixture freshness envelope", [], "ok");
        RenderFragment page = builder =>
        {
            builder.OpenComponent<AdminQueryStatus>(0);
            builder.AddAttribute(1, "Envelope", envelope);
            builder.CloseComponent();
        };
        var cut = RenderShell(context, page);

        cut.WaitForAssertion(() => Assert.DoesNotContain("Stale projection", cut.Markup, StringComparison.Ordinal));

        clock.Advance(TimeSpan.FromMinutes(AnalyticsLimits.StaleProjectionMinutes + 1));
        cut.Find("button.sync-refresh").Click();

        cut.WaitForAssertion(() => Assert.Contains("Stale projection", cut.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task CircuitLossAnnouncesTheStaleDataBannerWithAReloadAction()
    {
        await using var context = CreateShellContext(TimeProvider.System);
        RenderFragment page = builder => builder.AddMarkupContent(0, "<h1>Dashboard</h1>");
        var cut = RenderShell(context, page);
        var shell = cut.FindComponent<AdminShell>();
        cut.WaitForAssertion(() => Assert.True(cut.Find("#connection-banner").HasAttribute("hidden")));

        await shell.InvokeAsync(() => shell.Instance.ReportConnectionState("reconnecting"));

        cut.WaitForAssertion(() =>
        {
            var banner = cut.Find("#connection-banner");
            Assert.False(banner.HasAttribute("hidden"));
            Assert.Equal("status", banner.GetAttribute("role"));
            Assert.Contains("last successful read", banner.TextContent, StringComparison.Ordinal);
            Assert.NotNull(banner.QuerySelector("button[data-connection-reload]"));
            Assert.Contains("last successful read", cut.Find("#sr-announcer").TextContent, StringComparison.Ordinal);
        });

        await shell.InvokeAsync(() => shell.Instance.ReportConnectionState("connected"));
        cut.WaitForAssertion(() => Assert.True(cut.Find("#connection-banner").HasAttribute("hidden")));
    }

    [Fact]
    public void ConnectionInteropTracksTheBlazorCircuitAndReleasesItsListeners()
    {
        var script = File.ReadAllText(RepoFile("src", "MostaqlK.Admin", "wwwroot", "admin-interop.js"));

        Assert.Contains("document.getElementById('components-reconnect-modal')", script);
        Assert.Contains("addEventListener('components-reconnect-state-changed'", script);
        Assert.Contains("removeEventListener('components-reconnect-state-changed'", script);
        Assert.Contains("invokeMethodAsync('ReportConnectionState'", script);
        Assert.Contains("window.removeEventListener('offline'", script);
        Assert.Contains("disposeConnectionStatus", script);
    }

    [Fact]
    public void ExportInteropReadsTheResponseBeforeClaimingASuccessfulDownload()
    {
        var script = File.ReadAllText(RepoFile("src", "MostaqlK.Admin", "wwwroot", "admin-interop.js"));

        Assert.Contains("fetch(url, { credentials: 'same-origin' })", script);
        Assert.Contains("if (!response.ok)", script);
        Assert.Contains("problem.title", script);
        Assert.Contains("URL.createObjectURL(blob)", script);
    }

    private static BunitContext CreateShellContext(TimeProvider clock)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddAuthorization(options => options.AddPolicy("Administrator", policy => policy.RequireRole("Administrator")));
        context.Services.AddAuthorizationCore();
        context.Services.AddSingleton<IAuthorizationService>(new AllowAuthorizationService());
        context.Services.AddSingleton<AuthenticationStateProvider>(new AdministratorAuthenticationStateProvider());
        context.Services.AddSingleton<SignInManager<IdentityUser>>(new TestSignInManager());
        context.Services.AddSingleton<IPipelineCoordinator>(new ShellPipelineCoordinator());
        context.Services.AddSingleton(clock);
        context.Services.AddSingleton(new SourceRegistry([MostaqlSource.Instance]));
        context.Services.AddMudServices();
        context.Render<MudThemeProvider>();
        return context;
    }

    private static IRenderedComponent<IComponent> RenderShell(BunitContext context, RenderFragment pageContent)
    {
        RenderFragment content = builder =>
        {
            builder.OpenComponent<CascadingAuthenticationState>(0);
            builder.AddAttribute(1, "ChildContent", (RenderFragment)(child =>
            {
                child.OpenComponent<AdminShell>(0);
                child.AddAttribute(1, "PageContent", pageContent);
                child.CloseComponent();
            }));
            builder.CloseComponent();
        };
        return context.Render(content);
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;

        public void Advance(TimeSpan amount) => UtcNow += amount;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private static BunitContext CreateComponentContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Render<MudThemeProvider>();
        return context;
    }

    private static QueryEnvelope<DashboardPayload> StatusEnvelope(string status, IReadOnlyList<string> warnings) =>
        new(new DashboardPayload([], [], [], null, []), "all", "mixed", DateTimeOffset.UtcNow, TimeSpan.Zero,
            0, "all", "Fixture status", warnings, status);

    private static TableRow Row(string display, string? sort) => new(new Dictionary<string, string?>
    {
        ["score"] = display,
        ["sort:score"] = sort,
    });

    private static string RepoFile(params string[] segments)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine([directory.FullName, .. segments]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not locate {Path.Combine(segments)} from {AppContext.BaseDirectory}.");
    }

    private static RGB ParseColor(string value)
    {
        if (value.StartsWith('#'))
        {
            return new RGB(int.Parse(value[1..3], NumberStyles.HexNumber), int.Parse(value[3..5], NumberStyles.HexNumber), int.Parse(value[5..7], NumberStyles.HexNumber));
        }

        var match = Regex.Match(value, @"rgba?\((?<r>\d+),\s*(?<g>\d+),\s*(?<b>\d+)(?:,\s*(?<a>[\d.]+))?\)");
        return new RGB(int.Parse(match.Groups["r"].Value), int.Parse(match.Groups["g"].Value), int.Parse(match.Groups["b"].Value),
            match.Groups["a"].Success ? double.Parse(match.Groups["a"].Value, CultureInfo.InvariantCulture) : 1);
    }

    private static RGB Composite(string foreground, string background)
    {
        var top = ParseColor(foreground);
        var bottom = ParseColor(background);
        return new RGB(
            top.R * top.A + bottom.R * (1 - top.A),
            top.G * top.A + bottom.G * (1 - top.A),
            top.B * top.A + bottom.B * (1 - top.A));
    }

    private static void AssertContrast(string foreground, RGB background, double minimum)
    {
        var ratio = Contrast(ParseColor(foreground), background);
        Assert.True(ratio >= minimum, $"{foreground} on {background} has contrast {ratio:F2}:1; expected at least {minimum:F1}:1.");
    }

    private static void AssertContrast(string foreground, string background, double minimum) =>
        AssertContrast(foreground, ParseColor(background), minimum);

    private static double Contrast(RGB first, RGB second)
    {
        var lighter = MathMax(Luminance(first), Luminance(second));
        var darker = MathMin(Luminance(first), Luminance(second));
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double Luminance(RGB color)
    {
        double Linear(double channel)
        {
            var normalized = channel / 255.0;
            return normalized <= 0.04045 ? normalized / 12.92 : Math.Pow((normalized + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    private static double MathMax(double left, double right) => Math.Max(left, right);
    private static double MathMin(double left, double right) => Math.Min(left, right);

    private sealed record RGB(double R, double G, double B, double A = 1);

    private sealed class ScoringProjection(IReadOnlyList<AnalyticsRow> scoringRows) : IAnalyticsProjection
    {
        public Task<Result<IReadOnlyList<AnalyticsRow>>> QueryRowsAsync(string sql, IReadOnlyList<AnalyticsParameter> parameters,
            int maximumRows, CancellationToken cancellationToken = default, AnalyticsReadLease? readLease = null)
        {
            IReadOnlyList<AnalyticsRow> rows = sql.Contains("MEDIAN(score)", StringComparison.Ordinal)
                ? [new AnalyticsRow(new Dictionary<string, object?>
                {
                    ["scored"] = 500L,
                    ["median_score"] = 50d,
                    ["high_evidence"] = 100L,
                })]
                : scoringRows;
            return Task.FromResult(Result<IReadOnlyList<AnalyticsRow>>.Ok(rows));
        }

        public Task<Result<AnalyticsReadLease>> AcquireReadLeaseAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<ProjectionStatus>> EnsureFreshAsync(TimeSpan maximumAge, CancellationToken cancellationToken = default, AnalyticsReadLease? readLease = null) => throw new NotSupportedException();
        public Task<Result<ProjectionStatus>> RefreshAsync(CancellationToken cancellationToken = default, bool rebuild = false) => throw new NotSupportedException();
        public Task<Result<ProjectionStatus>> GetStatusAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<long>> StreamRowsAsync(string sql, IReadOnlyList<AnalyticsParameter> parameters, Func<DuckDBDataReader, CancellationToken, Task> consume, CancellationToken cancellationToken = default, AnalyticsReadLease? readLease = null) => throw new NotSupportedException();
        public Task<Result<bool>> CopyParquetAsync(string selectSql, IReadOnlyList<AnalyticsParameter> parameters, string destinationPath, CancellationToken cancellationToken = default, AnalyticsReadLease? readLease = null) => throw new NotSupportedException();
        public Task<Result<bool>> RebuildAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<bool>> ArchiveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<bool>> MaintainAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<bool>> RefreshRollupsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<bool>> CheckHealthAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class AllowAuthorizationService : IAuthorizationService
    {
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource,
            IEnumerable<IAuthorizationRequirement> requirements) => Task.FromResult(AuthorizationResult.Success());

        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName) =>
            Task.FromResult(AuthorizationResult.Success());
    }

    private sealed class AdministratorAuthenticationStateProvider : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(
            new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.Role, "Administrator")], "test"))));
    }

    private sealed class ShellPipelineCoordinator : IPipelineCoordinator
    {
        public Task<Result<PipelineStatus>> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<PipelineStatus>.Ok(new PipelineStatus(true, 0, 0, 0, 0, null, null, [])));
        public Task<Result<OperationReference>> RunNowAsync(string source, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<bool>> SetRunningAsync(bool isRunning, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<bool>> SetSourceEnabledAsync(string source, bool enabled, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class TestSignInManager : SignInManager<IdentityUser>
    {
        public TestSignInManager() : base(
            new UserManager<IdentityUser>(new NoopUserStore(), Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                new PasswordHasher<IdentityUser>(), Array.Empty<IUserValidator<IdentityUser>>(),
                Array.Empty<IPasswordValidator<IdentityUser>>(), new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(), services: null!, NullLogger<UserManager<IdentityUser>>.Instance),
            new HttpContextAccessor(), new NoopClaimsFactory(), Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<IdentityUser>>.Instance, schemes: null!, confirmation: null!)
        {
        }
    }

    private sealed class NoopClaimsFactory : IUserClaimsPrincipalFactory<IdentityUser>
    {
        public Task<ClaimsPrincipal> CreateAsync(IdentityUser user) => Task.FromResult(new ClaimsPrincipal());
    }

    private sealed class NoopUserStore : IUserStore<IdentityUser>
    {
        public Task<string> GetUserIdAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetUserNameAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetNormalizedUserNameAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetUserNameAsync(IdentityUser user, string? userName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetNormalizedUserNameAsync(IdentityUser user, string? normalizedUserName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> CreateAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> UpdateAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> DeleteAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public void Dispose()
        {
        }
    }
}
