using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Playwright;

namespace MostaqlK.E2E;

// boundary: rendered-page title/status text + DOM chart-count expectation DTO
internal sealed record AdminRouteExpectation(string Title, string Status, int ChartCount, bool RequiresRows = true);

internal static class PopulatedAdminFixture
{
    // boundary: Playwright page-key route table keys are raw URL path segments
    internal static IReadOnlyDictionary<string, AdminRouteExpectation> Routes { get; } =
        new Dictionary<string, AdminRouteExpectation>(StringComparer.Ordinal)
        {
            ["overview"] = new("Overview", "ok", 1),
            ["lifecycle"] = new("Lifecycle & Velocity", "ok", 4),
            ["economics"] = new("Economics & Pricing", "ok", 2),
            ["skills"] = new("Skills & Niches", "ok", 2),
            ["clients"] = new("Clients & Owners", "ok", 1),
            ["freelancers"] = new("Freelancers & Bidders", "ok", 2),
            ["timing"] = new("Timing & Heatmaps", "ok", 2),
            ["content"] = new("Content & Briefs", "ok", 2),
            ["scoring"] = new("Sniper & Scoring", "ok", 2),
            ["telemetry"] = new("Scraper & Telemetry", "ok", 1),
            ["settings"] = new("Settings & Storage", "ok", 1),
        };

    private static readonly SemaphoreSlim SeedGate = new(1, 1);
    private static bool _seeded;
    private static bool _projectionReady;

    internal static async Task EnsureSeededAsync()
    {
        await SeedGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_seeded)
            {
                return;
            }

            var dataRoot = Environment.GetEnvironmentVariable("Admin__DataRoot")
                ?? Environment.GetEnvironmentVariable("ADMIN_E2E_DATA_ROOT");
            if (string.IsNullOrWhiteSpace(dataRoot))
            {
                throw new InvalidOperationException(
                    "Populated E2E fixtures require Admin__DataRoot to point at the isolated E2E data root.");
            }

            var database = Path.Combine(dataRoot, "admin_live.db");
            if (!File.Exists(database))
            {
                throw new FileNotFoundException("The Admin E2E host did not create admin_live.db.", database);
            }

