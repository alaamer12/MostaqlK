using System.Text.Json;
using System.Text.RegularExpressions;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Sources.Nafezly.Parsing;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

// Nafezly stress harness — see StressTest.csproj header for usage. Modes:
//   fixtures (default): parse every fixture page offline; safe anywhere.
//   live: paced fetch from the real site — MUST be run from a residential network
//         (datacenter IPs get Cloudflare JS challenges; contract §11 precondition).

var JsonOpts = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
var opts = ParseArgs(args);
var repoRoot = FindRepoRoot();
var fixturesDir = Path.Combine(repoRoot, "tools/ParserTests/Fixtures/nafezly");
var outDir = opts.Out ?? Path.Combine(repoRoot, "tools/StressTest/out");
Directory.CreateDirectory(outDir);

var tierHist = new Dictionary<string, int>();
var anomalies = new List<string>();
var dump = new List<object>();
int listingRows = 0, detailsParsed = 0, failures = 0;

var states = new HashSet<string> { "مفتوح", "تحت التنفيذ", "مكتمل", "مغلق" };
var budgetRx = new Regex(@"^[\d.,]+\s*[-–]\s*[\d.,]+\s*\$?");

void ConsumeDetail(long id, string html, string pageName)
{
    var d = NafezlyDetailParser.Parse(SiteProjectId.From(PlainLong.From(id)), PlainString.From(html));
    detailsParsed++;
    var prov = d.FieldProvenance;
    foreach (var kv in prov)
    {
        var sourceKey = kv.Value.Source.ToWire().Value;
        tierHist[sourceKey] = tierHist.GetValueOrDefault(sourceKey) + 1;
    }
    dump.Add(new
    {
        page = pageName,
        kind = "detail",
        id = d.ProjectId.Primitive.Value,
        title = d.Title.Primitive.Value,
        status = d.ProjectStatus?.Primitive.Value,
        budget = d.Budget?.Primitive.Value,
        deliveryDays = d.DeliveryDays?.Primitive.Value,
        proposals = d.ProposalCount.Primitive.Value,
        proposalText = d.ProposalCountText.Value,
        publish = d.PublishTimeText.Value,
        skills = d.Skills,
        owner = d.Owner.Name.Value,
        executor = d.ExecutorName?.Primitive.Value,
        enrichment = d.EnrichmentStatus.ToString(),
        provenance = prov.ToDictionary(p => p.Key.ToString(), p => new { Source = p.Value.Source.ToWire().Value, Confidence = p.Value.Confidence.Value, Value = p.Value.Value?.Value }),
    });
    if (d.ProjectStatus is { } status && !states.Contains(status.Primitive.Value))
        anomalies.Add($"{pageName}: state outside vocabulary: '{status.Primitive.Value}'");
    if (d.Budget is { } budget && !budgetRx.IsMatch(budget.Primitive.Value.Trim()))
        anomalies.Add($"{pageName}: budget shape unusual: '{budget.Primitive.Value}'");
    foreach (var p in prov.Where(p => p.Value.Source == ExtractionPath.Inference && p.Value.Confidence.Value < 0.5))
        anomalies.Add($"{pageName}: low-confidence inference on core field {p.Key}@{p.Value.Confidence.Value:F2}");
    if (d.EnrichmentStatus == EnrichmentStatus.Failed)
        anomalies.Add($"{pageName}: EnrichmentStatus.Failed");
}

