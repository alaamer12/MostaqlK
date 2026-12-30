// Versions resolve via repo Central Package Management (Directory.Packages.props):
// HtmlAgilityPack 1.12.4, Loxifi.CurlImpersonate 2.0.3 - identical to production.
#:package HtmlAgilityPack
#:package Loxifi.CurlImpersonate
#:property PublishAot=false

// MostaqlK live-probe engine (tools/live-probes).
//
// One shared file-based probe engine driven by a per-source JSON config written by the
// thin <source>-probe.ps1 wrappers. Two-stage contract:
//   Stage 1 (listing): fetch listing page, reject bot/challenge pages, discover every
//     project detail link, extract listing cards, pick the first live detail URL.
//   Stage 2 (detail):  fetch that detail page, harvest canonical fields (config XPath),
//     label/value attribute rows (config XPath), meta tags, JSON-LD, and every remaining
//     visible text block (unmappedTextBlocks audit) into a lossless field inventory.
//
// Outputs (all under the output dir, default scratch/live-probes/<source>/):
//   listing.html, listing.json, detail.html, detail.json, field-inventory.json, summary.txt
//
// Exit codes: 0 pass, 1 error, 2 anti-bot/challenge page, 3 no detail links discovered.
// Offline re-parse: config.offlineListingHtml / offlineDetailHtml point at saved captures.

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Loxifi.CurlImpersonate;

Console.OutputEncoding = Encoding.UTF8;

if (args.Length < 1)
{
    Console.Error.WriteLine("usage: ProbeEngine <config.json> [outDir]");
    return 1;
}

var configPath = args[0];
var cfg = JsonSerializer.Deserialize<ProbeConfig>(await File.ReadAllTextAsync(configPath), ProbeJson.Opts)
    ?? throw new InvalidOperationException("probe config deserialized to null");
