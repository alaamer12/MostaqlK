using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using Xunit;

namespace MostaqlK.E2E;

[AttributeUsage(AttributeTargets.Method)]
public sealed class LiveMostaqlFactAttribute : FactAttribute
{
    public LiveMostaqlFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("MOSTAQLK_LIVE_INGESTION"), "1", StringComparison.Ordinal))
        {
            Skip = "Set MOSTAQLK_LIVE_INGESTION=1 to run the authorized anonymous Mostaql network test.";
        }
    }
}

[Trait("Lane", "live")]
public sealed class LiveMostaqlTests
{
    [LiveMostaqlFact]
    public async Task Anonymous_discovery_reaches_persistence_projection_and_ui()
    {
        var baseUrl = Environment.GetEnvironmentVariable("ADMIN_E2E_URL") ?? "http://127.0.0.1:5099";
        var email = Environment.GetEnvironmentVariable("ADMIN_E2E_EMAIL") ?? "admin@example.test";
        var password = Environment.GetEnvironmentVariable("ADMIN_E2E_PASSWORD") ?? "SyntheticOnly123!";
        var evidenceDirectory = Environment.GetEnvironmentVariable("EVIDENCE_DIR")
            ?? Path.Combine(Path.GetTempPath(), "mostaqlk-live-mostaql");
        Directory.CreateDirectory(evidenceDirectory);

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
        await AdminBrowserTests.SignInAsync(page, baseUrl, email, password);
        await PopulatedAdminFixture.ClearSeededAsync();
        await PopulatedAdminFixture.EnsureProjectionEmptyAsync(baseUrl, page.Context.APIRequest);

        await page.GotoAsync(baseUrl + "/admin/telemetry");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Scraper & Telemetry", Exact = true }).WaitForAsync();
        await page.WaitForFunctionAsync(
            "() => document.documentElement.dataset.adminShellReady === 'true'",
            null,
            new PageWaitForFunctionOptions { Timeout = 60_000 });
        // The select's accessible name is the label text the page actually renders ("Poll target");
        // "Command target" was the id of the scope note, never a label, and this wait timed out on it.
        await page.GetByLabel("Poll target").SelectOptionAsync("mostaql");
        await page.GetByRole(AriaRole.Button, new() { Name = "Run poll now" }).ClickAsync();
        try
        {
            await page.GetByText("Poll request accepted", new() { Exact = false }).WaitForAsync();
        }
        catch (TimeoutException)
        {
            Assert.Fail(await page.Locator("body").InnerTextAsync());
        }

        var sourceRow = page.Locator("table tbody tr").Filter(new() { HasText = "mostaql" });
        await sourceRow.WaitForAsync();
        // Anonymous discovery plus detail attempts over the real network is bounded by mostaql.com, not
        // by this process: 90s was a guess that turned a slow scrape into a reported failure.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(240);
        while (true)
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Refresh status" }).ClickAsync();
            try
            {
                await page.WaitForFunctionAsync(
                    """
                    () => Array.from(document.querySelectorAll('table tbody tr'))
                        .some(row => row.textContent.includes('mostaql')
                            && row.textContent.includes('INGEST-SESSION-001')
                            && !row.textContent.includes('Not recorded'))
                    """,
                    null,
                    new PageWaitForFunctionOptions { Timeout = 5_000, PollingInterval = 250 });
                break;
            }
            catch (TimeoutException) when (DateTimeOffset.UtcNow < deadline)
            {
                // The next iteration refreshes the real status again; no fixed sleep guesses completion.
            }
            catch (TimeoutException)
            {
                Assert.Fail("The telemetry table never reported an attempt for mostaql within 240s. " +
                    $"Row text at deadline: {await sourceRow.InnerTextAsync()}");
            }
        }

        var sourceText = await sourceRow.InnerTextAsync();
        Assert.False(sourceText.Contains("Not recorded", StringComparison.Ordinal), sourceText);
        Assert.Contains("INGEST-SESSION-001", sourceText);
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(evidenceDirectory, "live-mostaql-telemetry.png"),
            FullPage = true,
        });

        await page.GotoAsync(baseUrl + "/admin/overview");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Overview", Exact = true }).WaitForAsync();
        var status = page.Locator(".query-status").First;
        deadline = DateTimeOffset.UtcNow.AddSeconds(90);
        while (true)
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Refresh", Exact = true }).First.ClickAsync();
            try
            {
                await page.WaitForFunctionAsync(
                    """
                    () => {
                        const status = document.querySelector('.query-status');
                        return status && !status.textContent.includes('Sample: 0');
                    }
                    """,
                    null,
                    new PageWaitForFunctionOptions { Timeout = 5_000, PollingInterval = 250 });
                break;
            }
            catch (TimeoutException) when (DateTimeOffset.UtcNow < deadline)
            {
                // Refresh again until the real projection exposes a non-empty sample.
            }
        }

        var statusText = await status.InnerTextAsync();
        Assert.DoesNotContain("Sample: 0", statusText);
        await page.Locator(".apexcharts-canvas").First.WaitForAsync(new() { Timeout = 30_000 });
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(evidenceDirectory, "live-mostaql-overview.png"),
            FullPage = true,
        });
    }
}