void ConsumeListing(string html, string pageName)
{
    var rows = NafezlyListingParser.Parse(PlainString.From(html));
    listingRows += rows.Count;
    foreach (var s in rows)
    {
        dump.Add(new
        {
            page = pageName,
            kind = "listing",
            id = s.ProjectId.Primitive.Value,
            title = s.Title.Primitive.Value,
            state = s.ProjectStatus?.Primitive.Value,
            budget = s.Budget?.Primitive.Value,
            proposals = s.ProposalCount.Primitive.Value,
            proposalText = s.ProposalCountText.Value,
            time = s.PublishTimeText.Value,
            url = s.Url.Primitive.Value,
        });
        if (s.ProjectId.Primitive.Value <= 0) anomalies.Add($"{pageName}: non-positive id in '{Trunc(s.Title.Primitive.Value)}'");
        if (s.ProjectStatus is { } sStatus && !states.Contains(sStatus.Primitive.Value))
            anomalies.Add($"{pageName}: listing state outside vocabulary: '{sStatus.Primitive.Value}'");
        if (s.ProposalCount.Primitive.Value == 0 && !string.IsNullOrEmpty(s.ProposalCountText.Value) && s.ProposalCountText.Value.Any(char.IsDigit) && !s.ProposalCountText.Value.Contains('0'))
            anomalies.Add($"{pageName}: proposal text/number mismatch '{s.ProposalCountText.Value}'");
    }
    var (prev, next) = NafezlyListingParser.ParsePagination(PlainString.From(html));
    if (next is { } nextUrl && nextUrl.Primitive.Value.Contains("&amp;", StringComparison.Ordinal))
        anomalies.Add($"{pageName}: pagination href still entity-encoded: {Trunc(nextUrl.Primitive.Value)}");
}

if (opts.Mode == "fixtures")
{
    foreach (var f in Directory.GetFiles(fixturesDir, "detail-*.html").Order())
    {
        var id = Path.GetFileName(f) switch
        {
            "detail-open.html" => 56540L,
            "detail-in-progress.html" => 56515L,
            "detail-extra.html" => 56573L,
            _ => long.TryParse(Regex.Match(Path.GetFileName(f), @"(\d+)").Groups[1].Value, out var p) ? p : 0L,
        };
        if (id == 0) continue;
        try { ConsumeDetail(id, File.ReadAllText(f), Path.GetFileName(f)); }
        catch (Exception ex) { failures++; anomalies.Add($"{f}: parse threw {ex.GetType().Name}"); }
    }
    foreach (var f in Directory.GetFiles(fixturesDir, "listing-*.html").Order())
    {
        try { ConsumeListing(File.ReadAllText(f), Path.GetFileName(f)); }
        catch (Exception ex) { failures++; anomalies.Add($"{f}: parse threw {ex.GetType().Name}"); }
    }
}
else
{
    var rnd = new Random(opts.Seed ?? Environment.TickCount);
    using var http = new HttpClient();
    var d = NafezlySource.Instance;
    http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", d.UserAgent.Value);
    http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", d.AcceptHeader.Value);
    http.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", d.AcceptLanguageHeader.Value);
    http.Timeout = TimeSpan.FromSeconds(30);

    var pages = PickPages(rnd, opts);
    var seenIds = new List<long>();
    foreach (var pg in pages)
    {
        var url = d.BuildListingUrl(QueryString.From(PlainString.From($"page={pg}"))).Primitive.Value;
        var (html, name) = await FetchAsync(http, url, $"live-page{pg}");
        if (html is null) { failures++; if (failures == pages.Count) { ReportBlocked(); return 3; } continue; }
        try { ConsumeListing(html, name); }
        catch (Exception ex) { failures++; anomalies.Add($"{name}: parse threw {ex.GetType().Name}"); }
        await Task.Delay(TimeSpan.FromSeconds(opts.Pace));
    }

    // detail sampling from freshly parsed listing rows
    var ids = dump.Where(x => (string)x.GetType().GetProperty("kind")!.GetValue(x)! == "listing"
        && (long)x.GetType().GetProperty("id")!.GetValue(x)! > 0)
        .Select(x => (long)x.GetType().GetProperty("id")!.GetValue(x)!).Distinct().ToList();
    foreach (var id in ids.OrderBy(_ => rnd.Next()).Take(opts.Details))
    {
        var (html, name) = await FetchAsync(http, d.BuildProjectUrl(SiteProjectId.From(PlainLong.From(id))).Primitive.Value, $"live-detail{id}");
        if (html is null) { failures++; continue; }
        try { ConsumeDetail(id, html, name); }
        catch (Exception ex) { failures++; anomalies.Add($"{name}: parse threw {ex.GetType().Name}"); }
        await Task.Delay(TimeSpan.FromSeconds(opts.Pace));
    }
}

