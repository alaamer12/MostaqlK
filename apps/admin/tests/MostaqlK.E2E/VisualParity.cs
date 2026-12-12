using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Playwright;

namespace MostaqlK.E2E;

// boundary: visual-baseline JSON wire DTO (System.Text.Json)
internal sealed record VisualThresholds(
    [property: JsonPropertyName("minimumPixelSimilarity")] double MinimumPixelSimilarity,
    [property: JsonPropertyName("minimumStructuralSimilarity")] double MinimumStructuralSimilarity,
    [property: JsonPropertyName("minimumColorSimilarity")] double MinimumColorSimilarity,
    [property: JsonPropertyName("minimumRegionalPixelSimilarity")] double MinimumRegionalPixelSimilarity,
    [property: JsonPropertyName("minimumEdgeSimilarity")] double MinimumEdgeSimilarity,
    [property: JsonPropertyName("maximumGeometryDrift")] double MaximumGeometryDrift);

// boundary: Playwright bounding-box geometry DTO
internal sealed record VisualRect(double X, double Y, double Width, double Height);

// boundary: visual-baseline JSON wire DTO (System.Text.Json)
internal sealed record VisualStructure(
    [property: JsonPropertyName("navigationItems")] int NavigationItems,
    [property: JsonPropertyName("metricCards")] int MetricCards,
    [property: JsonPropertyName("chartSurfaces")] int ChartSurfaces,
    [property: JsonPropertyName("tables")] int Tables,
    [property: JsonPropertyName("zones")] int Zones,
    [property: JsonPropertyName("chartIds")] IReadOnlyList<string> ChartIds,
    [property: JsonPropertyName("rail")] VisualRect? Rail,
    [property: JsonPropertyName("topbar")] VisualRect? Topbar,
    [property: JsonPropertyName("surface")] VisualRect? Surface,
    [property: JsonPropertyName("title")] VisualRect? Title,
    [property: JsonPropertyName("scrollWidth")] int ScrollWidth,
    [property: JsonPropertyName("clientWidth")] int ClientWidth);

// boundary: visual-baseline JSON wire DTO (System.Text.Json)
internal sealed record VisualBaselineEntry(
    [property: JsonPropertyName("route")] string Route,
    [property: JsonPropertyName("breakpoint")] string Breakpoint,
    [property: JsonPropertyName("viewport")] ViewportSize Viewport,
    [property: JsonPropertyName("deviceScaleFactor")] int DeviceScaleFactor,
    [property: JsonPropertyName("image")] string Image,
    [property: JsonPropertyName("imageSize")] PngSize ImageSize,
    [property: JsonPropertyName("structure")] VisualStructure Structure,
    [property: JsonPropertyName("thresholds")] VisualThresholds Thresholds,
    [property: JsonPropertyName("enforceGeometryDrift")] bool EnforceGeometryDrift = false);

// boundary: visual-baseline JSON wire DTO (System.Text.Json)
internal sealed record PngSize(
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height);

