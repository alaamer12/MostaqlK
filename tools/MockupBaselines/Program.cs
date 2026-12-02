using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;

namespace MockupBaselines;

/// <summary>
/// Re-captures the Admin mockup visual baselines at the exact viewports the parity gate compares
/// against, and refreshes each manifest entry's image size and DOM structure from the same render.
///
/// WHY THIS EXISTS. The gate reads a baseline PNG and a declared viewport as the same frame
/// (VisualParity.CompareAsync now refuses a width mismatch). Nine of the twenty-two mockup PNGs were
/// full-page renders, so the comparison was silently cropping a desktop-layout image into a mobile
/// fold and reporting the result as a design difference. Regenerating them here, from the mockup the
/// design contract names as its source, is the only way to know what the reference actually shows.
///
/// Usage: dotnet run --project tools/MockupBaselines [-- routes...] [-- breakpoints...]
/// </summary>
internal static class Program
{
    private static readonly string[] Routes =
    [
        "overview", "lifecycle", "economics", "skills", "clients", "freelancers",
        "timing", "content", "scoring", "telemetry", "settings",
    ];

    private static readonly Dictionary<string, (int Width, int Height)> Viewports = new()
    {
        ["desktop"] = (1440, 1000),
        ["mobile"] = (390, 844),
    };

    // The mockup's markup is not the app's markup: it names its chart containers by id
    // (`chart-lc-survival`, the same ids the app's chart catalog adopted), wraps tables in
    // `.calm-table`, and has no metric-card or chart-panel class at all. This script translates the
    // mockup DOM into the vocabulary VisualParity scores, so a zero here means the mockup genuinely
    // has no such block — not that a selector was mistyped. Keep it in step with
    // VisualParity.ReadDomStructureAsync for the shared names (rail, topbar, surface, title).
    private const string StructureScript = """
        () => {
          const rect = (selector) => {
            const element = document.querySelector(selector);
            if (!element) return null;
            const r = element.getBoundingClientRect();
            return { x: r.x, y: r.y, width: r.width, height: r.height };
          };
          const charts = Array.from(document.querySelectorAll('[id^="chart-"]'));
          const tables = document.querySelectorAll('.calm-table').length;
          return {
            navigationItems: document.querySelectorAll('.nav-item').length,
            metricCards: document.querySelectorAll('.metric-card').length,
            chartPanels: charts.length,
            tables: tables,
            settingsCards: 0,
            zones: charts.length + tables,
            chartIds: charts.map(element => element.id),
            rail: rect('.sidebar-rail'),
            topbar: rect('.topbar'),
            surface: rect('.page-surface'),
            title: rect('.page-title'),
            scrollWidth: document.documentElement.scrollWidth,
            clientWidth: document.documentElement.clientWidth,
          };
        }
        """;