var stats = new
{
    mode = opts.Mode,
    detailPages = detailsParsed,
    listingRows,
    tierHistogram = tierHist.OrderByDescending(t => t.Value).ToDictionary(t => t.Key, t => t.Value),
    inferenceShare = tierHist.Values.Sum() == 0 ? 0 : (double)tierHist.GetValueOrDefault("inference", 0) / tierHist.Values.Sum(),
    failures,
    anomalies,
};
File.WriteAllText(Path.Combine(outDir, "dump.json"), JsonSerializer.Serialize(dump, JsonOpts));
File.WriteAllText(Path.Combine(outDir, "stats.json"), JsonSerializer.Serialize(stats, JsonOpts));
Console.WriteLine($"mode={opts.Mode} details={detailsParsed} listingRows={listingRows} failures={failures}");
Console.WriteLine("tiers: " + string.Join(" ", stats.tierHistogram.Select(t => $"{t.Key}={t.Value}")));
Console.WriteLine($"inferenceShare={stats.inferenceShare:P1} anomalies={anomalies.Count}");
foreach (var a in anomalies.Take(30)) Console.WriteLine("  ! " + a);
Console.WriteLine($"output: {outDir}");
return 0;

static string Trunc(string s) => s.Length <= 40 ? s : s[..40];

static void ReportBlocked()
{
    Console.WriteLine("LIVE BLOCKED: every request was refused (Cloudflare). This is expected from datacenter IPs.");
    Console.WriteLine("Run `--mode live` from a residential network (owner paced pass, contract §11).");
}

static async Task<(string? html, string name)> FetchAsync(HttpClient http, string url, string name)
{
    try
    {
        var resp = await http.GetAsync(url);
        if ((int)resp.StatusCode == 429)
        {
            var ra = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(30);
            await Task.Delay(ra);
            resp = await http.GetAsync(url);
        }
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync();
            if (body.Contains("Just a moment")) { Console.WriteLine($"{name}: 403 challenge"); return (null, name); }
            Console.WriteLine($"{name}: HTTP {(int)resp.StatusCode}");
            return (null, name);
        }
        return (await resp.Content.ReadAsStringAsync(), name);
    }
    catch (Exception ex) { Console.WriteLine($"{name}: {ex.GetType().Name}"); return (null, name); }
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MostaqlK.csproj"))) dir = dir.Parent;
    return dir!.FullName;
}

static List<int> PickPages(Random rnd, Opts o)
{
    var (lo, hi) = o.Random is { } r ? (r.Min, r.Max) : (1, 100);
    return Enumerable.Range(Math.Max(1, lo), Math.Max(1, hi - Math.Max(1, lo) + 1))
        .OrderBy(_ => rnd.Next()).Take(o.Pages).Order().ToList();
}

static Opts ParseArgs(string[] args)
{
    var o = new Opts { Mode = "fixtures", Pages = 10, Details = 5, Pace = 8 };
    for (var i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--mode": o.Mode = args[++i]; break;
            case "--pages": o.Pages = int.Parse(args[++i]); break;
            case "--details": o.Details = int.Parse(args[++i]); break;
            case "--pace": o.Pace = int.Parse(args[++i]); break;
            case "--seed": o.Seed = int.Parse(args[++i]); break;
            case "--out": o.Out = Path.GetFullPath(args[++i]); break;
            case "--random":
                var parts = args[++i].Split(',');
                o.Random = (int.Parse(parts[0]), int.Parse(parts[1]));
                break;
            case "--help":
            case "-h":
                Console.WriteLine("dotnet run --project tools/StressTest -- [--mode fixtures|live] [--pages N] [--random lo,hi] [--details N] [--pace SEC] [--seed N] [--out DIR]");
                Environment.Exit(0);
                break;
        }
    }
    return o;
}

internal record Opts
{
    public string Mode { get; set; } = "fixtures";
    public int Pages { get; set; }
    public int Details { get; set; }
    public int Pace { get; set; }
    public int? Seed { get; set; }
    public string? Out { get; set; }
    public (int Min, int Max)? Random { get; set; }
}