// PowerShell emits "" for unbound [string] params - normalize to null.
static string? NE(string? s) => string.IsNullOrEmpty(s) ? null : s;
cfg.DetailUrlFallback = NE(cfg.DetailUrlFallback);
cfg.OfflineListingHtml = NE(cfg.OfflineListingHtml);
cfg.OfflineDetailHtml = NE(cfg.OfflineDetailHtml);
cfg.OfflineDetailUrl = NE(cfg.OfflineDetailUrl);
cfg.CardXPath = NE(cfg.CardXPath);
cfg.DetailLinkXPath = NE(cfg.DetailLinkXPath);
cfg.DetailApiUrlTemplate = NE(cfg.DetailApiUrlTemplate);
cfg.ListingKind = NE(cfg.ListingKind);
cfg.DetailLinkPatterns = (cfg.DetailLinkPatterns ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
var outDir = args.Length > 1
    ? args[1]
    : Path.Combine(FindRepoRoot(), "scratch", "live-probes", cfg.Source);
Directory.CreateDirectory(outDir);

var sw = System.Diagnostics.Stopwatch.StartNew();
var summary = new List<string> { $"source: {cfg.Source}", $"startedUtc: {DateTime.UtcNow:O}" };
var exitCode = 0;
string? detailUrl = null;

// One client per probe run: cookies/session state must survive listing -> detail
// (Upwork's WAF clearance depends on it). Redirects are validated manually against
// allowedHosts on every hop (fail-closed SSRF guard).
var useCffi = cfg.Transport.Equals("cffi", StringComparison.OrdinalIgnoreCase);
var allowedHosts = ComputeAllowedHosts(cfg);
var sharedHttp = useCffi ? null : CreateHttpClient();
var sharedCurl = useCffi
    ? new CurlClient(BrowserProfile.Chrome152) { AllowAutoRedirect = false, Timeout = TimeSpan.FromSeconds(30) }
    : null;

try
{
    // ---------- Stage 1: listing ----------
    var listing = await GetPageAsync(cfg.ListingUrl, cfg.OfflineListingHtml);
    WriteRaw(outDir, "listing.html", listing.Html);
    summary.Add($"listing.status: {(listing.Status?.ToString() ?? "offline")}");
    summary.Add($"listing.bytes: {listing.Html?.Length ?? 0}");
    summary.Add($"listing.latencyMs: {listing.ElapsedMs}");

    if (listing.BlockedReason is { } blocked)
    {
        summary.Add($"listing.blocked: {blocked}");
        exitCode = 2;
        throw new ProbeBlockedException(blocked);
    }

    List<string> detailLinks;
    List<CardCapture> listingCards;
    // Discovered links are attacker-influenced content: restrict fetches to the
    // listing host (plus explicitly allowed hosts) so a hostile page cannot turn
    // the probe into an arbitrary-URL fetcher.
    if (cfg.ListingKind == "sitemap")
    {
        detailLinks = DiscoverSitemapLinks(listing.Html!, cfg, allowedHosts);
        listingCards = [];
        summary.Add($"listing.kind: sitemap");
    }
    else
    {
        var listingDoc = Parse(listing.Html!);
        detailLinks = DiscoverDetailLinks(listingDoc, cfg, listing.FinalUrl, allowedHosts);
        listingCards = cfg.CardXPath is { } cardXp
            ? ExtractCards(listingDoc, cardXp)
            : new List<CardCapture>();
    }
    summary.Add($"listing.detailLinksFound: {detailLinks.Count}");
    summary.Add($"listing.cardsCaptured: {listingCards.Count}");

    if (detailLinks.Count == 0)
    {
        summary.Add("listing.result: NO_DETAIL_LINKS");
        exitCode = 3;
        // Still try to continue if an offline detail page was supplied.
        if (cfg.OfflineDetailHtml is null)
        {
            WriteOutputs(listingCards, detailLinks, null, null, null, cfg, outDir, summary, exitCode, sw);
            return exitCode;
        }
    }
    else
    {
        detailUrl = detailLinks[0];
        summary.Add($"listing.selectedDetail: {detailUrl}");
    }

    // ---------- Stage 2: detail ----------
    var detailTarget = cfg.OfflineDetailUrl ?? detailUrl ?? cfg.DetailUrlFallback;
    if (detailTarget is null && cfg.OfflineDetailHtml is null && cfg.DetailApiUrlTemplate is null)
    {
        summary.Add("detail.result: SKIPPED_NO_URL");
        WriteOutputs(listingCards, detailLinks, null, null, null, cfg, outDir, summary, exitCode, sw);
        return exitCode;
    }

    HarvestResult? harvest;
    PageResult? detail;
    string? apiRaw = null;
    if (cfg.DetailApiUrlTemplate is { } apiTemplate)
    {
        // JSON-API detail mode (e.g. elharefa): resolve {permalink} from the detail URL,
        // fetch the API document, flatten every leaf field losslessly.
        var permalink = ExtractPermalink(detailTarget ?? "", cfg);
        if (permalink.Length == 0)
        {
            summary.Add("detail.result: SKIPPED_EMPTY_PERMALINK");
            WriteOutputs(listingCards, detailLinks, detailTarget, null, null, cfg, outDir, summary, exitCode, sw);
            return exitCode;
        }
        var apiUrl = apiTemplate.Replace("{permalink}", Uri.EscapeDataString(permalink), StringComparison.Ordinal);
        summary.Add($"detail.apiUrl: {apiUrl}");
        var apiPage = await GetPageAsync(apiUrl, cfg.OfflineDetailHtml);
        apiRaw = apiPage.Html;
        File.WriteAllText(Path.Combine(outDir, "detail-api.json"), apiRaw ?? "", new UTF8Encoding(false));
        summary.Add($"detail.apiStatus: {(apiPage.Status?.ToString() ?? "offline")}");
        summary.Add($"detail.apiLatencyMs: {apiPage.ElapsedMs}");
        if (apiPage.BlockedReason is { } apiBlocked)
        {
            summary.Add($"detail.blocked: {apiBlocked}");
            exitCode = 2;
            WriteOutputs(listingCards, detailLinks, detailTarget, null, apiPage, cfg, outDir, summary, exitCode, sw);
            return exitCode;
        }
        harvest = FlattenJsonDetail(apiRaw ?? "", cfg);
        detail = apiPage;
    }
    else
    {
        detail = cfg.OfflineDetailHtml is not null
            ? await GetOfflineAsync(cfg.OfflineDetailHtml, detailTarget ?? cfg.ListingUrl)
            : await GetPageAsync(detailTarget!, null);
        WriteRaw(outDir, "detail.html", detail.Html);
        summary.Add($"detail.status: {(detail.Status?.ToString() ?? "offline")}");
        summary.Add($"detail.url: {detail.FinalUrl}");
        summary.Add($"detail.latencyMs: {detail.ElapsedMs}");

        if (detail.BlockedReason is { } dBlocked)
        {
            summary.Add($"detail.blocked: {dBlocked}");
            exitCode = 2;
            WriteOutputs(listingCards, detailLinks, detailTarget, null, detail, cfg, outDir, summary, exitCode, sw);
            return exitCode;
        }

        var detailDoc = Parse(detail.Html!);
        harvest = HarvestDetail(detailDoc, cfg);
    }
    summary.Add($"detail.canonicalFields: {harvest.Canonical.Count}");
    summary.Add($"detail.attributes: {harvest.Attributes.Count}");
    summary.Add($"detail.ownerAttributes: {harvest.OwnerAttributes.Count}");
    summary.Add($"detail.unmappedTextBlocks: {harvest.Unmapped.Count}");
    summary.Add($"detail.skills: {harvest.Skills.Count}");

    WriteOutputs(listingCards, detailLinks, detailTarget, harvest, detail, cfg, outDir, summary, exitCode, sw);
    return exitCode;
}
catch (ProbeBlockedException)
{
    WriteOutputs(null, null, detailUrl, null, null, cfg, outDir, summary, exitCode, sw);
    return exitCode;
}
catch (Exception e)
{
    summary.Add($"error: {e.GetType().Name}: {e.Message}");
    WriteOutputs(null, null, detailUrl, null, null, cfg, outDir, summary, 1, sw);
    return 1;
}
finally
{
    sharedHttp?.Dispose();
    sharedCurl?.Dispose();
}

// ============================== helpers ==============================


async Task<PageResult> GetPageAsync(string url, string? html)
{
    if (html is not null)
        return await GetOfflineAsync(html, url);

    var sw = System.Diagnostics.Stopwatch.StartNew();
    var result = useCffi
        ? await FetchCffiAsync(sharedCurl!, url, allowedHosts)
        : await FetchHttpAsync(sharedHttp!, url, allowedHosts);
    result.ElapsedMs = sw.ElapsedMilliseconds;
    return result;
}

static HttpClient CreateHttpClient()
{
    var handler = new HttpClientHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = System.Net.DecompressionMethods.All,
    };
    var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    var headers = client.DefaultRequestHeaders;
    headers.TryAddWithoutValidation("User-Agent",
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
    headers.TryAddWithoutValidation("Accept",
        "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
    headers.TryAddWithoutValidation("Accept-Language", "ar,en-US;q=0.9,en;q=0.8");
    return client;
}

static async Task<PageResult> FetchHttpAsync(HttpClient client, string url, HashSet<string> allowedHosts)
{
    var current = url;
    for (var hop = 0; hop <= 3; hop++)
    {
        if (!IsAllowedHost(current, allowedHosts))
            throw new InvalidOperationException($"Refusing redirect/fetch to disallowed host: {current}");

        using var response = await client.GetAsync(current);
        var status = (int)response.StatusCode;
        if (status is >= 300 and < 400 && response.Headers.Location is { } loc)
        {
            if (hop == 3)
                throw new InvalidOperationException("Redirect cap exceeded.");
            current = new Uri(new Uri(current), loc).ToString();
            continue;
        }

        var body = await ReadCappedAsync(response.Content, 8 * 1024 * 1024);
        return new PageResult
        {
            Html = body,
            FinalUrl = current,
            Status = status,
            BlockedReason = DetectBlock(status, body),
        };
    }

    throw new InvalidOperationException("Redirect cap exceeded.");
}

static async Task<PageResult> GetOfflineAsync(string path, string finalUrl)
{
    var html = await File.ReadAllTextAsync(path);
    return new PageResult { Html = html, FinalUrl = finalUrl, Status = null, ElapsedMs = 0 };
}

static async Task<PageResult> FetchCffiAsync(CurlClient client, string url, HashSet<string> allowedHosts)
{
    var current = url;
    for (var hop = 0; hop <= 3; hop++)
    {
        if (!IsAllowedHost(current, allowedHosts))
            throw new InvalidOperationException($"Refusing redirect/fetch to disallowed host: {current}");

        using var response = await client.GetAsync(current);
        var status = (int)response.StatusCode;
        if (status is >= 300 and < 400 && response.Headers.Location is { } loc)
        {
            if (hop == 3)
                throw new InvalidOperationException("Redirect cap exceeded.");
            current = new Uri(new Uri(current), loc).ToString();
            continue;
        }

        var bodyBytes = await ReadCappedBytesAsync(response.Content, 8 * 1024 * 1024);
        var body = Encoding.UTF8.GetString(bodyBytes);
        return new PageResult
        {
            Html = body,
            FinalUrl = current,
            Status = status,
            BlockedReason = DetectBlock(status, body),
        };
    }

    throw new InvalidOperationException("Redirect cap exceeded.");
}

static async Task<string> ReadCappedAsync(HttpContent content, int maxBytes)
{
    await using var stream = await content.ReadAsStreamAsync();
    using var ms = new MemoryStream();
    var buffer = new byte[81920];
    int read;
    while ((read = await stream.ReadAsync(buffer)) > 0)
    {
        if (ms.Length + read > maxBytes)
            throw new InvalidOperationException($"response exceeds {maxBytes} byte cap");
        await ms.WriteAsync(buffer.AsMemory(0, read));
    }
    return Encoding.UTF8.GetString(ms.ToArray());
}

static async Task<byte[]> ReadCappedBytesAsync(HttpContent content, int maxBytes)
{
    await using var stream = await content.ReadAsStreamAsync();
    using var ms = new MemoryStream();
    var buffer = new byte[81920];
    int read;
    while ((read = await stream.ReadAsync(buffer)) > 0)
    {
        if (ms.Length + read > maxBytes)
            throw new InvalidOperationException($"response exceeds {maxBytes} byte cap");
        await ms.WriteAsync(buffer.AsMemory(0, read));
    }
    return ms.ToArray();
}

static string? DetectBlock(int status, string html)
{
    if (status is 403 or 429 or 503) return $"http-{status}";
    // NOTE: resource/script names like "challenge-platform" or "awsWafCookie" appear inside
    // NORMAL pages (CDN script tags) - they are not block proof. Only content markers count.
    var probes = new[]
    {
        "__cf_chl", "cf-chl", "Just a moment...", "Attention Required! | Cloudflare",
        "px-captcha", "PerimeterX block", "datadome", "captcha-delivery",
        "incap_ses_", "Request blocked", "Access Denied",
        "verify you are human", "are you a robot",
    };
    foreach (var p in probes)
        if (html.Contains(p, StringComparison.OrdinalIgnoreCase)) return $"challenge:{p}";
    return null;
}

static HtmlDocument Parse(string html)
{
    var doc = new HtmlDocument();
    doc.LoadHtml(html);
    return doc;
}

static IEnumerable<HtmlNode> Sel(HtmlNode node, string xpath) =>
    node.SelectNodes(xpath) ?? Enumerable.Empty<HtmlNode>();

static IEnumerable<HtmlNode> SelAll(HtmlDocument doc, params string[] xpaths) =>
    xpaths.SelectMany(xp => Sel(doc.DocumentNode, xp));

static string Clean(string? text)
{
    if (text is null) return "";
    var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    return string.Join(' ', parts);
}

static HashSet<string> ComputeAllowedHosts(ProbeConfig cfg)
{
    var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var candidate in new[] { cfg.ListingUrl, cfg.DetailApiUrlTemplate })
    {
        if (candidate is null || !Uri.TryCreate(candidate, UriKind.Absolute, out var uri)) continue;
        hosts.Add(uri.Host);
        // allow sibling subdomains of the same registrable root is NOT attempted -
        // exact host match plus explicit config hosts only (fail closed).
    }
    foreach (var extra in cfg.AllowedHosts ?? [])
        if (!string.IsNullOrWhiteSpace(extra)) hosts.Add(extra.Trim().ToLowerInvariant());
    return hosts;
}

static bool IsAllowedHost(string absoluteUrl, HashSet<string> allowedHosts)
{
    if (!Uri.TryCreate(absoluteUrl, UriKind.Absolute, out var uri)) return false;
    if (uri.Scheme is not ("http" or "https")) return false;
    return allowedHosts.Contains(uri.Host);
}

static List<string> DiscoverDetailLinks(HtmlDocument doc, ProbeConfig cfg, string baseUrl, HashSet<string> allowedHosts)
{
    var links = new List<string>();
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var xp = cfg.DetailLinkXPath ?? "//a[@href]";
    var nodes = Sel(doc.DocumentNode, xp);
    var patterns = (cfg.DetailLinkPatterns ?? []).Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(2))).ToList();
    foreach (var a in nodes)
    {
        var href = a.GetAttributeValue("href", "");
        if (string.IsNullOrWhiteSpace(href) || href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
            continue;
        string absolute;
        try { absolute = new Uri(new Uri(baseUrl), href).ToString(); }
        catch { continue; }
        if (!IsAllowedHost(absolute, allowedHosts)) continue;
        if (patterns.Count > 0 && !patterns.Any(p => p.IsMatch(absolute))) continue;
        if (seen.Add(absolute)) links.Add(absolute);
    }
    return links;
}