// boundary: visual-baseline JSON wire DTO (System.Text.Json)
internal sealed record VisualBaselineManifest(
    [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
    [property: JsonPropertyName("source")] string Source,
    [property: JsonPropertyName("sourceSha256")] string SourceSha256,
    [property: JsonPropertyName("capturedAt")] string CapturedAt,
    [property: JsonPropertyName("captureState")] string CaptureState,
    [property: JsonPropertyName("reducedMotion")] bool ReducedMotion,
    [property: JsonPropertyName("normalization")] string Normalization,
    [property: JsonPropertyName("evidenceRule")] string EvidenceRule,
    [property: JsonPropertyName("entries")] IReadOnlyList<VisualBaselineEntry> Entries);

// boundary: visual-baseline JSON wire DTO (System.Text.Json)
internal sealed record PixelMetrics(
    [property: JsonPropertyName("pixelSimilarity")] double PixelSimilarity,
    [property: JsonPropertyName("colorSimilarity")] double ColorSimilarity,
    [property: JsonPropertyName("edgeSimilarity")] double EdgeSimilarity,
    [property: JsonPropertyName("changedPixelRatio")] double ChangedPixelRatio,
    [property: JsonPropertyName("minimumRegionalPixelSimilarity")] double MinimumRegionalPixelSimilarity,
    [property: JsonPropertyName("regionalPixelSimilarity")] IReadOnlyList<double> RegionalPixelSimilarity,
    [property: JsonPropertyName("heatmapDistinctColors")] int HeatmapDistinctColors,
    [property: JsonPropertyName("heatmapPng")] string HeatmapPng);

// boundary: visual-baseline JSON wire DTO (System.Text.Json)
internal sealed record DomStructure(
    [property: JsonPropertyName("navigationItems")] int NavigationItems,
    [property: JsonPropertyName("metricCards")] int MetricCards,
    [property: JsonPropertyName("chartPanels")] int ChartPanels,
    [property: JsonPropertyName("tables")] int Tables,
    [property: JsonPropertyName("settingsCards")] int SettingsCards,
    [property: JsonPropertyName("zones")] int Zones,
    [property: JsonPropertyName("chartIds")] IReadOnlyList<string> ChartIds,
    [property: JsonPropertyName("rail")] VisualRect? Rail,
    [property: JsonPropertyName("topbar")] VisualRect? Topbar,
    [property: JsonPropertyName("surface")] VisualRect? Surface,
    [property: JsonPropertyName("title")] VisualRect? Title,
    [property: JsonPropertyName("scrollWidth")] int ScrollWidth,
    [property: JsonPropertyName("clientWidth")] int ClientWidth);

// boundary: visual-baseline JSON wire DTO (System.Text.Json)
internal sealed record VisualComparisonReport(
    string Route,
    string Breakpoint,
    bool Passed,
    double PixelSimilarity,
    double ColorSimilarity,
    double EdgeSimilarity,
    double StructuralSimilarity,
    double MinimumRegionalPixelSimilarity,
    double MaximumGeometryDrift,
    IReadOnlyList<string> Failures,
    VisualThresholds Thresholds);

internal static class VisualParity
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    internal static VisualBaselineManifest LoadManifest() => LoadManifestFile("approved-manifest.json");

    internal static VisualBaselineManifest LoadMockupManifest() => LoadManifestFile("manifest.json");

    private static VisualBaselineManifest LoadManifestFile(string fileName)
    {
        var root = FindRepositoryRoot();
        var path = Path.Combine(root, "tests", "MostaqlK.E2E", "VisualBaselines", fileName);
        var manifest = JsonSerializer.Deserialize<VisualBaselineManifest>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"Visual baseline manifest is empty: {path}");
        var sourcePath = Path.Combine(root, manifest.Source.Replace('/', Path.DirectorySeparatorChar));
        var sourceHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sourcePath))).ToLowerInvariant();
        if (!string.Equals(sourceHash, manifest.SourceSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"The approved visual source changed after baselines were captured. Recapture baselines for {manifest.Source}.");
        }

        return manifest;
    }

    // boundary: visual-baseline manifest route/breakpoint keys
    internal static VisualBaselineEntry Entry(VisualBaselineManifest manifest, string route, string breakpoint) =>
        manifest.Entries.Single(entry => string.Equals(entry.Route, route, StringComparison.Ordinal) && string.Equals(entry.Breakpoint, breakpoint, StringComparison.Ordinal));

    // boundary: Playwright + visual-baseline JSON wire boundary
    internal static async Task<VisualComparisonReport> CompareAsync(
        IPage page,
        VisualBaselineEntry baseline,
        byte[] actualPng,
        string evidenceDirectory,
        string evidencePrefix = "visual")
    {
        var root = FindRepositoryRoot();
        var baselinePath = Path.Combine(root, "tests", "MostaqlK.E2E", "VisualBaselines", baseline.Image.Replace('/', Path.DirectorySeparatorChar));
        var baselinePng = await File.ReadAllBytesAsync(baselinePath).ConfigureAwait(false);
        var baselineSize = ReadPngSize(baselinePng);
        var actualSize = ReadPngSize(actualPng);
        if (baselineSize != baseline.ImageSize)
        {
            throw new InvalidDataException($"Baseline PNG dimensions do not match the manifest: {baselinePath}");
        }

        if (baselineSize.Width != baseline.Viewport.Width)
        {
            throw new InvalidDataException(
                $"Baseline {baseline.Image} is {baselineSize.Width}px wide but its viewport is {baseline.Viewport.Width}px; " +
                "it is not a viewport render, so comparing it would crop or stretch one side silently. Recapture it.");
        }

        if (actualSize.Width < baseline.Viewport.Width || actualSize.Height < baseline.Viewport.Height)
        {
            throw new InvalidDataException(
                $"Actual screenshot is smaller than the fixed viewport for {baseline.Route}/{baseline.Breakpoint}: {actualSize.Width}x{actualSize.Height}.");
        }

        var metricsJson = await page.EvaluateAsync<JsonElement>(
            ComparePixelsScript,
            new
            {
                baselineDataUrl = "data:image/png;base64," + Convert.ToBase64String(baselinePng),
                actualDataUrl = "data:image/png;base64," + Convert.ToBase64String(actualPng),
                viewportWidth = baseline.Viewport.Width,
                viewportHeight = baseline.Viewport.Height,
            }).ConfigureAwait(false);
        var metrics = metricsJson.Deserialize<PixelMetrics>(JsonOptions)
            ?? throw new InvalidDataException("Visual pixel comparison returned no metrics.");
        var actualStructure = await ReadDomStructureAsync(page).ConfigureAwait(false);
        var structural = ScoreStructure(baseline, actualStructure, out var maximumGeometryDrift);

        var failures = new List<string>();
        // A one-colour difference image means either "nothing changed" (the desired result) or "the diff
        // was never computed" (the indexing bug that made every heatmap transparent). Only the second is
        // a defect, so the guard keys off the pixels the comparison itself reports as changed.
        if (metrics.HeatmapDistinctColors < 2 && metrics.ChangedPixelRatio > 0)
        {
            failures.Add($"heatmap carried {metrics.HeatmapDistinctColors} color(s) while {metrics.ChangedPixelRatio:P2} of pixels changed: the difference image is not evidence");
        }
        if (metrics.PixelSimilarity < baseline.Thresholds.MinimumPixelSimilarity)
        {
            failures.Add($"pixel similarity {metrics.PixelSimilarity:F3} < {baseline.Thresholds.MinimumPixelSimilarity:F3}");
        }
        if (metrics.ColorSimilarity < baseline.Thresholds.MinimumColorSimilarity)
        {
            failures.Add($"color similarity {metrics.ColorSimilarity:F3} < {baseline.Thresholds.MinimumColorSimilarity:F3}");
        }
        if (metrics.EdgeSimilarity < baseline.Thresholds.MinimumEdgeSimilarity)
        {
            failures.Add($"edge similarity {metrics.EdgeSimilarity:F3} < {baseline.Thresholds.MinimumEdgeSimilarity:F3}");
        }
        if (metrics.MinimumRegionalPixelSimilarity < baseline.Thresholds.MinimumRegionalPixelSimilarity)
        {
            failures.Add($"minimum regional pixel similarity {metrics.MinimumRegionalPixelSimilarity:F3} < {baseline.Thresholds.MinimumRegionalPixelSimilarity:F3}");
        }
        if (structural < baseline.Thresholds.MinimumStructuralSimilarity)
        {
            failures.Add($"structural similarity {structural:F3} < {baseline.Thresholds.MinimumStructuralSimilarity:F3}");
        }
        if (baseline.EnforceGeometryDrift && maximumGeometryDrift > baseline.Thresholds.MaximumGeometryDrift)
        {
            failures.Add($"geometry drift {maximumGeometryDrift:F3} > {baseline.Thresholds.MaximumGeometryDrift:F3}");
        }

        var heatmap = Path.Combine(evidenceDirectory, $"{evidencePrefix}-diff-{baseline.Route}-{baseline.Breakpoint}.png");
        await File.WriteAllBytesAsync(heatmap, Convert.FromBase64String(metrics.HeatmapPng.Split(',', 2)[1])).ConfigureAwait(false);
        var report = new VisualComparisonReport(
            baseline.Route,
            baseline.Breakpoint,
            failures.Count == 0,
            metrics.PixelSimilarity,
            metrics.ColorSimilarity,
            metrics.EdgeSimilarity,
            structural,
            metrics.MinimumRegionalPixelSimilarity,
            maximumGeometryDrift,
            failures,
            baseline.Thresholds);
        var reportPath = Path.Combine(evidenceDirectory, $"{evidencePrefix}-{baseline.Route}-{baseline.Breakpoint}.json");
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, JsonOptions)).ConfigureAwait(false);
        return report;
    }

    // boundary: Playwright + visual-baseline JSON wire boundary
    internal static async Task<VisualBaselineEntry> CaptureApprovedAsync(
        IPage page,
        string route,
        string breakpoint,
        byte[] actualPng)
    {
        var root = FindRepositoryRoot();
        var directory = Path.Combine(root, "tests", "MostaqlK.E2E", "VisualBaselines", "approved");
        Directory.CreateDirectory(directory);
        var relativeImage = $"approved/{route}-{breakpoint}.png";
        await File.WriteAllBytesAsync(Path.Combine(directory, $"{route}-{breakpoint}.png"), actualPng).ConfigureAwait(false);
        var viewportSize = page.ViewportSize ?? throw new InvalidOperationException("Visual capture requires an explicit viewport.");
        var viewport = new ViewportSize { Width = viewportSize.Width, Height = viewportSize.Height };
        var actual = await ReadDomStructureAsync(page).ConfigureAwait(false);
        var structure = new VisualStructure(
            actual.NavigationItems,
            actual.MetricCards,
            actual.ChartPanels,
            actual.Tables,
            actual.Zones,
            actual.ChartIds,
            actual.Rail,
            actual.Topbar,
            actual.Surface,
            actual.Title,
            actual.ScrollWidth,
            actual.ClientWidth);
        var thresholds = new VisualThresholds(0.97, 0.95, 0.95, 0.90, 0.80, 0.03);
        return new VisualBaselineEntry(route, breakpoint, viewport, 1, relativeImage, ReadPngSize(actualPng), structure, thresholds, true);
    }

    internal static void WriteApprovedManifest(IReadOnlyList<VisualBaselineEntry> entries)
    {
        var root = FindRepositoryRoot();
        var source = "tests/Fixtures/populated-dashboard.json";
        var sourceHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, source)))).ToLowerInvariant();
        var manifest = new VisualBaselineManifest(
            1,
            source,
            sourceHash,
            DateTimeOffset.UtcNow.ToString("O"),
            "approved-implementation",
            true,
            "Compare the fixed desktop/mobile viewport crop at DPR 1; ignore full-page height differences below the fold.",
            "Approved implementation regression baselines. The mockup images and manifest remain the visual-design reference; dynamic filters, tables, and fixture text are not expected to match static mockup geometry exactly.",
            entries);
        var path = Path.Combine(root, "tests", "MostaqlK.E2E", "VisualBaselines", "approved-manifest.json");
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, JsonOptions));
    }

    // boundary: PNG byte parsing boundary
    internal static PngSize ReadPngSize(byte[] bytes)
    {
        if (bytes.Length < 24 || !string.Equals(Encoding.ASCII.GetString(bytes, 1, 3), "PNG", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Visual evidence is not a PNG.");
        }

        return new PngSize(
            checked((int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4))),
            checked((int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20, 4))));
    }

    private static async Task<DomStructure> ReadDomStructureAsync(IPage page)
    {
        var json = await page.EvaluateAsync<JsonElement>(
            """
            () => {
              const rect = (selector) => {
                const element = document.querySelector(selector);
                if (!element) return null;
                const r = element.getBoundingClientRect();
                return { x: r.x, y: r.y, width: r.width, height: r.height };
              };
              return {
                navigationItems: document.querySelectorAll('.sidebar-rail .nav-link, .sidebar-rail .nav-btn').length,
                metricCards: document.querySelectorAll('.metric-card').length,
                chartPanels: document.querySelectorAll('.chart-panel').length,
                tables: document.querySelectorAll('.table-zone').length,
                settingsCards: document.querySelectorAll('.settings-card').length,
                zones: document.querySelectorAll('.chart-panel, .table-zone, .metric-grid, .insights-zone').length,
                chartIds: Array.from(document.querySelectorAll('.chart-panel h3[id]')).map(element => element.id.replace(/-title$/, '')),
                rail: rect('.sidebar-rail'),
                topbar: rect('.topbar'),
                surface: rect('.page-surface'),
                title: rect('.page-title, .page-heading h1'),
                scrollWidth: document.documentElement.scrollWidth,
                clientWidth: document.documentElement.clientWidth,
              };
            }
            """).ConfigureAwait(false);
        return json.Deserialize<DomStructure>(JsonOptions)
            ?? throw new InvalidDataException("Visual DOM structure comparison returned no metrics.");
    }

    private static double ScoreStructure(VisualBaselineEntry baseline, DomStructure actual, out double maximumGeometryDrift)
    {
        var expected = baseline.Structure;
        var navigation = ScoreCount(expected.NavigationItems, actual.NavigationItems);
        var charts = ScoreCount(expected.ChartSurfaces, actual.ChartPanels);
        var tables = expected.Tables > 0
            ? actual.Tables > 0 || (string.Equals(baseline.Route, "settings", StringComparison.Ordinal) && actual.SettingsCards >= 4) ? 1 : 0
            : 1;
        var cards = expected.MetricCards == 0 || string.Equals(baseline.Route, "settings"
, StringComparison.Ordinal) ? 1
            : actual.MetricCards > 0 ? 1 : 0;
        var geometry = ScoreGeometry(expected, actual, baseline.Viewport, out maximumGeometryDrift);
        var overflow = actual.ScrollWidth <= actual.ClientWidth + 1 ? 1 : 0;
        return Math.Round(0.20 * navigation + 0.30 * charts + 0.10 * tables + 0.05 * cards + 0.30 * geometry + 0.05 * overflow, 4);
    }

    private static double ScoreCount(int expected, int actual)
    {
        if (expected == actual)
        {
            return 1;
        }

        return expected == 0 ? actual == 0 ? 1 : 0 : Math.Max(0, 1 - Math.Abs(expected - actual) / (double)Math.Max(expected, actual));
    }

    private static double ScoreGeometry(VisualStructure expected, DomStructure actual, ViewportSize viewport, out double maximumDrift)
    {
        var pairs = new[]
        {
            (Expected: expected.Rail, Actual: actual.Rail, CompareWidth: true),
            (Expected: expected.Topbar, Actual: actual.Topbar, CompareWidth: true),
            (Expected: expected.Surface, Actual: actual.Surface, CompareWidth: true),
            (Expected: expected.Title, Actual: actual.Title, CompareWidth: false),
        };
        double total = 0;
        var count = 0;
        maximumDrift = 0;
        foreach (var (left, right, compareWidth) in pairs)
        {
            if (left is null || right is null)
            {
                continue;
            }

            var dimensions = new List<double>
            {
                Math.Abs(left.X - right.X) / Math.Max(1, viewport.Width),
                Math.Abs(left.Y - right.Y) / Math.Max(1, viewport.Height),
                Math.Abs(Math.Min(left.Height, viewport.Height) - Math.Min(right.Height, viewport.Height)) / Math.Max(1, viewport.Height),
            };
            if (compareWidth)
            {
                dimensions.Add(Math.Abs(left.Width - right.Width) / Math.Max(1, viewport.Width));
            }
            var drift = dimensions.Max();
            maximumDrift = Math.Max(maximumDrift, drift);
            total += Math.Max(0, 1 - drift / 0.20);
            count++;
        }

        return count == 0 ? 0 : total / count;
    }

    private static string FindRepositoryRoot()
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

        throw new DirectoryNotFoundException("Could not locate the MostaqlK repository root for visual baselines.");
    }

    private const string ComparePixelsScript =
        """
        async ({ baselineDataUrl, actualDataUrl, viewportWidth, viewportHeight }) => {
          const load = (src) => new Promise((resolve, reject) => {
            const image = new Image();
            image.onload = () => resolve(image);
            image.onerror = () => reject(new Error('Could not decode visual evidence PNG.'));
            image.src = src;
          });
          const [baseline, actual] = await Promise.all([load(baselineDataUrl), load(actualDataUrl)]);
          const width = 180;
          const height = Math.max(64, Math.round(width * viewportHeight / viewportWidth));
          const draw = (image) => {
            const canvas = document.createElement('canvas');
            canvas.width = width;
            canvas.height = height;
            const context = canvas.getContext('2d', { willReadFrequently: true });
            context.drawImage(image, 0, 0, viewportWidth, viewportHeight, 0, 0, width, height);
            return context.getImageData(0, 0, width, height).data;
          };
          const left = draw(baseline);
          const right = draw(actual);
          const gray = (data, index) => 0.2126 * data[index] + 0.7152 * data[index + 1] + 0.0722 * data[index + 2];
          const histogramLeft = new Array(64).fill(0);
          const histogramRight = new Array(64).fill(0);
          let difference = 0;
          let changed = 0;
          for (let index = 0; index < left.length; index += 4) {
            const delta = (Math.abs(left[index] - right[index]) + Math.abs(left[index + 1] - right[index + 1]) + Math.abs(left[index + 2] - right[index + 2])) / 3;
            difference += delta;
            if (delta > 24) changed++;
            histogramLeft[((left[index] >> 6) * 16) + ((left[index + 1] >> 6) * 4) + (left[index + 2] >> 6)]++;
            histogramRight[((right[index] >> 6) * 16) + ((right[index + 1] >> 6) * 4) + (right[index + 2] >> 6)]++;
          }
          const edge = (data) => {
            const output = new Float32Array(width * height);
            for (let row = 1; row < height - 1; row++) {
              for (let column = 1; column < width - 1; column++) {
                const index = row * width + column;
                const gx = -gray(data, ((row - 1) * width + column - 1) * 4)
                  - 2 * gray(data, ((row - 1) * width + column) * 4)
                  - gray(data, ((row - 1) * width + column + 1) * 4)
                  + gray(data, ((row + 1) * width + column - 1) * 4)
                  + 2 * gray(data, ((row + 1) * width + column) * 4)
                  + gray(data, ((row + 1) * width + column + 1) * 4);
                const gy = -gray(data, ((row - 1) * width + column - 1) * 4)
                  - 2 * gray(data, (row * width + column - 1) * 4)
                  - gray(data, ((row + 1) * width + column - 1) * 4)
                  + gray(data, ((row - 1) * width + column + 1) * 4)
                  + 2 * gray(data, (row * width + column + 1) * 4)
                  + gray(data, ((row + 1) * width + column + 1) * 4);
                output[index] = Math.hypot(gx, gy);
              }
            }
            return output;
          };
          const edgeLeft = edge(left);
          const edgeRight = edge(right);
          let dot = 0;
          let magnitudeLeft = 0;
          let magnitudeRight = 0;
          for (let index = 0; index < edgeLeft.length; index++) {
            dot += edgeLeft[index] * edgeRight[index];
            magnitudeLeft += edgeLeft[index] * edgeLeft[index];
            magnitudeRight += edgeRight[index] * edgeRight[index];
          }
          let histogramIntersection = 0;
          for (let index = 0; index < 64; index++) histogramIntersection += Math.min(histogramLeft[index], histogramRight[index]);
          const regions = [];
          const heatCanvas = document.createElement('canvas');
          heatCanvas.width = width;
          heatCanvas.height = height;
          const heatContext = heatCanvas.getContext('2d');
          const heat = heatContext.createImageData(width, height);
          for (let regionY = 0; regionY < 4; regionY++) {
            for (let regionX = 0; regionX < 4; regionX++) {
              let regionDifference = 0;
              let regionCount = 0;
              for (let y = Math.floor(regionY * height / 4); y < Math.floor((regionY + 1) * height / 4); y++) {
                for (let x = Math.floor(regionX * width / 4); x < Math.floor((regionX + 1) * width / 4); x++) {
                  const index = (y * width + x) * 4;
                  const delta = (Math.abs(left[index] - right[index]) + Math.abs(left[index + 1] - right[index + 1]) + Math.abs(left[index + 2] - right[index + 2])) / 3;
                  regionDifference += delta;
                  regionCount++;
                  heat.data[index] = Math.min(255, delta * 4);
                  heat.data[index + 1] = Math.min(255, delta);
                  heat.data[index + 2] = 0;
                  heat.data[index + 3] = 255;
                }
              }
              regions.push(1 - regionDifference / Math.max(1, regionCount) / 255);
            }
          }
          heatContext.putImageData(heat, 0, 0);
          // A heatmap that is one flat color means the diff was never written, which is how an
          // indexing bug hid every real difference for a whole gate cycle.
          const heatDistinct = new Set(heat.data.filter((_, index) => index % 4 === 0)).size;
          return {
            pixelSimilarity: 1 - difference / (width * height) / 255,
            colorSimilarity: histogramIntersection / (width * height),
            edgeSimilarity: magnitudeLeft === 0 && magnitudeRight === 0 ? 1 : dot / Math.sqrt(magnitudeLeft * magnitudeRight),
            changedPixelRatio: changed / (width * height),
            minimumRegionalPixelSimilarity: Math.min(...regions),
            regionalPixelSimilarity: regions,
            heatmapDistinctColors: heatDistinct,
            heatmapPng: heatCanvas.toDataURL('image/png'),
          };
        }
        """;
}
