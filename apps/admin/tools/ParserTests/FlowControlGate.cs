using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Static enforcement gate for ADR-0024 v2.1 flow-control, SQLite write-barrier,
/// single-request-gate, traffic-profile, retry-layer, ViewModel-authority, and Q4 HTTP
/// library trio isolation invariants (<c>FLW-W01..W03</c>, <c>FLW-W06..W10</c>).
/// </summary>
internal static partial class FlowControlGate
{
    [GeneratedRegex(@"\b(?:Mostaql(?!K)|Nafezly|Upwork|Elharefa|FreePlan|ProPlan)\b|\b(?:DateTime\.Now|DateTime\.UtcNow|DateTimeOffset\.UtcNow|Random\.Shared)\b|\b(?:System\.IO\.File|HttpClient)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex FoundationPurityViolationPattern();

    [GeneratedRegex(@"\.BeginTransaction(?:Async)?\s*\(\s*\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DeferredBeginTransactionPattern();

    [GeneratedRegex(@"\b(?:DescriptorRequestGate|SourceRequestGateBootstrap)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RetiredDoubleGatePattern();

    [GeneratedRegex(@"\bMax429Retries\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex FetcherInline429LoopPattern();

    [GeneratedRegex(@"\b(?:using\s+Microsoft\.IO\b|Microsoft\.IO\.RecyclableMemoryStream)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RecyclableStreamVendorPattern();

    [GeneratedRegex(@"\bnew\s+MemoryStream\s*\(", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RawMemoryStreamPattern();

    [GeneratedRegex(@"\b(?:Microsoft\.Extensions\.Http\.Resilience|Polly)\b|\bAddStandardHedgingHandler\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ResilienceVendorPattern();

    [GeneratedRegex(@"\bMeziantou\.Framework\.Http\.Caching\b|\b_etagCache\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HttpCachingVendorPattern();

    [GeneratedRegex(@"\bnew\s+HttpClient\s*\(", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NewHttpClientPattern();

    private static readonly string[] AuditedMemoryStreamHotPaths =
    [
        "runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/RequestsTransportPlugin.cs",
        "runtime/MostaqlK.Runtime/Infrastructure/Http/HttpContentReader.cs",
        "runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/HandlerBackedCffiHttpEngine.cs",
        "apps/admin/src/MostaqlK.Admin/Infrastructure/LoxifiCffiHttpEngine.cs",
        "apps/desktop/Platforms/Windows/LoxifiCffiHttpEngine.cs",
        "apps/admin/src/MostaqlK.Admin/Api/Platform/BoundedBodyReader.cs",
        "apps/admin/src/MostaqlK.Admin/Api/Platform/IdempotencyMiddleware.cs",
        "apps/admin/src/MostaqlK.Admin/Api/Platform/TransportsApiModule.cs",
    ];

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate callback + repo root
    {
        VerifyFoundationFlowPurity(check, root);
        VerifyNoDeferredWriteTransactions(check, root);
        VerifySingleRequestGate(check, root);
        VerifyExplicitTrafficProfiles(check, root);
        VerifyNoFetcherInlineRetryLoops(check, root);
        VerifySettingsVmAuthoritySeam(check, root);
        VerifyRecyclableStreamSeam(check, root);
        VerifyResilienceAndCachingWalls(check, root);
        VerifyNoPerRequestHttpClient(check, root);
        VerifySelfTests(check);
    }

    private static void VerifyFoundationFlowPurity(Action<string, bool, string?> check, string root)
    {
        var dir = Path.Combine(root, "packages", "MostaqlK.Foundation", "Core", "FlowControl");
        if (!Directory.Exists(dir))
        {
            check("flow/foundation-purity: Core/FlowControl exists", false, dir);
            return;
        }

        int scanned = 0;
        var hits = new List<string>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            scanned++;
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            foreach (var line in File.ReadLines(file))
            {
                if (IsCommentLine(line)) continue;
                var m = FoundationPurityViolationPattern().Match(line);
                if (m.Success)
                {
                    hits.Add($"{rel}: '{m.Value}'");
                }
            }
        }

        check("flow/foundation-purity: scanned >= 7 pure flow files", scanned >= 7, $"scanned={scanned}");
        check("flow/foundation-purity: zero product literals, I/O, or ambient clocks/RNG",
            hits.Count == 0,
            string.Join(" | ", hits.Take(10)));
    }

    private static void VerifyNoDeferredWriteTransactions(Action<string, bool, string?> check, string root)
    {
        string[] dirs =
        [
            Path.Combine(root, "runtime", "MostaqlK.Runtime", "Infrastructure", "Database"),
            Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin", "Ingestion"),
            Path.Combine(root, "apps", "telegram", "Infrastructure", "Persistence"),
        ];

        int scanned = 0;
        var hits = new List<string>();
        foreach (var dir in dirs.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (IsBuildArtifact(rel) || rel.EndsWith("SqliteWriteBarrier.cs", StringComparison.OrdinalIgnoreCase)) continue;
                scanned++;
                foreach (var line in File.ReadLines(file))
                {
                    if (IsCommentLine(line)) continue;
                    if (DeferredBeginTransactionPattern().IsMatch(line))
                    {
                        hits.Add($"{rel}: {line.Trim()}");
                    }
                }
            }
        }

        check("flow/no-deferred-writes: scanned >= 5 storage files", scanned >= 5, $"scanned={scanned}");
        check("flow/no-deferred-writes: zero DEFERRED BeginTransaction() calls outside SqliteWriteBarrier",
            hits.Count == 0,
            string.Join(" | ", hits.Take(10)));
    }

    private static void VerifySingleRequestGate(Action<string, bool, string?> check, string root)
    {
        int scanned = 0;
        var hits = new List<string>();
        foreach (var file in EnumerateCodeFiles(root))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.StartsWith("apps/admin/tools/ParserTests/", StringComparison.OrdinalIgnoreCase)) continue;
            if (rel.EndsWith("SourceRequestGateBootstrap.cs", StringComparison.OrdinalIgnoreCase)) continue;
            scanned++;
            foreach (var line in File.ReadLines(file))
            {
                if (IsCommentLine(line)) continue;
                var m = RetiredDoubleGatePattern().Match(line);
                if (m.Success)
                {
                    hits.Add($"{rel}: '{m.Value}'");
                }
            }
        }

        check("flow/single-request-gate: scanned >= 200 code files", scanned >= 200, $"scanned={scanned}");
        check("flow/single-request-gate: zero references to DescriptorRequestGate/SourceRequestGateBootstrap",
            hits.Count == 0,
            string.Join(" | ", hits.Take(10)));
    }

    private static void VerifyExplicitTrafficProfiles(Action<string, bool, string?> check, string root)
    {
        var sourcesDir = Path.Combine(root, "sources");
        int scanned = 0;
        var missing = new List<string>();
        if (Directory.Exists(sourcesDir))
        {
            foreach (var file in Directory.EnumerateFiles(sourcesDir, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (IsBuildArtifact(rel)) continue;
                var text = File.ReadAllText(file);
                if (!Regex.IsMatch(text, @"\b(?:class|record)\s+\w+[^\n{]*:\s*[^\n{]*\bISourceDescriptor\b", RegexOptions.CultureInvariant))
                {
                    continue;
                }

                scanned++;
                if (!text.Contains("TrafficProfile", StringComparison.Ordinal))
                {
                    missing.Add(rel);
                }
            }
        }

        check("flow/explicit-traffic-profile: scanned >= 4 ISourceDescriptor implementations",
            scanned >= 4 && missing.Count == 0,
            $"scanned={scanned} missing=[{string.Join(", ", missing)}]");
    }

    private static void VerifyNoFetcherInlineRetryLoops(Action<string, bool, string?> check, string root)
    {
        var sourcesDir = Path.Combine(root, "sources");
        int scanned = 0;
        var hits = new List<string>();
        if (Directory.Exists(sourcesDir))
        {
            foreach (var file in Directory.EnumerateFiles(sourcesDir, "*Fetcher.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (IsBuildArtifact(rel)) continue;
                scanned++;
                foreach (var line in File.ReadLines(file))
                {
                    if (IsCommentLine(line)) continue;
                    if (FetcherInline429LoopPattern().IsMatch(line))
                    {
                        hits.Add($"{rel}: {line.Trim()}");
                    }
                }
            }
        }

        check("flow/no-fetcher-retry-loops: scanned >= 4 source fetchers", scanned >= 4, $"scanned={scanned}");
        check("flow/no-fetcher-retry-loops: zero inline Max429Retries loops in fetchers",
            hits.Count == 0,
            string.Join(" | ", hits));
    }

    private static void VerifySettingsVmAuthoritySeam(Action<string, bool, string?> check, string root)
    {
        var path = Path.Combine(root, "packages", "MostaqlK.Maui.Shared", "Features", "Settings", "ViewModels", "SettingsViewModel.cs");
        if (!File.Exists(path))
        {
            check("flow/no-direct-pipeline-in-vm: SettingsViewModel exists", false, path);
            return;
        }

        var text = File.ReadAllText(path);
        var hasDirectRateMutation = Regex.IsMatch(text, @"\b_rateLimiter\.Reconfigure\s*\(", RegexOptions.CultureInvariant);
        var publishesAuthority = text.Contains("FlowPolicyChanged", StringComparison.Ordinal);
        check("flow/no-direct-pipeline-in-vm: SettingsViewModel publishes FlowPolicyChanged without direct limiter mutation",
            !hasDirectRateMutation && publishesAuthority,
            $"hasDirectRateMutation={hasDirectRateMutation} publishesAuthority={publishesAuthority}");
    }

    private static void VerifyRecyclableStreamSeam(Action<string, bool, string?> check, string root)
    {
        var vendorHits = new List<string>();
        foreach (var file in EnumerateCodeFiles(root))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.StartsWith("apps/admin/tools/ParserTests/", StringComparison.OrdinalIgnoreCase)) continue;
            if (rel.Equals("runtime/MostaqlK.Runtime/Infrastructure/Buffers/PooledStreamFactory.cs", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var line in File.ReadLines(file))
            {
                if (IsCommentLine(line)) continue;
                if (RecyclableStreamVendorPattern().IsMatch(line))
                {
                    vendorHits.Add($"{rel}: {line.Trim()}");
                }
            }
        }

        var rawStreamHits = new List<string>();
        foreach (var rel in AuditedMemoryStreamHotPaths)
        {
            var path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) continue;
            foreach (var line in File.ReadLines(path))
            {
                if (IsCommentLine(line)) continue;
                if (RawMemoryStreamPattern().IsMatch(line))
                {
                    rawStreamHits.Add($"{rel}: {line.Trim()}");
                }
            }
        }

        check("flow/recyclable-stream-seam: Microsoft.IO confined to PooledStreamFactory.cs",
            vendorHits.Count == 0,
            string.Join(" | ", vendorHits.Take(8)));
        check("flow/recyclable-stream-seam: zero raw new MemoryStream() in 8 audited hot paths",
            rawStreamHits.Count == 0,
            string.Join(" | ", rawStreamHits.Take(10)));
    }

    private static void VerifyResilienceAndCachingWalls(Action<string, bool, string?> check, string root)
    {
        var resilienceHits = new List<string>();
        var cachingHits = new List<string>();
        const string allowedSeam = "runtime/MostaqlK.Runtime/Infrastructure/Http/InternalApiHttpClientBuilder.cs";

        foreach (var file in EnumerateCodeFiles(root))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.StartsWith("apps/admin/tools/ParserTests/", StringComparison.OrdinalIgnoreCase)) continue;
            if (rel.Equals(allowedSeam, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var line in File.ReadLines(file))
            {
                if (IsCommentLine(line)) continue;
                if (ResilienceVendorPattern().IsMatch(line))
                {
                    resilienceHits.Add($"{rel}: {line.Trim()}");
                }
                if (HttpCachingVendorPattern().IsMatch(line))
                {
                    cachingHits.Add($"{rel}: {line.Trim()}");
                }
            }
        }

        check("flow/resilience-scraping-wall: Http.Resilience/Polly confined to InternalApiHttpClientBuilder.cs (no Hedging)",
            resilienceHits.Count == 0,
            string.Join(" | ", resilienceHits.Take(8)));
        check("flow/http-caching-wall: Meziantou HTTP caching confined to seam and manual _etagCache removed",
            cachingHits.Count == 0,
            string.Join(" | ", cachingHits.Take(8)));
    }

    private static void VerifyNoPerRequestHttpClient(Action<string, bool, string?> check, string root)
    {
        var targets = new[]
        {
            "runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/HandlerBackedCffiHttpEngine.cs",
            "runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/RequestsTransportPlugin.cs",
        };

        var hits = new List<string>();
        foreach (var rel in targets)
        {
            var path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) continue;
            var text = File.ReadAllText(path);
            var start = text.IndexOf("SendAsync(", StringComparison.Ordinal);
            if (start < 0) continue;
            var slice = text[start..Math.Min(text.Length, start + 3500)];
            if (NewHttpClientPattern().IsMatch(slice))
            {
                hits.Add($"{rel}: per-request new HttpClient( inside SendAsync");
            }
        }

        check("flow/no-per-request-httpclient: zero per-request new HttpClient( in transport SendAsync",
            hits.Count == 0,
            string.Join(" | ", hits));
    }

    private static void VerifySelfTests(Action<string, bool, string?> check)
    {
        check("flow-gate self-test: detectors fire on planted violations",
            FoundationPurityViolationPattern().IsMatch("var now = DateTimeOffset.UtcNow;")
            && DeferredBeginTransactionPattern().IsMatch("using var tx = conn.BeginTransaction();")
            && RetiredDoubleGatePattern().IsMatch("new DescriptorRequestGate()")
            && FetcherInline429LoopPattern().IsMatch("private const int Max429Retries = 3;")
            && RecyclableStreamVendorPattern().IsMatch("using Microsoft.IO;")
            && ResilienceVendorPattern().IsMatch("builder.AddStandardHedgingHandler();")
            && HttpCachingVendorPattern().IsMatch("private readonly ConcurrentDictionary<string, object> _etagCache = new();")
            && NewHttpClientPattern().IsMatch("using var client = new HttpClient(handler);"),
            "planted flow-control gate patterns must all fire");
    }

    private static IEnumerable<string> EnumerateCodeFiles(string root)
    {
        foreach (var top in new[] { "apps", "packages", "capabilities", "runtime", "sources" })
        {
            var dir = Path.Combine(root, top);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (!IsBuildArtifact(rel)) yield return file;
            }
        }
    }

    private static bool IsCommentLine(string line)
    {
        var t = line.TrimStart();
        return t.StartsWith("//", StringComparison.Ordinal)
            || t.StartsWith("*", StringComparison.Ordinal)
            || t.StartsWith("/*", StringComparison.Ordinal);
    }

    private static bool IsBuildArtifact(string rel) =>
        rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/scratch/", StringComparison.OrdinalIgnoreCase);
}