static List<CardCapture> ExtractCards(HtmlDocument doc, string cardXPath)
{
    var cards = new List<CardCapture>();
    var nodes = Sel(doc.DocumentNode, cardXPath);
    foreach (var node in nodes)
    {
        if (cards.Count >= 25) break;
        var card = new CardCapture { Text = Clean(node.InnerText) };
        foreach (var a in Sel(node, ".//a[@href]"))
        {
            var href = a.GetAttributeValue("href", "");
            var text = Clean(a.InnerText);
            if (!string.IsNullOrWhiteSpace(href)) card.Links.Add(href);
            if (card.Title is null && !string.IsNullOrWhiteSpace(text) && text.Length > 3) card.Title = text;
        }
        foreach (var img in Sel(node, ".//img[@src]"))
        {
            var src = img.GetAttributeValue("src", "");
            if (!string.IsNullOrWhiteSpace(src)) card.Images.Add(src);
        }
        cards.Add(card);
    }
    return cards;
}

// ---------- sitemap listing + JSON-API detail modes ----------

static List<string> DiscoverSitemapLinks(string xml, ProbeConfig cfg, HashSet<string> allowedHosts)
{
    var links = new List<string>();
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var patterns = (cfg.DetailLinkPatterns ?? []).Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(2))).ToList();
    foreach (Match m in Regex.Matches(xml, @"<loc>\s*([^<]+?)\s*</loc>", RegexOptions.IgnoreCase))
    {
        var url = m.Groups[1].Value.Trim();
        if (!IsAllowedHost(url, allowedHosts)) continue;
        if (patterns.Count > 0 && !patterns.Any(p => p.IsMatch(url))) continue;
        if (seen.Add(url)) links.Add(url);
    }
    return links;
}

