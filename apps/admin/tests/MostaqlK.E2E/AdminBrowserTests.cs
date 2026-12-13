using System.Globalization;
using System.Text;
using Microsoft.Playwright;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

[assembly: Parallelization(Mode = ParallelMode.None)]

namespace MostaqlK.E2E;

public sealed class AdminBrowserTests
{
    private static readonly (string Key, string Title)[] Pages =
    [
        ("overview", "Overview"),
        ("lifecycle", "Lifecycle & Velocity"),
        ("economics", "Economics & Pricing"),
        ("skills", "Skills & Niches"),
        ("clients", "Clients & Owners"),
        ("freelancers", "Freelancers & Bidders"),
        ("timing", "Timing & Heatmaps"),
        ("content", "Content & Briefs"),
        ("scoring", "Sniper & Scoring"),
        ("telemetry", "Scraper & Telemetry"),
        ("settings", "Settings & Storage"),
    ];

    [Fact]
    public async Task Administrator_can_sign_in_and_open_dashboard_and_hangfire()
    {
        var (baseUrl, email, password, evidenceDirectory) = Configuration();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            Channel = "chrome",
        });
        var page = await browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 1440, Height = 1000 },
        });
        var consoleErrors = new List<string>();
        page.Console += (_, message) =>
        {
            if (string.Equals(message.Type, "error", StringComparison.Ordinal))
            {
                consoleErrors.Add(message.Text);
            }
        };

        await SignInAsync(page, baseUrl, email, password);
        await PopulatedAdminFixture.EnsureProjectionPopulatedAsync(page, baseUrl, page.Context.APIRequest);
        await PopulatedAdminFixture.AssertPopulatedRouteAsync(page, "overview");
        Assert.True(await page.Locator("a[href^='/admin/']").CountAsync() >= 11);
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(evidenceDirectory, "admin-overview.png"),
            FullPage = true,
        });

        await page.GotoAsync(baseUrl + "/admin/hangfire");
        await page.WaitForURLAsync(baseUrl + "/admin/hangfire");
        Assert.Contains("Hangfire", await page.TitleAsync());
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(evidenceDirectory, "admin-hangfire.png"),
            FullPage = true,
        });
        Assert.Empty(consoleErrors);
    }

    [Fact]
    public async Task Every_admin_route_renders_at_desktop_and_mobile_sizes()
    {
        var (baseUrl, email, password, evidenceDirectory) = Configuration();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            Channel = "chrome",
        });
        var page = await browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 1440, Height = 1000 },
        });
        await page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce });
        var consoleErrors = new List<string>();
        var pageErrors = new List<string>();
        page.Console += (_, message) =>
        {
            if (string.Equals(message.Type, "error", StringComparison.Ordinal))
            {
                consoleErrors.Add(message.Text);
            }
        };
        page.PageError += (_, error) => pageErrors.Add(error);

        await SignInAsync(page, baseUrl, email, password);
        await PopulatedAdminFixture.EnsureProjectionPopulatedAsync(page, baseUrl, page.Context.APIRequest);

        foreach (var (key, title) in Pages)
        {
            await page.GotoAsync(baseUrl + "/admin/" + key);
            try
            {
                await PopulatedAdminFixture.AssertPopulatedRouteAsync(page, key);
                Assert.Equal(title, await page.GetByRole(AriaRole.Heading, new() { Name = title, Exact = true }).InnerTextAsync());
            }
            catch (Exception exception)
            {
                await page.ScreenshotAsync(new PageScreenshotOptions
                {
                    Path = Path.Combine(evidenceDirectory, $"route-timeout-{key}.png"),
                    FullPage = true,
                });
                Assert.Fail($"{key} did not reach its populated terminal state. URL: {page.Url}\n{exception}\n{await page.Locator("body").InnerTextAsync()}\nPage errors: {string.Join(" | ", pageErrors)}\nConsole errors: {string.Join(" | ", consoleErrors)}");
            }
            await page.Locator($"a.nav-link[href='/admin/{key}'][aria-current='page']").WaitForAsync();
            Assert.True(await page.Locator("#blazor-error-ui").IsHiddenAsync());
            Assert.True(await page.Locator("main#main-content").IsVisibleAsync());
            await page.ScreenshotAsync(new PageScreenshotOptions
            {
                Path = Path.Combine(evidenceDirectory, $"admin-{key}-desktop.png"),
                FullPage = true,
            });
        }

        await page.SetViewportSizeAsync(390, 844);
        foreach (var (key, title) in Pages)
        {
            await page.GotoAsync(baseUrl + "/admin/" + key);
            try
            {
                await PopulatedAdminFixture.AssertPopulatedRouteAsync(page, key);
                Assert.Equal(title, await page.GetByRole(AriaRole.Heading, new() { Name = title, Exact = true }).InnerTextAsync());
            }
            catch (Exception exception)
            {
                await page.ScreenshotAsync(new PageScreenshotOptions
                {
                    Path = Path.Combine(evidenceDirectory, $"route-timeout-{key}-mobile.png"),
                    FullPage = true,
                });
                Assert.Fail($"{key} did not reach its populated mobile terminal state. URL: {page.Url}\n{exception}\n{await page.Locator("body").InnerTextAsync()}\nPage errors: {string.Join(" | ", pageErrors)}\nConsole errors: {string.Join(" | ", consoleErrors)}");
            }
            var overflow = await page.EvaluateAsync<string[]>(
                """
                () => {
                    if (document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1) return [];
                    return Array.from(document.querySelectorAll('*'))
                        .filter(element => element.getBoundingClientRect().right > window.innerWidth + 1)
                        .filter(element => {
                            let parent = element.parentElement;
                            while (parent) {
                                if (/(auto|scroll)/.test(getComputedStyle(parent).overflowX)) return false;
                                parent = parent.parentElement;
                            }
                            return true;
                        })
                        .slice(0, 12)
                        .map(element => `${element.tagName}.${element.className}`);
                }
                """);
            Assert.True(overflow.Length == 0, $"{key} overflows the mobile viewport: {string.Join(", ", overflow)}");
            await page.ScreenshotAsync(new PageScreenshotOptions
            {
                Path = Path.Combine(evidenceDirectory, $"admin-{key}-mobile.png"),
                FullPage = true,
            });
        }

        Assert.Empty(pageErrors);
        Assert.Empty(consoleErrors);
    }

    [Fact]
    public async Task Every_chart_position_renders_populated_fixture_series_and_terminal_status()
    {
        var (baseUrl, email, password, evidenceDirectory) = Configuration();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            Channel = "chrome",
        });
        var page = await browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 1440, Height = 1000 },
        });
        await page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce });
        var consoleErrors = new List<string>();
        var pageErrors = new List<string>();
        page.Console += (_, message) =>
        {
            if (string.Equals(message.Type, "error", StringComparison.Ordinal)) consoleErrors.Add(message.Text);
        };
        page.PageError += (_, error) => pageErrors.Add(error);
        await PopulatedAdminFixture.InterceptDashboardAsync(page);
        await SignInAsync(page, baseUrl, email, password);

        foreach (var (key, _) in Pages)
        {
            await page.GotoAsync(baseUrl + "/admin/" + key);
            try
            {
                await PopulatedAdminFixture.AssertEveryChartPositionAsync(page, key);
            }
            catch (Exception exception)
            {
                await page.ScreenshotAsync(new PageScreenshotOptions
                {
                    Path = Path.Combine(evidenceDirectory, $"chart-fixture-timeout-{key}.png"),
                    FullPage = true,
                });
                Assert.Fail($"{key} chart fixture failed. URL: {page.Url}\n{exception}\nPage errors: {string.Join(" | ", pageErrors)}\nConsole errors: {string.Join(" | ", consoleErrors)}");
            }
        }

        Assert.Empty(pageErrors);
        Assert.Empty(consoleErrors);
    }

    [Fact]
    public async Task Mobile_drawer_opens_closes_and_restores_focus()
    {
        var (baseUrl, email, password, evidenceDirectory) = Configuration();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            Channel = "chrome",
        });
        var page = await browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 390, Height = 844 },
        });
        var pageErrors = new List<string>();
        var consoleErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        page.Console += (_, message) =>
        {
            if (string.Equals(message.Type, "error", StringComparison.Ordinal)) consoleErrors.Add(message.Text);
        };
        await SignInAsync(page, baseUrl, email, password);
        await page.WaitForFunctionAsync(
            "() => document.documentElement.dataset.adminShellReady === 'true'",
            null,
            new PageWaitForFunctionOptions { Timeout = 60_000 });
        var menu = page.GetByRole(AriaRole.Button, new() { Name = "Open navigation menu" });
        await menu.EvaluateAsync("element => element.click()");
        try
        {
            await page.Locator(".admin-shell.is-mobile-open").WaitForAsync();
        }
        catch (TimeoutException)
        {
            var shellDiagnostics = await page.EvaluateAsync<string>(
                """
                () => JSON.stringify({
                    shell: document.querySelector('.admin-shell')?.className,
                    body: document.body.className,
                    button: document.querySelector('.mobile-menu-button')?.outerHTML,
                    banner: document.getElementById('connection-banner')?.hidden
                })
                """);
            await page.ScreenshotAsync(new PageScreenshotOptions
            {
                Path = Path.Combine(evidenceDirectory, "mobile-drawer-timeout.png"),
                FullPage = true,
            });
            Assert.Fail($"{shellDiagnostics}\nPage errors: {string.Join(" | ", pageErrors)}\nConsole errors: {string.Join(" | ", consoleErrors)}");
        }
        await page.Keyboard.PressAsync("Escape");
        await page.Locator(".admin-shell:not(.is-mobile-open)").WaitForAsync();
        Assert.True(await menu.EvaluateAsync<bool>("element => element === document.activeElement"));
        Assert.Empty(pageErrors);
        Assert.Empty(consoleErrors);
    }

    [Fact]
    public async Task Administrator_api_and_bounded_exports_return_real_files()
    {
        var (baseUrl, email, password, evidenceDirectory) = Configuration();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            Channel = "chrome",
        });
        await using var anonymousContext = await browser.NewContextAsync();
        var anonymousDashboard = await anonymousContext.APIRequest.GetAsync(baseUrl + "/api/v1/dashboard/overview");
        Assert.Equal(401, anonymousDashboard.Status);
        var anonymousExport = await anonymousContext.APIRequest.GetAsync(baseUrl + "/api/v1/exports/overview?format=csv");
        Assert.Equal(401, anonymousExport.Status);

        var context = await browser.NewContextAsync();

        var page = await context.NewPageAsync();
        await SignInAsync(page, baseUrl, email, password);
        await PopulatedAdminFixture.EnsureProjectionPopulatedAsync(page, baseUrl, context.APIRequest);

        var dashboard = await context.APIRequest.GetAsync(baseUrl + "/api/v1/dashboard/overview");
        Assert.Equal(200, dashboard.Status);
        using (var dashboardJson = System.Text.Json.JsonDocument.Parse(await dashboard.TextAsync()))
        {
            Assert.True(dashboardJson.RootElement.GetProperty("sampleCount").GetInt32() >= 20);
            Assert.Equal("partial", dashboardJson.RootElement.GetProperty("status").GetString());
        }

        // The overview export aggregates per source, so its honest proof is the projects count it
        // reports, not a row count. The per-project exports carry the individual rows.
        var csv = await GetExportAsync(context.APIRequest, baseUrl + "/api/v1/exports/overview?format=csv");
        Assert.Equal(200, csv.Status);
        var contentType = csv.Headers.FirstOrDefault(header => header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).Value;
        Assert.Contains("text/csv", contentType ?? string.Empty, StringComparison.Ordinal);
        var csvText = await csv.TextAsync();
        var csvRows = ReadCsvRows(csvText);
        Assert.Contains("source_id", csvRows[0], StringComparer.Ordinal);
        Assert.Contains("projects", csvRows[0], StringComparer.Ordinal);
        var mostaqlRow = csvRows.Skip(1).First(row => row.Any(value => value.Contains("mostaql", StringComparison.Ordinal)));
        Assert.True(int.Parse(mostaqlRow[csvRows[0].IndexOf("projects")], CultureInfo.InvariantCulture) >= 20,
            $"The overview aggregate reported {mostaqlRow[csvRows[0].IndexOf("projects")]} projects; the seeded rows did not reach the projection.");
        await File.WriteAllTextAsync(Path.Combine(evidenceDirectory, "admin-overview-export.csv"), csvText);

        var economicsCsv = await GetExportAsync(context.APIRequest, baseUrl + "/api/v1/exports/economics?format=csv");
        // The body carries the analytics error code, and a bare 503 assertion cannot be diagnosed
        // from the test log alone: four different refusals share that status.
        var economicsText = await economicsCsv.TextAsync();
        Assert.True(economicsCsv.Status == 200,
            $"Economics CSV returned {economicsCsv.Status}: " +
            (economicsText.Length > 400 ? economicsText[..400] : economicsText));
        var economicsRows = ReadCsvRows(economicsText);
        Assert.True(economicsRows.Count >= 21,
            $"Expected a header and at least 20 per-project CSV rows, got {economicsRows.Count}.");
        Assert.Contains("project_key", economicsRows[0], StringComparer.Ordinal);
        Assert.True(economicsRows.Skip(1).Any(row => row.Any(value => value.Contains("mostaql:900001", StringComparison.Ordinal))),
            "No seeded project key appeared in the per-project export.");
        await File.WriteAllTextAsync(Path.Combine(evidenceDirectory, "admin-economics-export.csv"), economicsText);

        var parquet = await GetExportAsync(context.APIRequest, baseUrl + "/api/v1/exports/overview?format=parquet");
        Assert.Equal(200, parquet.Status);
        var parquetBytes = await parquet.BodyAsync();
        Assert.True(parquetBytes.Length >= 8);
        Assert.Equal("PAR1", Encoding.ASCII.GetString(parquetBytes, 0, 4));
        Assert.Equal("PAR1", Encoding.ASCII.GetString(parquetBytes, parquetBytes.Length - 4, 4));
        var parquetPath = Path.Combine(evidenceDirectory, "admin-overview-export.parquet");
        await File.WriteAllBytesAsync(parquetPath, parquetBytes);

        var economicsParquet = await GetExportAsync(context.APIRequest, baseUrl + "/api/v1/exports/economics?format=parquet");
        Assert.Equal(200, economicsParquet.Status);
        var economicsParquetBytes = await economicsParquet.BodyAsync();
        var economicsParquetPath = Path.Combine(evidenceDirectory, "admin-economics-export.parquet");
        await File.WriteAllBytesAsync(economicsParquetPath, economicsParquetBytes);
        Assert.True(DuckDbParquetReader.CountRows(economicsParquetPath) >= 20,
            "The per-project Parquet carried the PAR1 signature but DuckDB readback did not contain the populated rows.");
    }

    [Fact]
    public async Task Scoping_and_resetting_the_dashboard_filters_round_trips_through_the_circuit()
    {
        var (baseUrl, email, password, evidenceDirectory) = Configuration();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            Channel = "chrome",
        });
        var page = await browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 1440, Height = 1000 },
        });
        var pageErrors = new List<string>();
        var consoleErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        page.Console += (_, message) =>
        {
            if (string.Equals(message.Type, "error", StringComparison.Ordinal)) consoleErrors.Add(message.Text);
        };

        await SignInAsync(page, baseUrl, email, password);
        await PopulatedAdminFixture.EnsureProjectionPopulatedAsync(page, baseUrl, page.Context.APIRequest);
        await page.GotoAsync(baseUrl + "/admin/economics");
        await PopulatedAdminFixture.AssertPopulatedRouteAsync(page, "economics");

        var firstMetric = page.Locator(".metric-grid .metric-value").First;
        await firstMetric.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached });
        var before = (await firstMetric.InnerTextAsync()).Trim();
        Assert.NotEqual(string.Empty, before, StringComparer.Ordinal);

        // The offline fixture answers every scope with the same envelope, so this proves the round trip
        // through the real circuit and the UI's own scope bookkeeping - that a choice survives a
        // re-render and a reset clears it - not a difference in the numbers themselves.
        var sourceSelect = page.Locator(".filter-bar select").First;
        var chosen = await page.Locator(".filter-bar select option").Nth(1).GetAttributeAsync("value");
        Assert.False(string.IsNullOrWhiteSpace(chosen));
        await sourceSelect.SelectOptionAsync(chosen);
        Assert.Equal(chosen, await sourceSelect.InputValueAsync());

        await page.GetByRole(AriaRole.Button, new() { Name = "Refresh", Exact = true }).ClickAsync();
        await firstMetric.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached });
        Assert.Equal(chosen, await sourceSelect.InputValueAsync());
        Assert.Equal(before, (await firstMetric.InnerTextAsync()).Trim());
        Assert.True(await page.Locator("#blazor-error-ui").IsHiddenAsync());

        await page.Locator(".filter-bar button").ClickAsync();
        Assert.Equal(string.Empty, await sourceSelect.InputValueAsync());
        await PopulatedAdminFixture.AssertPopulatedRouteAsync(page, "economics");

        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(evidenceDirectory, "admin-economics-scope-reset.png"),
            FullPage = true,
        });
        Assert.Empty(pageErrors);
        Assert.Empty(consoleErrors);
    }

    [Fact]
    public async Task Settings_rebuild_queues_the_real_maintenance_job()
    {
        var (baseUrl, email, password, evidenceDirectory) = Configuration();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            Channel = "chrome",
        });
        var page = await browser.NewPageAsync();
        var pageErrors = new List<string>();
        var consoleErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        page.Console += (_, message) =>
        {
            if (string.Equals(message.Type, "error", StringComparison.Ordinal)) consoleErrors.Add(message.Text);
        };
        await SignInAsync(page, baseUrl, email, password);
        await page.GotoAsync(baseUrl + "/admin/settings");
        var rebuild = page.Locator("article.job-row").Filter(new() { HasText = "Rebuild projection" });
        var runButton = rebuild.GetByRole(AriaRole.Button, new() { Name = "Run now" });
        await runButton.ClickAsync();
        await runButton.ClickAsync();
        try
        {
            await rebuild.GetByText("Queued:", new() { Exact = false }).WaitForAsync(new() { Timeout = 120_000 });
            PopulatedAdminFixture.InvalidateProjectionReadiness();
        }
        catch (TimeoutException)
        {
            await page.ScreenshotAsync(new PageScreenshotOptions
            {
                Path = Path.Combine(evidenceDirectory, "maintenance-timeout.png"),
                FullPage = true,
            });
            Assert.Fail($"{await rebuild.InnerTextAsync()}\nPage errors: {string.Join(" | ", pageErrors)}\nConsole errors: {string.Join(" | ", consoleErrors)}");
        }
    }

    [Fact]
    public async Task Every_route_matches_mockup_pixel_and_structural_baselines_at_desktop_and_mobile_sizes()
    {
        var (baseUrl, email, password, evidenceDirectory) = Configuration();
        var captureBaselines = string.Equals(Environment.GetEnvironmentVariable("MOSTAQLK_E2E_CAPTURE_BASELINES"), "1", StringComparison.Ordinal);
        var approvedEntries = new List<VisualBaselineEntry>();
        var approvedManifest = captureBaselines ? null : VisualParity.LoadManifest();
        var mockupManifest = VisualParity.LoadMockupManifest();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            Channel = "chrome",
        });
        var page = await browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 1440, Height = 1000 },
        });
        await page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce });
        var consoleErrors = new List<string>();
        var pageErrors = new List<string>();
        page.Console += (_, message) =>
        {
            if (string.Equals(message.Type, "error", StringComparison.Ordinal)) consoleErrors.Add(message.Text);
        };
        page.PageError += (_, error) => pageErrors.Add(error);
        await PopulatedAdminFixture.InterceptDashboardAsync(page);
        await SignInAsync(page, baseUrl, email, password);

        var failures = new List<string>();
        foreach (var breakpoint in new[] { "desktop", "mobile" })
        {
            var viewport = string.Equals(breakpoint, "desktop"
, StringComparison.Ordinal) ? new ViewportSize { Width = 1440, Height = 1000 }
                : new ViewportSize { Width = 390, Height = 844 };
            await page.SetViewportSizeAsync(viewport.Width, viewport.Height);
            foreach (var (key, _) in Pages)
            {
                await page.GotoAsync(baseUrl + "/admin/" + key);
                await PopulatedAdminFixture.AssertEveryChartPositionAsync(page, key);
                await AssertNoHorizontalOverflowAsync(page, key);
                await page.EvaluateAsync("() => document.fonts && document.fonts.ready");
                await page.WaitForTimeoutAsync(300);
                var screenshot = await page.ScreenshotAsync(new PageScreenshotOptions
                {
                    Path = Path.Combine(evidenceDirectory, $"visual-admin-{key}-{breakpoint}.png"),
                    FullPage = true,
                    Animations = ScreenshotAnimations.Disabled,
                });
                if (captureBaselines)
                {
                    approvedEntries.Add(await VisualParity.CaptureApprovedAsync(page, key, breakpoint, screenshot));
                    continue;
                }

                // The mockup is the design reference at desktop. At 390px it has no design for the
                // filter bar, query-status band or state notices that ADR-0009 mandates, so its fold is
                // measured for evidence but cannot be a gate; the approved regression baselines and the
                // fold-composition check below are what police mobile. See ADR-0018.
                foreach (var (manifest, prefix, enforced) in new[]
                {
                    (Manifest: mockupManifest, Prefix: "mockup-parity", Enforced: string.Equals(breakpoint, "desktop", StringComparison.Ordinal)),
                    (Manifest: approvedManifest!, Prefix: "visual", Enforced: true),
                })
                {
                    var baseline = VisualParity.Entry(manifest, key, breakpoint);
                    var report = await VisualParity.CompareAsync(page, baseline, screenshot, evidenceDirectory, prefix);
                    if (!report.Passed && enforced)
                    {
                        var kind = string.Equals(prefix, "visual", StringComparison.Ordinal) ? "approved regression" : "mockup design reference";
                        failures.Add($"{kind} {key}/{breakpoint}: pixel={report.PixelSimilarity:F3}, " +
                            $"color={report.ColorSimilarity:F3}, edge={report.EdgeSimilarity:F3}, " +
                            $"structure={report.StructuralSimilarity:F3}, region={report.MinimumRegionalPixelSimilarity:F3}, " +
                            $"geometryDrift={report.MaximumGeometryDrift:F3}. {string.Join("; ", report.Failures)}");
                    }
                }

                if (string.Equals(breakpoint, "mobile", StringComparison.Ordinal) && !string.Equals(key, "settings", StringComparison.Ordinal))
                {
                    // The claim is "the first content the admin came for is above the fold", and for a
                    // capability-unavailable page that content is the state panel: it has no metric grid
                    // by design. The shell learns the viewport width from the circuit, so wait for the
                    // compact layout to settle rather than sampling it mid-hydration.
                    var probe = string.Equals(PopulatedAdminFixture.Routes[key].Status, "unavailable"
, StringComparison.Ordinal) ? ".state-panel"
                        : ".metric-grid";
                    try
                    {
                        await page.WaitForFunctionAsync(
                            """
                            (selector) => {
                              const element = document.querySelector(selector);
                              return !!element && element.getBoundingClientRect().top < window.innerHeight;
                            }
                            """,
                            probe,
                            new PageWaitForFunctionOptions { Timeout = 30_000 });
                    }
                    catch (TimeoutException)
                    {
                        await page.ScreenshotAsync(new PageScreenshotOptions
                        {
                            Path = Path.Combine(evidenceDirectory, $"fold-timeout-{key}-mobile.png"),
                            FullPage = true,
                        });
                        var gridTop = await page.EvaluateAsync<double>(
                            "(selector) => document.querySelector(selector)?.getBoundingClientRect().top ?? -1",
                            probe);
                        var viewportHeight = await page.EvaluateAsync<int>("() => window.innerHeight");
                        // Recorded rather than thrown so one buried page does not hide the others; the
                        // accumulated list is the assertion at the end of the sweep.
                        failures.Add($"{key}/mobile pushed its {probe} below the first screen: " +
                            $"top {gridTop:F0}px of a {viewportHeight}px viewport.");
                    }
                }
            }
        }

        if (captureBaselines)
        {
            VisualParity.WriteApprovedManifest(approvedEntries);
        }

        Assert.True(failures.Count == 0, $"{failures.Count} visual or mobile-fold comparison(s) failed:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
        Assert.Empty(pageErrors);
        Assert.Empty(consoleErrors);
    }

    [Fact]
    public async Task Circuit_loss_surfaces_the_stale_data_banner_with_a_reload_action()
    {
        var (baseUrl, email, password, evidenceDirectory) = Configuration();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            Channel = "chrome",
        });
        var page = await browser.NewPageAsync(new BrowserNewPageOptions
        {
            ViewportSize = new ViewportSize { Width = 1440, Height = 1000 },
        });
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        await SignInAsync(page, baseUrl, email, password);

        Assert.True(await page.Locator("#connection-banner").IsHiddenAsync());

        // Blazor Server's default reconnect UI dispatches `components-reconnect-state-changed` with a
        // `{state}` detail on #components-reconnect-modal (verified against the shipped blazor.web.js);
        // dispatching it exercises the real JS-to-circuit path the shell listens on.
        await page.EvaluateAsync(@"() => {
            const modal = document.getElementById('components-reconnect-modal');
            for (const state of ['show', 'paused']) {
                modal.dispatchEvent(new CustomEvent('components-reconnect-state-changed', { detail: { state } }));
            }
        }");

        var banner = page.Locator("#connection-banner:not([hidden])");
        try
        {
            await banner.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 30_000 });
        }
        catch (TimeoutException)
        {
            await page.ScreenshotAsync(new PageScreenshotOptions
            {
                Path = Path.Combine(evidenceDirectory, "circuit-loss-banner-timeout.png"),
                FullPage = true,
            });
            Assert.Fail($"Banner hidden: {await page.Locator("#connection-banner").IsHiddenAsync()}\nPage errors: {string.Join(" | ", pageErrors)}");
        }

        Assert.Contains("last successful read", await banner.InnerTextAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.True(await banner.Locator("button[data-connection-reload]").CountAsync() == 1);

        await page.EvaluateAsync(@"() => document.getElementById('components-reconnect-modal')
            .dispatchEvent(new CustomEvent('components-reconnect-state-changed', { detail: { state: 'hide' } }))");
        await page.Locator("#connection-banner[hidden]").WaitForAsync(
            new LocatorWaitForOptions { State = WaitForSelectorState.Attached, Timeout = 30_000 });
        Assert.Empty(pageErrors);
    }

    private static async Task AssertNoHorizontalOverflowAsync(IPage page, string pageKey)
    {
        var overflow = await page.EvaluateAsync<string[]>(
            """
            () => {
                if (document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1) return [];
                return Array.from(document.querySelectorAll('*'))
                    .filter(element => element.getBoundingClientRect().right > window.innerWidth + 1)
                    .filter(element => {
                        let parent = element.parentElement;
                        while (parent) {
                            if (/(auto|scroll)/.test(getComputedStyle(parent).overflowX)) return false;
                            parent = parent.parentElement;
                        }
                        return true;
                    })
                    .slice(0, 12)
                    .map(element => `${element.tagName}.${element.className}`);
            }
            """);
        Assert.True(overflow.Length == 0, $"{pageKey} overflows the viewport: {string.Join(", ", overflow)}");
    }

    [Fact]
    public async Task Hangfire_dashboard_rejects_anonymous_users()
    {
        var (baseUrl, _, _, _) = Configuration();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true, Channel = "chrome" });
        var context = await browser.NewContextAsync();
        var response = await context.APIRequest.GetAsync(baseUrl + "/admin/hangfire");
        Assert.Equal(401, response.Status);
    }

    // boundary: Playwright IPage + HTTP credential/URL boundary
    internal static async Task SignInAsync(IPage page, string baseUrl, string email, string password)
    {
        await page.GotoAsync(baseUrl + "/admin/account/login", new PageGotoOptions { Timeout = 60_000 });
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(password);
        var signIn = page.GetByRole(AriaRole.Button, new() { Name = "Sign in" });
#pragma warning disable CS0612
        await signIn.ClickAsync(new LocatorClickOptions { NoWaitAfter = true, Timeout = 60_000 });
#pragma warning restore CS0612
        await page.WaitForFunctionAsync(
            "() => location.pathname === '/admin/overview'",
            null,
            new PageWaitForFunctionOptions { Timeout = 60_000 });
        await page.WaitForFunctionAsync(
            "() => document.documentElement.dataset.adminShellReady === 'true'",
            null,
            new PageWaitForFunctionOptions { Timeout = 60_000 });
    }

    /// <summary>
    /// Exports refuse work they cannot honour right now: 429 when the single-flight gate is taken and
    /// 503 when the projection is busy, stale, or under resource pressure. Both are documented
    /// transient refusals, so the harness waits for the terminal answer instead of asserting on a
    /// busy moment.
    /// </summary>
    // boundary: Playwright IAPIRequestContext URL boundary
    internal static async Task<IAPIResponse> GetExportAsync(IAPIRequestContext api, string url)
    {
        // A queued rebuild drops projection_meta and rewrites it when it finishes, so every export is
        // refused with 503 projection_stale for the whole job. The wait is bounded by the job, not by
        // the request: giving up at four minutes turns a slow machine into a reported product failure.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(420);
        IAPIResponse? response = null;
        while (true)
        {
            if (response is not null)
            {
                await response.DisposeAsync();
            }

            try
            {
                // A rebuild holds the projection gate, so one export request can legitimately sit in the
                // server past Playwright's fixed 30s request timeout. That is the product behaviour under
                // load, not a failure: the attempt is retried until the job's own bound expires.
                response = await api.GetAsync(url);
            }
            catch (TimeoutException)
            {
                if (DateTimeOffset.UtcNow >= deadline)
                {
                    throw;
                }

                await Task.Delay(TimeSpan.FromSeconds(2));
                continue;
            }

            if (response.Status != 429 && response.Status != 503)
            {
                return response;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                return response;
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static List<List<string>> ReadCsvRows(string csv)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var index = 0;
        while (index < csv.Length)
        {
            var character = csv[index];
            if (quoted)
            {
                if (character == '"')
                {
                    if (index + 1 < csv.Length && csv[index + 1] == '"')
                    {
                        field.Append('"');
                        index++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    field.Append(character);
                }
            }
            else if (character == '"' && field.Length == 0)
            {
                quoted = true;
            }
            else if (character == ',')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (character is '\r' or '\n')
            {
                if (character == '\r' && index + 1 < csv.Length && csv[index + 1] == '\n')
                {
                    index++;
                }

                row.Add(field.ToString());
                field.Clear();
                if (row.Any(value => value.Length > 0))
                {
                    rows.Add(row);
                }

                row = [];
            }
            else
            {
                field.Append(character);
            }

            index++;
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }

        return rows;
    }

    private static (string BaseUrl, string Email, string Password, string EvidenceDirectory) Configuration()
    {
        var baseUrl = Environment.GetEnvironmentVariable("ADMIN_E2E_URL") ?? "http://127.0.0.1:5099";
        var email = Environment.GetEnvironmentVariable("ADMIN_E2E_EMAIL") ?? "admin@example.test";
        var password = Environment.GetEnvironmentVariable("ADMIN_E2E_PASSWORD") ?? "SyntheticOnly123!";
        var evidenceDirectory = Environment.GetEnvironmentVariable("EVIDENCE_DIR")
            ?? Path.Combine(Path.GetTempPath(), "mostaqlk-e2e");
        Directory.CreateDirectory(evidenceDirectory);
        return (baseUrl, email, password, evidenceDirectory);
    }
}
