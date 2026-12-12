using System.Text.Json;
using MostaqlK.E2E;

namespace MostaqlK.E2E;

public sealed class FixtureContractTests
{
    [Fact]
    public void Populated_dashboard_fixture_covers_all_routes_with_real_cards_series_and_rows()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(FixturePath("populated-dashboard.json")));
        Assert.Equal(PopulatedAdminFixture.Routes.Count, document.RootElement.EnumerateObject().Count());
        var expectedSeries = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["overview"] = 3,
            ["lifecycle"] = 7,
            ["economics"] = 8,
            ["skills"] = 3,
            ["clients"] = 2,
            ["freelancers"] = 7,
            ["timing"] = 9,
            ["content"] = 4,
            ["scoring"] = 3,
            ["telemetry"] = 4,
            ["settings"] = 3,
        };

        foreach (var (page, seriesCount) in expectedSeries)
        {
            var expectedStatus = PopulatedAdminFixture.Routes[page].Status;
            var envelope = document.RootElement.GetProperty(page);
            // The fixture must state the same status the real DashboardQueryService computes for this page;
            // AnalyticsTests pins that mapping against SQLite plus DuckDB.
            Assert.Equal(expectedStatus, envelope.GetProperty("status").GetString());
            Assert.True(envelope.GetProperty("sampleCount").GetInt32() > 0);
            var data = envelope.GetProperty("data");
            Assert.True(data.GetProperty("cards").GetArrayLength() >= 4);
            Assert.Equal(seriesCount, data.GetProperty("series").GetArrayLength());

            var populatedSeries = 0;
            foreach (var series in data.GetProperty("series").EnumerateArray())
            {
                var points = series.GetProperty("points").EnumerateArray().ToArray();
                Assert.NotEmpty(points);
                if (points.Any(point => point.GetProperty("value").ValueKind != JsonValueKind.Null))
                {
                    populatedSeries++;
                }
            }

            switch (expectedStatus)
            {
                case "unavailable":
                    Assert.Equal(0, populatedSeries);
                    Assert.Equal(0, data.GetProperty("table").GetProperty("rows").GetArrayLength());
                    Assert.Contains(envelope.GetProperty("warnings").EnumerateArray(),
                        warning => warning.GetString()!.Contains("no bidder/freelancer facts", StringComparison.OrdinalIgnoreCase));
                    break;
                case "partial":
                    Assert.True(populatedSeries > 0, $"{page} is partial without any populated series.");
                    Assert.True(populatedSeries < seriesCount, $"{page} is partial although every series holds values.");
                    Assert.True(data.GetProperty("table").GetProperty("rows").GetArrayLength() >= 3);
                    break;
                default:
                    Assert.Equal(seriesCount, populatedSeries);
                    Assert.True(data.GetProperty("table").GetProperty("rows").GetArrayLength() >= 3);
                    break;
            }

            if (page is not ("settings" or "freelancers"))
            {
                Assert.Contains(envelope.GetProperty("warnings").EnumerateArray(),
                    warning => warning.GetString()!.Contains("discovered_at", StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    [Fact]
    public void Parquet_reader_uses_real_duckdb_readback()
    {
        var path = FixturePath("empty-readback.parquet");
        Assert.Equal(0, DuckDbParquetReader.CountRows(path));
    }

    [Fact]
    public async Task Visual_pixel_comparator_scores_identical_baseline_as_one()
    {
        var manifest = VisualParity.LoadManifest();
        var baseline = VisualParity.Entry(manifest, "overview", "desktop");
        var root = RepositoryRoot();
        var png = await File.ReadAllBytesAsync(Path.Combine(root, "tests", "MostaqlK.E2E", "VisualBaselines", baseline.Image));
        var evidence = Path.Combine(Path.GetTempPath(), "mostaqlk-visual-self-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(evidence);
        try
        {
            using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new Microsoft.Playwright.BrowserTypeLaunchOptions
            {
                Headless = true,
                Channel = "chrome",
            });
            var page = await browser.NewPageAsync();
            var report = await VisualParity.CompareAsync(page, baseline, png, evidence);
            Assert.InRange(report.PixelSimilarity, 0.999, 1.001);
            Assert.InRange(report.ColorSimilarity, 0.999, 1.001);
            Assert.InRange(report.EdgeSimilarity, 0.999, 1.001);
            Assert.InRange(report.MinimumRegionalPixelSimilarity, 0.999, 1.001);
        }
        finally
        {
            Directory.Delete(evidence, recursive: true);
        }
    }

    [Fact]
    public void Approved_mockup_baselines_cover_every_route_and_breakpoint_with_thresholds()
    {
        var manifest = VisualParity.LoadManifest();
        Assert.Equal(22, manifest.Entries.Count);
        Assert.Equal(11, manifest.Entries.Select(entry => entry.Route).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(20, manifest.Entries.Where(entry => string.Equals(entry.Breakpoint, "desktop", StringComparison.Ordinal))
            .SelectMany(entry => entry.Structure.ChartIds).Distinct(StringComparer.Ordinal).Count());

        foreach (var route in PopulatedAdminFixture.Routes.Keys)
        {
            foreach (var breakpoint in new[] { "desktop", "mobile" })
            {
                var entry = VisualParity.Entry(manifest, route, breakpoint);
                var path = Path.Combine(RepositoryRoot(), "tests", "MostaqlK.E2E", "VisualBaselines", entry.Image);
                Assert.True(File.Exists(path), $"Missing visual baseline: {path}");
                Assert.Equal(entry.ImageSize, VisualParity.ReadPngSize(File.ReadAllBytes(path)));
                Assert.InRange(entry.Thresholds.MinimumPixelSimilarity, 0.01, 0.99);
                Assert.InRange(entry.Thresholds.MinimumStructuralSimilarity, 0.01, 0.99);
                Assert.InRange(entry.Thresholds.MinimumColorSimilarity, 0.01, 0.99);
                Assert.InRange(entry.Thresholds.MinimumRegionalPixelSimilarity, 0.01, 0.99);
                Assert.InRange(entry.Thresholds.MinimumEdgeSimilarity, 0.01, 0.99);
                Assert.InRange(entry.Thresholds.MaximumGeometryDrift, 0.001, 0.25);
            }
        }
    }

    private static string FixturePath(string fileName)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "tests", "Fixtures", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new FileNotFoundException($"Could not locate tests/Fixtures/{fileName}.");
    }

    private static string RepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "MostaqlK.Web.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}