static string ExtractPermalink(string detailUrl, ProbeConfig cfg)
{
    var path = detailUrl.Split('?', '#')[0].TrimEnd('/');
    var last = path[(path.LastIndexOf('/') + 1)..];
    return Uri.UnescapeDataString(last);
}

static HarvestResult FlattenJsonDetail(string json, ProbeConfig cfg)
{
    var result = new HarvestResult();
    var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    try
    {
        using var doc = JsonDocument.Parse(json);
        FlattenJsonLd(doc.RootElement, "", fields, 0);
    }
    catch (JsonException)
    {
        result.Unmapped.Add(new UnmappedBlock { Section = "meta", Text = "detail API response was not valid JSON" });
        return result;
    }

    // Canonical view via config key mapping (outputKey -> json field key).
    if (cfg.CanonicalJson is { } canonicalJson)
    {
        foreach (var (outKey, jsonKey) in canonicalJson)
        {
            if (fields.TryGetValue(jsonKey, out var v) && v.Length > 0)
                result.Canonical[outKey] = Truncate(v, 4000);
        }
    }

    var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
    foreach (var (jsonKey, rawValue) in fields)
    {
        var section = GuessJsonSection(jsonKey);
        var slug = Slugify(jsonKey);
        var seqKey = section + "|" + slug;
        var ordinal = ordinals.TryGetValue(seqKey, out var n) ? n : 0;
        ordinals[seqKey] = ordinal + 1;
        var entry = new AttributeEntry
        {
            Section = section,
            Key = slug,
            Label = jsonKey,
            RawValue = Truncate(rawValue, 2000),
            NormalizedValue = NormalizeValue(rawValue),
            Ordinal = ordinal,
        };
        if (section == "client" || jsonKey.Contains("owner", StringComparison.OrdinalIgnoreCase)
            || jsonKey.Contains("client", StringComparison.OrdinalIgnoreCase)
            || jsonKey.Contains("freelancer", StringComparison.OrdinalIgnoreCase))
            result.OwnerAttributes.Add(entry);
        else
            result.Attributes.Add(entry);
    }
    return result;
}