            var script = RepositoryFile("tests", "Fixtures", "seed_populated_admin.py");
            await RunSeederAsync(script, database, clearOnly: false).ConfigureAwait(false);
            _seeded = true;
        }
        finally
        {
            SeedGate.Release();
        }
    }

    internal static async Task ClearSeededAsync()
    {
        await SeedGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var dataRoot = Environment.GetEnvironmentVariable("Admin__DataRoot")
                ?? Environment.GetEnvironmentVariable("ADMIN_E2E_DATA_ROOT");
            if (string.IsNullOrWhiteSpace(dataRoot))
            {
                throw new InvalidOperationException(
                    "Clearing populated E2E fixtures requires Admin__DataRoot to point at the isolated E2E data root.");
            }

            var database = Path.Combine(dataRoot, "admin_live.db");
            var script = RepositoryFile("tests", "Fixtures", "seed_populated_admin.py");
            await RunSeederAsync(script, database, clearOnly: true).ConfigureAwait(false);
            _seeded = false;
            _projectionReady = false;
        }
        finally
        {
            SeedGate.Release();
        }
    }

    /// <summary>
    /// A queued rebuild makes the previously verified projection readiness stale: exports are refused
    /// with 503 until it lands, so anything that queues one must force readiness to be re-proved.
    /// </summary>
    internal static void InvalidateProjectionReadiness() => _projectionReady = false;

    // boundary: Playwright base-URL boundary
    internal static async Task EnsureProjectionEmptyAsync(string baseUrl, IAPIRequestContext api)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        string? lastBody = null;
        do
        {
            var response = await api.GetAsync(baseUrl + "/api/v1/dashboard/overview").ConfigureAwait(false);
            lastBody = await response.TextAsync().ConfigureAwait(false);
            if (!response.Ok)
            {
                throw new InvalidOperationException($"Empty dashboard request failed ({response.Status}): {lastBody}");
            }

            using var json = JsonDocument.Parse(lastBody);
            if (json.RootElement.GetProperty("sampleCount").GetInt32() == 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
        } while (DateTimeOffset.UtcNow < deadline);

        throw new InvalidOperationException($"Synthetic Admin fixture rows remained in the projection: {lastBody}");
    }

    /// <summary>
    /// Seeds the isolated store and proves the rows reached the queryable projection. The rebuild is
    /// triggered through the real maintenance queue and verified through the streaming export, because
    /// a dashboard poll would only report the offline fixture envelope in fixture mode.
    /// </summary>
    // boundary: Playwright base-URL boundary
    internal static async Task EnsureProjectionPopulatedAsync(IPage page, string baseUrl, IAPIRequestContext api)
    {
        await EnsureSeededAsync().ConfigureAwait(false);
        if (_projectionReady)
        {
            return;
        }

        // Ask the projection before waking it: a rebuild holds the gate for minutes and stalls every
        // other read in the run, so queueing one to prove seeding that is already provable by a single
        // successful export is the more expensive choice. The job is the fallback, not the routine.
        if (await ReadProjectedCountAsync(api, baseUrl).ConfigureAwait(false) >= 20)
        {
            _projectionReady = true;
            return;
        }

        // A rebuild holds the projection read lease while it runs, so queueing one per test would
        // make every later dashboard read wait behind it. Once per process is enough to prove the
        // seeded rows reached the queryable projection.
        await page.GotoAsync(baseUrl + "/admin/settings").ConfigureAwait(false);
        var rebuild = page.Locator("article.job-row").Filter(new() { HasText = "Rebuild projection" });
        var runButton = rebuild.GetByRole(AriaRole.Button, new() { Name = "Run now" });
        await runButton.ClickAsync().ConfigureAwait(false);
        await rebuild.GetByText("Queued:", new() { Exact = false })
            .WaitForAsync(new() { Timeout = 120_000 }).ConfigureAwait(false);

        var deadline = DateTimeOffset.UtcNow.AddSeconds(300);
        string? lastBody = null;
        var consecutive = 0;
        while (true)
        {
            await using var response = await AdminBrowserTests.GetExportAsync(api, baseUrl + "/api/v1/exports/overview?format=csv")
                .ConfigureAwait(false);
            lastBody = await response.TextAsync().ConfigureAwait(false);
            if (!response.Ok)
            {
                throw new InvalidOperationException($"Populated export request failed ({response.Status}): {lastBody}");
            }

            // The overview export aggregates per source, so readiness is the reported project count.
            // Two consecutive readings are required: the first can be answered by the pre-rebuild
            // projection while the queued job is still waiting for the gate, and that job then drops
            // projection_meta underneath every later export.
            var lines = lastBody.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var projected = lines.Length >= 2
                && int.TryParse(lines[1].Split(',')[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : 0;
            consecutive = projected >= 20 ? consecutive + 1 : 0;
            if (consecutive >= 2)
            {
                _projectionReady = true;
                return;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }

        throw new InvalidOperationException(
            $"The seeded rows never reached the queryable projection. Last overview aggregate export: {lastBody}.");
    }

    /// <summary>
    /// The project count the overview aggregate export reports right now, or -1 when the projection
    /// cannot answer yet. One bounded request: this is a probe, not the export test's retry budget.
    /// </summary>
    private static async Task<int> ReadProjectedCountAsync(IAPIRequestContext api, string baseUrl)
    {
        try
        {
            await using var response = await api.GetAsync(
                baseUrl + "/api/v1/exports/overview?format=csv").ConfigureAwait(false);
            if (!response.Ok)
            {
                return -1;
            }

            var lines = (await response.TextAsync().ConfigureAwait(false))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return lines.Length >= 2
                && int.TryParse(lines[1].Split(',')[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var projected)
                    ? projected
                    : -1;
        }
        catch (TimeoutException)
        {
            return -1;
        }
    }

    internal static async Task InterceptDashboardAsync(IPage page)
    {
        var path = RepositoryFile("tests", "Fixtures", "populated-dashboard.json");
        var json = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        await page.RouteAsync("**/api/v1/dashboard/**", async route =>
        {
            var request = route.Request;
            var segments = request.Url.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var pageKey = segments[^1].Split('?', 2)[0];
            if (!document.RootElement.TryGetProperty(pageKey, out var envelope))
            {
                await route.ContinueAsync().ConfigureAwait(false);
                return;
            }

            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200,
                ContentType = "application/json",
                Body = envelope.GetRawText(),
            }).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    // boundary: Playwright page-key/status text boundary
    internal static async Task WaitForTerminalAsync(IPage page, string pageKey, string expectedStatus = "ok")
    {
        await page.WaitForFunctionAsync(
            "expected => Array.from(document.querySelectorAll('.query-status .status-badge'))" +
            ".some(element => (element.textContent || '').trim().toLowerCase() === expected)",
            expectedStatus,
            // Generous because the terminal state depends on a real circuit, a real query and, in
            // the offline profile, a projection rebuild; a slow machine is not a missing state.
            new PageWaitForFunctionOptions { Timeout = 120_000 }).ConfigureAwait(false);
        await AssertNoLoadingOrHandledErrorAsync(page).ConfigureAwait(false);
        var active = page.Locator($"a.nav-link[href='/admin/{pageKey}'][aria-current='page']");
        if (await active.CountAsync().ConfigureAwait(false) > 0)
        {
            await active.First.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Attached }).ConfigureAwait(false);
        }
    }

    // boundary: Playwright page-key text boundary
    internal static async Task AssertPopulatedRouteAsync(IPage page, string pageKey)
    {
        var expectation = Routes[pageKey];
        await WaitForTerminalAsync(page, pageKey, expectation.Status).ConfigureAwait(false);
        Assert.Equal(expectation.ChartCount, await page.Locator(".chart-panel").CountAsync().ConfigureAwait(false));

        if (string.Equals(expectation.Status, "unavailable", StringComparison.Ordinal))
        {
            var statePanel = page.Locator(".state-panel").First;
            Assert.Contains("capability is unavailable", await statePanel.InnerTextAsync().ConfigureAwait(false), StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, await page.Locator(".table-zone tbody tr").CountAsync().ConfigureAwait(false));
            await AssertChartPositionsAsync(page, pageKey, expectation.Status).ConfigureAwait(false);
            return;
        }

        if (string.Equals(pageKey, "settings", StringComparison.Ordinal))
        {
            // The storage page is configuration and capacity, not KPI cards.
            Assert.True(await page.Locator(".settings-card").CountAsync().ConfigureAwait(false) >= 4);
            Assert.True(await page.Locator(".storage-summary dd").CountAsync().ConfigureAwait(false) > 0);
        }
        else
        {
            var cards = page.Locator(".metric-card");
            Assert.True(await cards.CountAsync().ConfigureAwait(false) > 0, $"{pageKey} rendered no populated metric cards.");
            foreach (var card in await cards.AllAsync().ConfigureAwait(false))
            {
                Assert.False(string.IsNullOrWhiteSpace(await card.Locator(".metric-value").InnerTextAsync().ConfigureAwait(false)),
                    $"{pageKey} rendered an empty metric value.");
            }

            if (expectation.RequiresRows)
            {
                Assert.True(await page.Locator(".table-zone tbody tr").CountAsync().ConfigureAwait(false) > 0,
                    $"{pageKey} rendered no populated table rows.");
            }
        }

        await AssertChartPositionsAsync(page, pageKey, expectation.Status).ConfigureAwait(false);
    }

    // boundary: Playwright page-key text boundary
    internal static async Task AssertEveryChartPositionAsync(IPage page, string pageKey)
    {
        var expectation = Routes[pageKey];
        await WaitForTerminalAsync(page, pageKey, expectation.Status).ConfigureAwait(false);
        Assert.Equal(expectation.ChartCount, await page.Locator(".chart-panel").CountAsync().ConfigureAwait(false));
        if (!string.Equals(pageKey, "settings", StringComparison.Ordinal) && !string.Equals(expectation.Status, "unavailable", StringComparison.Ordinal))
        {
            Assert.True(await page.Locator(".metric-card").CountAsync().ConfigureAwait(false) > 0);
            Assert.True(await page.Locator(".table-zone tbody tr").CountAsync().ConfigureAwait(false) > 0);
        }

        await AssertChartPositionsAsync(page, pageKey, expectation.Status).ConfigureAwait(false);
    }

    /// <summary>
    /// Every chart position must be terminal, and the population must agree with the envelope status:
    /// ok means every position holds values, partial means at least one position or one value cell is
    /// explicitly missing, unavailable means every position states that it has no values.
    /// </summary>
    private static async Task AssertChartPositionsAsync(IPage page, string pageKey, string status)
    {
        // ApexCharts paints after Blazor hydration, so a populated panel is only terminal once its
        // SVG exists. Waiting here (rather than sleeping) is what catches a chart that hydrates to an
        // empty box at a narrow viewport.
        await page.WaitForFunctionAsync(
            """
            () => Array.from(document.querySelectorAll('.chart-panel'))
                .every(panel => !!panel.querySelector('.chart-empty')
                    || !!panel.querySelector('.apex-chart svg, .matrix-chart, .bridge-chart, .distribution-chart'))
            """,
            null,
            new PageWaitForFunctionOptions { Timeout = 30_000 }).ConfigureAwait(false);

        var charts = page.Locator(".chart-panel");
        var count = await charts.CountAsync().ConfigureAwait(false);
        var populated = 0;
        var explicitlyEmpty = 0;
        for (var index = 0; index < count; index++)
        {
            var chart = charts.Nth(index);
            var title = await chart.Locator("h3").InnerTextAsync().ConfigureAwait(false);
            Assert.True(await chart.Locator(".inline-notice.warning[role='alert']").CountAsync().ConfigureAwait(false) == 0,
                $"{pageKey}/{title} rendered a handled chart error.");
            var emptyStates = await chart.Locator(".chart-empty").CountAsync().ConfigureAwait(false);
            if (emptyStates > 0)
            {
                Assert.True(await chart.Locator(".apex-chart, .matrix-chart, .bridge-chart, .distribution-chart").CountAsync().ConfigureAwait(false) == 0,
                    $"{pageKey}/{title} rendered both a chart surface and an empty state.");
                explicitlyEmpty++;
                continue;
            }

            Assert.True(await chart.Locator(".chart-data-details tbody tr").CountAsync().ConfigureAwait(false) > 0,
                $"{pageKey}/{title} rendered no chart data table rows.");
            // A populated position must paint: the Apex surface only counts once its SVG exists,
            // which is what catches a chart that hydrates to an empty box at a narrow viewport.
            var painted = await chart.Locator(".apex-chart svg, .matrix-chart, .bridge-chart, .distribution-chart")
                .CountAsync().ConfigureAwait(false);
            Assert.True(painted > 0, $"{pageKey}/{title} rendered neither a painted chart surface nor an empty state.");
            populated++;
        }

        // A partial scope can be partial inside one chart position: the series exists but some
        // labels have no fact, which the data table prints as the em-dash missing marker.
        var missingValueCells = await page.EvaluateAsync<int>(
            """
            () => Array.from(document.querySelectorAll('.chart-data-details tbody td'))
                .filter(cell => (cell.textContent || '').trim() === '\u2014').length
            """
        ).ConfigureAwait(false);

        switch (status)
        {
            case "unavailable":
                Assert.Equal(count, explicitlyEmpty);
                break;
            case "partial":
                Assert.True(populated > 0, $"{pageKey} is reported partial but no chart position holds data.");
                Assert.True(explicitlyEmpty > 0 || missingValueCells > 0,
                    $"{pageKey} is reported partial although every chart position and value cell is populated.");
                break;
            default:
                Assert.True(populated > 0, $"{pageKey} rendered no populated chart surface.");
                Assert.Equal(0, explicitlyEmpty);
                break;
        }
    }

    private static async Task AssertNoLoadingOrHandledErrorAsync(IPage page)
    {
        Assert.Equal(0, await page.Locator(".loading-state").CountAsync().ConfigureAwait(false));
        Assert.Equal(0, await page.Locator(".state-panel.error").CountAsync().ConfigureAwait(false));
        Assert.True(await page.Locator("#blazor-error-ui").IsHiddenAsync().ConfigureAwait(false),
            "Blazor surfaced an unhandled error bar over the rendered page.");
        var body = await page.Locator("body").InnerTextAsync().ConfigureAwait(false);
        Assert.DoesNotContain("Dashboard data could not be loaded", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Loading dashboard data", body, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task RunSeederAsync(string script, string database, bool clearOnly)
    {
        var python = FindPython();
        var startInfo = new ProcessStartInfo(python)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        startInfo.ArgumentList.Add(script);
        startInfo.ArgumentList.Add(database);
        if (clearOnly)
        {
            startInfo.ArgumentList.Add("--clear");
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start Python fixture seeder: {python}");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Populated Admin fixture seeder failed ({process.ExitCode}).{Environment.NewLine}{await stderr}{await stdout}");
        }
    }

    private static string FindPython()
    {
        foreach (var candidate in new[] { "python", "python3", "py" })
        {
            var startInfo = new ProcessStartInfo(candidate)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.ArgumentList.Add("--version");
            try
            {
                using var process = Process.Start(startInfo);
                if (process is not null)
                {
                    process.WaitForExit(5_000);
                    if (process.ExitCode == 0)
                    {
                        return candidate;
                    }
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Try the next installed Python launcher.
            }
        }

        throw new InvalidOperationException("Python 3 is required to seed the isolated populated Admin E2E SQLite fixture.");
    }

    private static string RepositoryFile(params string[] segments)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(new[] { current.FullName }.Concat(segments).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new FileNotFoundException($"Could not locate repository fixture: {Path.Combine(segments)}");
    }
}