    private static async Task<int> Main(string[] args)
    {
        var routes = ParseOption(args, "--routes") ?? Routes;
        var breakpoints = ParseOption(args, "--breakpoints") ?? Viewports.Keys.ToArray();

        var root = FindRepositoryRoot();
        var mockup = Path.Combine(root, "docs", "requirements", "mostaql-scraper",
            "mostaqlk_admin_production_dashboard_mockup-v2.html");
        var baselineDirectory = Path.Combine(root, "tests", "MostaqlK.E2E", "VisualBaselines");
        var manifestPath = Path.Combine(baselineDirectory, "manifest.json");
        if (!File.Exists(mockup))
        {
            Console.Error.WriteLine($"Mockup not found: {mockup}");
            return 1;
        }

        var manifest = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))
            ?? throw new InvalidOperationException($"Manifest is empty: {manifestPath}");
        var entries = manifest["entries"]?.AsArray() ?? throw new InvalidOperationException("Manifest has no entries.");

        var url = new Uri(mockup).AbsoluteUri;
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            // The Playwright-managed browser download is unavailable here; the gate drives system
            // Chrome, so the reference must be rasterized by the same engine.
            Channel = "chrome",
        });

        var captured = 0;
        foreach (var route in routes)
        {
            foreach (var breakpoint in breakpoints)
            {
                var (width, height) = Viewports[breakpoint];
                var page = await browser.NewPageAsync(new BrowserNewPageOptions
                {
                    ViewportSize = new ViewportSize { Width = width, Height = height },
                    DeviceScaleFactor = 1,
                });
                await page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce });
                await page.GotoAsync($"{url}#/admin/{route}", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle });
                await page.WaitForTimeoutAsync(1_200);

                var image = Path.Combine(baselineDirectory, "mockup", $"{route}-{breakpoint}.png");
                Directory.CreateDirectory(Path.GetDirectoryName(image)!);
                var png = await page.ScreenshotAsync(new PageScreenshotOptions
                {
                    Path = image,
                    FullPage = false,
                    Animations = ScreenshotAnimations.Disabled,
                });
                var structure = await page.EvaluateAsync<JsonElement>(StructureScript);
                await page.CloseAsync();

                var (imageWidth, imageHeight) = ReadPngSize(png);
                if (imageWidth != width)
                {
                    Console.Error.WriteLine($"{route}/{breakpoint}: captured {imageWidth}px wide, expected {width}px.");
                    return 1;
                }

                var entry = entries.Single(node => node!["route"]!.GetValue<string>() == route
                        && node!["breakpoint"]!.GetValue<string>() == breakpoint)
                    ?? throw new InvalidOperationException($"No manifest entry for {route}/{breakpoint}.");
                entry["imageSize"] = new JsonObject { ["width"] = imageWidth, ["height"] = imageHeight };
                entry["viewport"] = new JsonObject { ["width"] = width, ["height"] = height };
                entry["deviceScaleFactor"] = 1;
                entry["structure"] = new JsonObject
                {
                    ["navigationItems"] = structure.GetProperty("navigationItems").GetInt32(),
                    ["metricCards"] = structure.GetProperty("metricCards").GetInt32(),
                    ["chartSurfaces"] = structure.GetProperty("chartPanels").GetInt32(),
                    ["tables"] = structure.GetProperty("tables").GetInt32(),
                    ["zones"] = structure.GetProperty("zones").GetInt32(),
                    ["chartIds"] = JsonNode.Parse(structure.GetProperty("chartIds").GetRawText()),
                    ["rail"] = JsonNode.Parse(structure.GetProperty("rail").GetRawText()),
                    ["topbar"] = JsonNode.Parse(structure.GetProperty("topbar").GetRawText()),
                    ["surface"] = JsonNode.Parse(structure.GetProperty("surface").GetRawText()),
                    ["title"] = JsonNode.Parse(structure.GetProperty("title").GetRawText()),
                    ["scrollWidth"] = structure.GetProperty("scrollWidth").GetInt32(),
                    ["clientWidth"] = structure.GetProperty("clientWidth").GetInt32(),
                };
                captured++;
                Console.WriteLine($"{route}/{breakpoint}: {imageWidth}x{imageHeight} " +
                    $"charts={structure.GetProperty("chartPanels").GetInt32()} " +
                    $"cards={structure.GetProperty("metricCards").GetInt32()}");
            }
        }

        manifest["capturedAt"] = DateTimeOffset.UtcNow.ToString("O");
        manifest["captureState"] = "production";
        manifest["reducedMotion"] = true;
        manifest["normalization"] = "Compare the fixed desktop/mobile viewport crop at DPR 1; " +
            "ignore full-page height differences below the fold.";
        await File.WriteAllTextAsync(manifestPath,
            manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);
        Console.WriteLine($"Recaptured {captured} mockup baseline(s) into {baselineDirectory}.");
        return 0;
    }

    private static string[]? ParseOption(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        if (index < 0 || index + 1 >= args.Length)
        {
            return null;
        }

        return args.Skip(index + 1).TakeWhile(arg => !arg.StartsWith("--", StringComparison.Ordinal)).ToArray();
    }

    private static (int Width, int Height) ReadPngSize(byte[] bytes)
    {
        if (bytes.Length < 24 || bytes[1] != 'P' || bytes[2] != 'N' || bytes[3] != 'G')
        {
            throw new InvalidOperationException("Captured evidence is not a PNG.");
        }

        return ((int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4)),
            (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20, 4)));
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "MostaqlK.Web.slnx")))
        {
            current = current.Parent;
        }

        return current?.FullName ?? throw new InvalidOperationException("Could not locate the repository root.");
    }
}