static string GuessJsonSection(string key)
{
    var k = key.ToLowerInvariant();
    if (k.Contains("budget") || k.Contains("currency") || k.Contains("commission") || k.Contains("tax")
        || k.Contains("price") || k.Contains("salary") || k.Contains("payment")) return "budget";
    if (k.Contains("deadline") || k.Contains("duration") || k.Contains("created") || k.Contains("modified")
        || k.Contains("date") || k.Contains("time")) return "timeline";
    if (k.Contains("proposal") || k.Contains("skill") || k.Contains("categor") || k.Contains("experience")
        || k.Contains("commitment") || k.Contains("jobtype") || k.Contains("requirement")
        || k.Contains("qualification")) return "requirements";
    if (k.Contains("owner") || k.Contains("client") || k.Contains("freelancer") || k.Contains("user")
        || k.Contains("company") || k.Contains("employer")) return "client";
    if (k.Contains("status") || k.Contains("title") || k.Contains("detail") || k.Contains("description")
        || k.Contains("about") || k.Contains("summary")) return "detail";
    return "meta";
}

static HarvestResult HarvestDetail(HtmlDocument doc, ProbeConfig cfg)
{
    var result = new HarvestResult();
    var captured = new HashSet<HtmlNode>();

    // 1. Canonical fields via config selector lists.
    if (cfg.Canonical is { } canonical)
    {
        foreach (var (key, xpaths) in canonical)
        {
            foreach (var xp in xpaths)
            {
                var node = doc.DocumentNode.SelectSingleNode(xp);
                if (node is null) continue;
                var text = Clean(node.InnerText);
                if (text.Length == 0) text = Clean(node.GetAttributeValue("content", ""));
                if (text.Length == 0) continue;
                result.Canonical[key] = Truncate(text, 4000);
                captured.Add(node);
                break;
            }
        }
    }

    // 2. Configured attribute rows (label/value pairs, sectioned).
    var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
    if (cfg.AttributeRows is { } rows)
    {
        foreach (var spec in rows)
        {
            var nodes = Sel(doc.DocumentNode, spec.RowXPath);
            foreach (var row in nodes)
            {
                if (captured.Contains(row)) continue;
                var (label, value) = ExtractRowLabelValue(row, spec);
                if (value.Length == 0) continue;
                var slug = Slugify(label.Length > 0 ? label : "row");
                var seqKey = spec.Section + "|" + slug;
                var ordinal = ordinals.TryGetValue(seqKey, out var n) ? n : 0;
                ordinals[seqKey] = ordinal + 1;
                var entry = new AttributeEntry
                {
                    Section = spec.Section,
                    Key = slug,
                    Label = label,
                    RawValue = Truncate(value, 2000),
                    NormalizedValue = NormalizeValue(value),
                    Ordinal = ordinal,
                };
                if (spec.OwnerSide || spec.Section is "client" or "owner")
                    result.OwnerAttributes.Add(entry);
                else
                    result.Attributes.Add(entry);
                captured.Add(row);
            }
        }
    }

    // 3. Fallback: every remaining table row with >= 2 cells -> section "table".
    foreach (var tr in Sel(doc.DocumentNode, "//table//tr"))
    {
        if (captured.Contains(tr)) continue;
        var cells = Sel(tr, "./th").Concat(Sel(tr, "./td")).ToList();
        if (cells.Count < 2) continue;
        var label = Clean(cells[0].InnerText);
        var value = Clean(string.Join(" ", cells.Skip(1).Select(c => c.InnerText)));
        if (label.Length == 0 || value.Length == 0) continue;
        var slug = Slugify(label);
        var seqKey = "table|" + slug;
        var ordinal = ordinals.TryGetValue(seqKey, out var n) ? n : 0;
        ordinals[seqKey] = ordinal + 1;
        var entry = new AttributeEntry
        {
            Section = "table",
            Key = slug,
            Label = label,
            RawValue = Truncate(value, 2000),
            NormalizedValue = NormalizeValue(value),
            Ordinal = ordinal,
        };
        result.Attributes.Add(entry);
        captured.Add(tr);
    }

    // 4. Meta tags.
    foreach (var meta in Sel(doc.DocumentNode, "//meta[@content]"))
    {
        var key = meta.GetAttributeValue("property", "");
        if (key.Length == 0) key = meta.GetAttributeValue("name", "");
        if (key.Length == 0) key = meta.GetAttributeValue("http-equiv", "");
        var content = Clean(meta.GetAttributeValue("content", ""));
        if (string.IsNullOrEmpty(key) || content.Length == 0) continue;
        result.Meta.Add(new MetaEntry { Key = key, Content = Truncate(content, 1000) });
    }

    // 5. JSON-LD blocks.
    foreach (var script in Sel(doc.DocumentNode, "//script[@type='application/ld+json']"))
    {
        var raw = Clean(script.InnerText);
        if (raw.Length == 0) continue;
        var entry = new JsonLdEntry { Raw = Truncate(raw, 8000), Fields = new() };
        try
        {
            using var docJson = JsonDocument.Parse(raw);
            FlattenJsonLd(docJson.RootElement, "", entry.Fields, 0);
        }
        catch { /* malformed JSON-LD is still captured in Raw */ }
        result.JsonLd.Add(entry);
    }

    // 6. Skills + profile links.
    if (cfg.SkillHrefSubstrings is { Count: > 0 } skillSubs)
    {
        foreach (var a in Sel(doc.DocumentNode, "//a[@href]"))
        {
            var href = a.GetAttributeValue("href", "");
            if (skillSubs.Any(s => href.Contains(s, StringComparison.OrdinalIgnoreCase)))
            {
                var text = Clean(a.InnerText);
                if (text.Length > 0 && !result.Skills.Contains(text)) result.Skills.Add(text);
            }
        }
    }

    // 7. Unmapped visible text blocks (lossless audit of everything else displayed).
    var blockXPaths = new[]
    {
        "//h1", "//h2", "//h3", "//h4", "//h5", "//h6", "//p", "//li", "//td", "//th",
        "//*[contains(@class,'badge') or contains(@class,'chip') or contains(@class,'tag') " +
        "or contains(@class,'label') or contains(@class,'stat') or contains(@class,'meta') " +
        "or contains(@class,'price') or contains(@class,'budget') or contains(@class,'rating') " +
        "or contains(@class,'review') or contains(@class,'member') or contains(@class,'spent')]",
    };
    var seenText = new HashSet<string>(StringComparer.Ordinal);
    foreach (var node in SelAll(doc, blockXPaths))
    {
        if (captured.Contains(node)) continue;
        if (IsInsideCaptured(node, captured)) continue;
        if (IsInside(node, "script", "style", "noscript", "svg", "nav", "footer", "header")) continue;
        var text = Clean(node.InnerText);
        if (text.Length < 2 || text.Length > 500) continue;
        if (!seenText.Add(text)) continue;
        result.Unmapped.Add(new UnmappedBlock { Section = GuessSection(node), Text = Truncate(text, 500) });
        if (result.Unmapped.Count >= 500) break;
    }

    return result;
}

