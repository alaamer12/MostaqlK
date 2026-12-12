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
using MostaqlK.Types.Primitives;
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
        var tokens = Regex.Matches(css, @"(?<name>--[a-z-]+)\s*:\s*(?<value>#[0-9a-fA-F]{6}|rgba?\([^)]*\))\s*;", RegexOptions.None, TimeSpan.FromSeconds(1))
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
            [new TableColumn(
                NonEmptyString.From(PlainString.From("score")),
                NonEmptyString.From(PlainString.From("Score")),
                NonEmptyString.From(PlainString.From("numeric")))],
            [
                Row("100", "100"),
                Row("20", "20"),
                Row("—", null),
            ],
            TotalCount: NonNegativeInt.From(PlainInt.From(500)));
        var cut = context.Render<AdminDataTable>(parameters => parameters
            .Add(component => component.Table, table)
            .Add(component => component.Caption, "Scores"));

        cut.Find("button.table-sort").Click();
        Assert.Equal(["20", "100", "—"], cut.FindAll("tbody tr").Select(row => row.TextContent.Trim()), StringComparer.Ordinal);

        cut.Find("button.table-sort").Click();
        Assert.Equal(["100", "20", "—"], cut.FindAll("tbody tr").Select(row => row.TextContent.Trim()), StringComparer.Ordinal);
        Assert.Contains("Showing 3 of 500 matching rows (loaded cap)", cut.Markup);
    }

    [Theory]
    [InlineData("empty", "No results")]
    [InlineData("unavailable", "Unavailable")]
    public void EmptyAndUnavailableStatusesAreNotLabeledPartial(string status, string expectedLabel) // boundary: xUnit MemberData supplies raw literals
    {
        using var context = CreateComponentContext();
        Assert.True(EnvelopeStatusExtensions.TryParse(PlainString.From(status), out var parsedStatus));
        var envelope = StatusEnvelope(parsedStatus, [
            NonEmptyString.From(PlainString.From("Unavailable: required facts are absent.")),
            NonEmptyString.From(PlainString.From("Date filters use first observation."))
        ]);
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
        var metric = new MetricCard(
            NonEmptyString.From(PlainString.From("score")),
            NonEmptyString.From(PlainString.From("Evidence score")),
            NonEmptyString.From(PlainString.From("94")),
            Definition: NonEmptyString.From(PlainString.From("Deterministic completeness score; not predictive.")));
        var cut = context.Render<AdminMetricCard>(parameters => parameters.Add(component => component.Metric, metric));
        var button = cut.Find("button.definition-button");

        Assert.True(string.Equals(button.GetAttribute("aria-expanded"), "false", StringComparison.Ordinal), cut.Markup);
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
        var rows = Enumerable.Range(0, 100).Select(index => new AnalyticsRow(new Dictionary<NonEmptyString, object?>
        {
            [NonEmptyString.From(PlainString.From("project_key"))] = $"mostaql:{index}",
            [NonEmptyString.From(PlainString.From("source_id"))] = "mostaql",
            [NonEmptyString.From(PlainString.From("title"))] = $"Project {index}",
            [NonEmptyString.From(PlainString.From("discovered_at"))] = now.UtcDateTime,
            [NonEmptyString.From(PlainString.From("budget_mid"))] = 100m + index,
            [NonEmptyString.From(PlainString.From("proposal_count"))] = (long)index,
            [NonEmptyString.From(PlainString.From("score"))] = (decimal)(100 - index),
        })).ToArray();
        var projection = new ScoringProjection(rows);
        var reader = new DashboardPageReader(projection, null!);
        var nowUtc = UtcTimestamp.From(UtcInstant.From(now));
        var scope = new AnalyticsScope(AdminPageKey.Scoring, SourceId.Mostaql, UtcTimestamp.From(UtcInstant.From(now.AddDays(-1))), nowUtc, AnalyticsCohort.All, null,
            new Dictionary<FilterKey, NonEmptyString>(), nowUtc);

        var result = await reader.ReadAsync(scope, NonNegativeInt.From(PlainInt.From(500)), new ProjectionStatus(PlainBool.True, NonNegativeInt.From(PlainInt.From(1)), nowUtc, nowUtc, NonNegativeLong.From(PlainLong.From(500)), NonNegativeLong.Zero, NonNegativeInt.Zero, null),
            new SourceRegistry([MostaqlSource.Instance]), AnalyticsResourceSnapshot.Unknown(FilePathBrand.From(PlainString.From("."))), CancellationToken.None);

        Assert.False(result.IsError.Value);
        var table = result.Value.Payload.Table!;
        Assert.Equal(100, table.TotalCount.Value);
        Assert.Equal(100, table.Rows.Count);
        Assert.Equal("numeric", table.Columns.Single(column => column.Key == NonEmptyString.From(PlainString.From("evidence_score"))).Format?.Value);
        Assert.Equal("100", table.Rows[0].Values[NonEmptyString.From(PlainString.From("sort:evidence_score"))]?.Value);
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
            Assert.Contains("is-mobile-open", cut.Find(".admin-shell").ClassList, StringComparer.Ordinal);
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
            NonEmptyString.From(PlainString.From("all")), NonEmptyString.From(PlainString.From("SAR")), UtcTimestamp.From(clock.UtcNow), TimeSpan.FromSeconds(4), NonNegativeInt.From(PlainInt.From(120)), AnalyticsCohort.All, NonEmptyString.From(PlainString.From("Fixture freshness envelope")), [], EnvelopeStatus.Ok);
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
        public UtcInstant UtcNow { get; set; } = UtcInstant.From(utcNow);

        public void Advance(TimeSpan amount) => UtcNow = UtcInstant.From(UtcNow.Value.Add(amount));

        public override DateTimeOffset GetUtcNow() => UtcNow.Value; // boundary: TimeProvider.GetUtcNow BCL signature
    }

    private static BunitContext CreateComponentContext()
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddMudServices();
        context.Render<MudThemeProvider>();
        return context;
    }

    private static QueryEnvelope<DashboardPayload> StatusEnvelope(EnvelopeStatus status, IReadOnlyList<NonEmptyString> warnings) =>
        new(new DashboardPayload([], [], [], null, []), NonEmptyString.From(PlainString.From("all")), NonEmptyString.From(PlainString.From("mixed")), UtcTimestamp.Now(), TimeSpan.Zero,
            NonNegativeInt.Zero, AnalyticsCohort.All, NonEmptyString.From(PlainString.From("Fixture status")), warnings, status);

    private static TableRow Row(string display, string? sort) => new(new Dictionary<NonEmptyString, PlainString?>
    {
        [NonEmptyString.From(PlainString.From("score"))] = PlainString.From(display),
        [NonEmptyString.From(PlainString.From("sort:score"))] = sort is null ? null : PlainString.From(sort),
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

    private static Rgb ParseColor(string value)
    {
        if (value.StartsWith('#'))
        {
            return new Rgb(int.Parse(value[1..3], NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture), int.Parse(value[3..5], NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture), int.Parse(value[5..7], NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture));
        }

        var match = Regex.Match(value, @"rgba?\((?<r>\d+),\s*(?<g>\d+),\s*(?<b>\d+)(?:,\s*(?<a>[\d.]+))?\)", RegexOptions.None, TimeSpan.FromSeconds(1));
        return new Rgb(int.Parse(match.Groups["r"].Value, System.Globalization.CultureInfo.InvariantCulture), int.Parse(match.Groups["g"].Value, System.Globalization.CultureInfo.InvariantCulture), int.Parse(match.Groups["b"].Value, System.Globalization.CultureInfo.InvariantCulture),
            match.Groups["a"].Success ? double.Parse(match.Groups["a"].Value, CultureInfo.InvariantCulture) : 1);
    }

    private static Rgb Composite(string foreground, string background)
    {
        var top = ParseColor(foreground);
        var bottom = ParseColor(background);
        return new Rgb(
            top.R * top.A + bottom.R * (1 - top.A),
            top.G * top.A + bottom.G * (1 - top.A),
            top.B * top.A + bottom.B * (1 - top.A));
    }

    private static void AssertContrast(string foreground, Rgb background, double minimum)
    {
        var ratio = Contrast(ParseColor(foreground), background);
        Assert.True(ratio >= minimum, $"{foreground} on {background} has contrast {ratio:F2}:1; expected at least {minimum:F1}:1.");
    }

    private static void AssertContrast(string foreground, string background, double minimum) =>
        AssertContrast(foreground, ParseColor(background), minimum);

    private static double Contrast(Rgb first, Rgb second)
    {
        var lighter = MathMax(Luminance(first), Luminance(second));
        var darker = MathMin(Luminance(first), Luminance(second));
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double Luminance(Rgb color)
    {
        static double Linear(double channel)
        {
            var normalized = channel / 255.0;
            return normalized <= 0.04045 ? normalized / 12.92 : Math.Pow((normalized + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    private static double MathMax(double left, double right) => Math.Max(left, right);
    private static double MathMin(double left, double right) => Math.Min(left, right);

    private sealed record Rgb(double R, double G, double B, double A = 1);

    private sealed class ScoringProjection(IReadOnlyList<AnalyticsRow> scoringRows) : IAnalyticsProjection
    {
        public Task<Result<IReadOnlyList<AnalyticsRow>>> QueryRowsAsync(NonEmptyString sql, IReadOnlyList<AnalyticsParameter> parameters,
            PositiveInt maximumRows, CancellationToken cancellationToken = default, AnalyticsReadLease? readLease = null)
        {
            IReadOnlyList<AnalyticsRow> rows = sql.Value.Contains("MEDIAN(score)", StringComparison.Ordinal)
                ? [new AnalyticsRow(new Dictionary<NonEmptyString, object?>
                {
                    [NonEmptyString.From(PlainString.From("scored"))] = 500L,
                    [NonEmptyString.From(PlainString.From("median_score"))] = 50d,
                    [NonEmptyString.From(PlainString.From("high_evidence"))] = 100L,
                })]
                : scoringRows;
            return Task.FromResult(Result<IReadOnlyList<AnalyticsRow>>.Ok(rows));
        }

        public Task<Result<AnalyticsReadLease>> AcquireReadLeaseAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<ProjectionStatus>> EnsureFreshAsync(TimeSpan maximumAge, CancellationToken cancellationToken = default, AnalyticsReadLease? readLease = null) => throw new NotSupportedException();
        public Task<Result<ProjectionStatus>> RefreshAsync(CancellationToken cancellationToken = default, PlainBool rebuild = default) => throw new NotSupportedException();
        public Task<Result<ProjectionStatus>> GetStatusAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<NonNegativeLong>> StreamRowsAsync(NonEmptyString sql, IReadOnlyList<AnalyticsParameter> parameters, Func<DuckDBDataReader, CancellationToken, Task> consume, CancellationToken cancellationToken = default, AnalyticsReadLease? readLease = null) => throw new NotSupportedException();
        public Task<Result<PlainBool>> CopyParquetAsync(NonEmptyString selectSql, IReadOnlyList<AnalyticsParameter> parameters, FilePathBrand destinationPath, CancellationToken cancellationToken = default, AnalyticsReadLease? readLease = null) => throw new NotSupportedException();
        public Task<Result<PlainBool>> RebuildAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<PlainBool>> ArchiveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<PlainBool>> MaintainAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<PlainBool>> RefreshRollupsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<PlainBool>> CheckHealthAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class AllowAuthorizationService : IAuthorizationService
    {
        // boundary: ASP.NET Core IAuthorizationService signature
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource,
            IEnumerable<IAuthorizationRequirement> requirements) => Task.FromResult(AuthorizationResult.Success());

        // boundary: ASP.NET Core IAuthorizationService signature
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
            Task.FromResult(Result<PipelineStatus>.Ok(new PipelineStatus(PlainBool.True, PositiveInt.From(PlainInt.From(1)), NonNegativeInt.Zero, NonNegativeInt.Zero, NonNegativeDouble.Zero, null, null, [])));
        public Task<Result<OperationReference>> RunNowAsync(SourceId? source, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<PlainBool>> SetRunningAsync(PlainBool isRunning, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<PlainBool>> SetSourceEnabledAsync(SourceId source, PlainBool enabled, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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

    // boundary: ASP.NET Core Identity IUserStore overrides use raw-string signatures
    private sealed class NoopUserStore : IUserStore<IdentityUser>
    {
        public Task<string> GetUserIdAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public Task<string?> GetUserNameAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public Task<string?> GetNormalizedUserNameAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public Task SetUserNameAsync(IdentityUser user, string? userName, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public Task SetNormalizedUserNameAsync(IdentityUser user, string? normalizedName, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public Task<IdentityResult> CreateAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> UpdateAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> DeleteAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public Task<IdentityUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public void Dispose()
        {
        }
    }
}