static (string Label, string Value) ExtractRowLabelValue(HtmlNode row, AttributeRowSpec spec)
{
    if (spec.LabelXPath is { } lxp && spec.ValueXPath is { } vxp)
    {
        var label = Clean(row.SelectSingleNode(lxp)?.InnerText);
        var value = Clean(row.SelectSingleNode(vxp)?.InnerText);
        return (label, value);
    }

    var cells = Sel(row, "./th").Concat(Sel(row, "./td")).ToList();
    if (cells.Count >= 2)
    {
        var label = Clean(cells[0].InnerText);
        var value = Clean(string.Join(" ", cells.Skip(1).Select(c => c.InnerText)));
        return (label, value);
    }

    var children = row.ChildNodes.Where(c => c.NodeType == HtmlNodeType.Element).ToList();
    if (children.Count >= 2)
    {
        var label = Clean(children[0].InnerText);
        var value = Clean(string.Join(" ", children.Skip(1).Select(c => c.InnerText)));
        return (label, value);
    }

    var text = Clean(row.InnerText);
    foreach (var sep in new[] { "：", ":", " - ", " — ", "|" })
    {
        var idx = text.IndexOf(sep, StringComparison.Ordinal);
        if (idx > 0 && idx < text.Length - sep.Length)
            return (Clean(text[..idx]), Clean(text[(idx + sep.Length)..]));
    }
    return ("", text);
}

static bool IsInsideCaptured(HtmlNode node, HashSet<HtmlNode> captured)
{
    for (var p = node.ParentNode; p is not null; p = p.ParentNode)
        if (captured.Contains(p)) return true;
    return false;
}

static bool IsInside(HtmlNode node, params string[] tagNames)
{
    for (var p = node.ParentNode; p is not null; p = p.ParentNode)
        if (p.NodeType == HtmlNodeType.Element && tagNames.Contains(p.Name, StringComparer.OrdinalIgnoreCase))
            return true;
    return false;
}

static string GuessSection(HtmlNode node)
{
    var cls = node.GetAttributeValue("class", "") + " " + (node.ParentNode?.GetAttributeValue("class", "") ?? "");
    if (cls.Contains("client", StringComparison.OrdinalIgnoreCase) || cls.Contains("owner", StringComparison.OrdinalIgnoreCase)) return "client";
    if (cls.Contains("budget", StringComparison.OrdinalIgnoreCase) || cls.Contains("price", StringComparison.OrdinalIgnoreCase)) return "budget";
    if (cls.Contains("meta", StringComparison.OrdinalIgnoreCase)) return "meta";
    if (node.Name is "h1" or "h2") return "detail";
    return "other";
}

static string Slugify(string label)
{
    var chars = label.Trim().ToLowerInvariant()
        .Select(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') ? c : '_')
        .ToArray();
    var slug = new string(chars).Trim('_');
    while (slug.Contains("__", StringComparison.Ordinal)) slug = slug.Replace("__", "_", StringComparison.Ordinal);
    return slug.Length == 0 ? "field" : slug.Length > 64 ? slug[..64] : slug;
}

static string? NormalizeValue(string value)
{
    var v = Clean(value);
    if (v.Length == 0) return null;
    if (v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("false", StringComparison.OrdinalIgnoreCase)) return v.ToLowerInvariant();
    if (Regex.IsMatch(v, @"^\d{4}-\d{2}-\d{2}")) return v;
    if (Regex.IsMatch(v, @"^https?://")) return v;
    if (Regex.IsMatch(v, @"^-?\d+(\.\d+)?$")) return v;
    return null;
}

static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

static void FlattenJsonLd(JsonElement el, string path, Dictionary<string, string> fields, int depth)
{
    if (depth > 6 || fields.Count >= 200) return;
    switch (el.ValueKind)
    {
        case JsonValueKind.Object:
            foreach (var prop in el.EnumerateObject())
                FlattenJsonLd(prop.Value, path.Length == 0 ? prop.Name : $"{path}.{prop.Name}", fields, depth + 1);
            break;
        case JsonValueKind.Array:
            var i = 0;
            foreach (var item in el.EnumerateArray())
                FlattenJsonLd(item, $"{path}[{i++}]", fields, depth + 1);
            break;
        case JsonValueKind.String:
        case JsonValueKind.Number:
        case JsonValueKind.True:
        case JsonValueKind.False:
            var text = el.ValueKind == JsonValueKind.String ? el.GetString() ?? "" : el.GetRawText();
            if (!string.IsNullOrWhiteSpace(text))
                fields[path.Length == 0 ? "value" : path] = Truncate(Clean(text), 1000);
            break;
    }
}

static void WriteRaw(string dir, string name, string? html)
{
    if (html is not null) File.WriteAllText(Path.Combine(dir, name), html, new UTF8Encoding(false));
}

static void WriteOutputs(
    List<CardCapture>? cards, List<string>? detailLinks, string? detailUrl,
    HarvestResult? harvest, PageResult? detailPage, ProbeConfig cfg,
    string outDir, List<string> summary, int exitCode, System.Diagnostics.Stopwatch sw)
{
    var listingJson = new
    {
        source = cfg.Source,
        listingUrl = cfg.ListingUrl,
        discoveredDetailUrls = detailLinks ?? new List<string>(),
        cards = cards ?? new List<CardCapture>(),
    };
    File.WriteAllText(Path.Combine(outDir, "listing.json"),
        JsonSerializer.Serialize(listingJson, ProbeJson.Opts));

    var detailJson = harvest is null ? null : new
    {
        url = detailUrl,
        canonical = harvest.Canonical,
        attributes = harvest.Attributes,
        ownerAttributes = harvest.OwnerAttributes,
        skills = harvest.Skills,
        profileLinks = harvest.ProfileLinks,
        meta = harvest.Meta,
        jsonLd = harvest.JsonLd,
        unmappedTextBlocks = harvest.Unmapped.Select(u => u.Text).ToList(),
    };
    if (detailJson is not null)
        File.WriteAllText(Path.Combine(outDir, "detail.json"),
            JsonSerializer.Serialize(detailJson, ProbeJson.Opts));

    // field-inventory.json: normalized catalog for seeding source_attribute_definitions.
    var inventory = new List<object>();
    var ordinal = 0;
    void Add(string origin, string section, string key, string sample)
    {
        if (sample.Length == 0) return;
        inventory.Add(new
        {
            ordinal = ordinal++,
            origin,
            section,
            key,
            sample = Truncate(sample, 160),
            valueKind = GuessValueKind(sample),
        });
    }
    if (cards is not null)
        foreach (var c in cards.Take(10))
            Add("listing.card", "listing", c.Title ?? "card", c.Text);
    if (harvest is not null)
    {
        foreach (var (k, v) in harvest.Canonical) Add("detail.canonical", "detail", k, v);
        foreach (var a in harvest.Attributes) Add("detail.attribute", a.Section, a.Key, $"{a.Label}: {a.RawValue}");
        foreach (var a in harvest.OwnerAttributes) Add("detail.ownerAttribute", a.Section, a.Key, $"{a.Label}: {a.RawValue}");
        foreach (var s in harvest.Skills) Add("detail.skill", "requirements", "skill", s);
        foreach (var m in harvest.Meta) Add("detail.meta", "meta", m.Key, m.Content);
        foreach (var u in harvest.Unmapped) Add("detail.unmapped", u.Section, "", u.Text);
    }
    File.WriteAllText(Path.Combine(outDir, "field-inventory.json"),
        JsonSerializer.Serialize(inventory, ProbeJson.Opts));

    sw.Stop();
    summary.Add($"elapsedMs: {sw.ElapsedMilliseconds}");
    summary.Add($"exitCode: {exitCode}");
    summary.Add($"finishedUtc: {DateTime.UtcNow:O}");
    File.WriteAllText(Path.Combine(outDir, "summary.txt"), string.Join('\n', summary));
    foreach (var line in summary) Console.WriteLine(line);
    Console.WriteLine($"outputs: {outDir}");
}

static string GuessValueKind(string sample)
{
    var v = sample.Trim();
    if (v.Length == 0) return "text";
    if (Regex.IsMatch(v, @"^(true|false|yes|no)$", RegexOptions.IgnoreCase)) return "boolean";
    if (Regex.IsMatch(v, @"[$€£¥]|\bUSD\b|\bEGP\b|\bSAR\b|\bAED\b", RegexOptions.IgnoreCase)) return "money";
    if (Regex.IsMatch(v, @"^https?://", RegexOptions.IgnoreCase)) return "url";
    if (Regex.IsMatch(v, @"^\d{4}-\d{2}-\d{2}")) return "timestamp";
    if (Regex.IsMatch(v, @"^-?[\d,]+(\.\d+)?\s*[%x×]?\s*$", RegexOptions.IgnoreCase)) return "number";
    return "text";
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "MostaqlK.slnx"))) return dir.FullName;
        dir = dir.Parent;
    }
    return Directory.GetCurrentDirectory();
}

sealed class ProbeConfig
{
    public string Source { get; set; } = "unknown";
    public string Transport { get; set; } = "requests";
    public string ListingUrl { get; set; } = "";
    public string? DetailUrlFallback { get; set; }
    public string? OfflineListingHtml { get; set; }
    public string? OfflineDetailHtml { get; set; }
    public string? OfflineDetailUrl { get; set; }
    public string? CardXPath { get; set; }
    public List<string> DetailLinkPatterns { get; set; } = [];
    public string? DetailLinkXPath { get; set; }
    public Dictionary<string, List<string>>? Canonical { get; set; }
    public Dictionary<string, string>? CanonicalJson { get; set; }
    public List<AttributeRowSpec>? AttributeRows { get; set; }
    public List<string>? SkillHrefSubstrings { get; set; }
    public string? ListingKind { get; set; }
    public string? DetailApiUrlTemplate { get; set; }
    public List<string>? AllowedHosts { get; set; }
}

sealed class AttributeRowSpec
{
    public string Section { get; set; } = "other";
    public string RowXPath { get; set; } = "";
    public string? LabelXPath { get; set; }
    public string? ValueXPath { get; set; }
    public bool OwnerSide { get; set; }
}

sealed class PageResult
{
    public string? Html;
    public string FinalUrl = "";
    public int? Status;
    public long ElapsedMs;
    public string? BlockedReason;
}

sealed class CardCapture
{
    public string? Title;
    public string Text = "";
    public List<string> Links = [];
    public List<string> Images = [];
}

sealed class HarvestResult
{
    public Dictionary<string, string> Canonical = new();
    public List<AttributeEntry> Attributes = [];
    public List<AttributeEntry> OwnerAttributes = [];
    public List<UnmappedBlock> Unmapped = [];
    public List<string> Skills = [];
    public List<LinkEntry> ProfileLinks = [];
    public List<MetaEntry> Meta = [];
    public List<JsonLdEntry> JsonLd = [];
}

sealed class AttributeEntry
{
    public string Section = "";
    public string Key = "";
    public string Label = "";
    public string RawValue = "";
    public string? NormalizedValue;
    public int Ordinal;
}

sealed class UnmappedBlock
{
    public string Section = "";
    public string Text = "";
}

sealed class LinkEntry
{
    public string Href = "";
    public string Text = "";
}

sealed class MetaEntry
{
    public string Key = "";
    public string Content = "";
}

sealed class JsonLdEntry
{
    public string Raw = "";
    public Dictionary<string, string> Fields = new();
}

static class ProbeJson
{
    public static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        IncludeFields = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

sealed class ProbeBlockedException(string reason) : Exception(reason);