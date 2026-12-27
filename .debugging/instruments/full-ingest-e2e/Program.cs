// Permanent instrument: live end-to-end ingest proof for the ADR-0023 medallion
// Bronze/Silver pipeline (supersedes the v15 attribute-schema proof). Exercises
// the REAL production components — ISourceDiscovery listing fetch ->
// BronzeSilverCoordinator.CommitSummaryAsync (Bronze upsert + Silver summary,
// one transaction) -> ISourceEnrichment detail fetch ->
// BronzeSilverCoordinator.CommitDetailsAsync (Bronze + owner + Silver details +
// bidders, one transaction) — against a scratch SQLite DB migrated to the
// current schema, then verifies the persisted Bronze and Silver rows including
// project_attributes / owner_attributes counts and the v16 shape columns.
//
// Usage:
//   dotnet run -- [perSource=25] [sources=mostaql,nafezly,upwork,elharefa] [--keep-db]
using MostaqlK.Admin.Infrastructure;
using MostaqlK.Admin.Persistence;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Medallion;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Models;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Elharefa;
using MostaqlK.Sources.Elharefa.Persistence;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Mostaql.Persistence;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Sources.Nafezly.Persistence;
using MostaqlK.Sources.Upwork;
using MostaqlK.Sources.Upwork.Persistence;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

var perSource = 25;
var sourceFilter = "mostaql,nafezly";
var keepDb = false;
var fetchDebug = false;
var parallelism = 8;
string? detailFile = null;
foreach (var arg in args)
{
    if (arg.StartsWith("--per-source=", StringComparison.Ordinal)) perSource = int.Parse(arg["--per-source=".Length..]);
    else if (arg.StartsWith("--sources=", StringComparison.Ordinal)) sourceFilter = arg["--sources=".Length..];
    else if (arg.StartsWith("--detail-file=", StringComparison.Ordinal)) detailFile = arg["--detail-file=".Length..];
    else if (arg.StartsWith("--parallel=", StringComparison.Ordinal)) parallelism = int.Parse(arg["--parallel=".Length..]);
    else if (arg == "--keep-db") keepDb = true;
    else if (arg == "--fetch-debug") fetchDebug = true;
    else if (arg == "--parse-debug") fetchDebug = true;
    else if (int.TryParse(arg, out var n)) perSource = n;
}

if (detailFile is not null)
{
    var html = await File.ReadAllTextAsync(detailFile);
    var pid = MostaqlK.Types.Brands.SiteProjectId.From(MostaqlK.Types.Primitives.PlainLong.From(1L));
    var parsed = MostaqlK.Sources.Upwork.Parsing.UpworkDetailParser.Parse(pid, MostaqlK.Types.Primitives.PlainString.From(html));
    Console.WriteLine($"DETAIL-FILE status={parsed.EnrichmentStatus} title='{parsed.Title.Primitive.Value}'");
    Console.WriteLine($"  budget='{parsed.Budget?.Primitive.Value}' type='{parsed.ProjectType?.Primitive.Value}' status='{parsed.ProjectStatus?.Primitive.Value}' delivery={parsed.DeliveryDays?.Primitive.Value}");
    Console.WriteLine($"  owner='{parsed.Owner.Name.Value}' ownerId={parsed.Owner.OwnerId.Primitive.Value} rating={parsed.Owner.Rating?.Primitive.Value} registered='{parsed.Owner.RegisteredAt?.Value}'");
    Console.WriteLine($"  proposals={parsed.ProposalCount.Primitive.Value} publish='{parsed.PublishTimeText.Value}' skills={parsed.Skills.Count} attrs={parsed.Attributes.Count} ownerAttrs={parsed.Owner.Attributes.Count}");
    foreach (var a in parsed.Attributes.Take(40))
    {
        Console.WriteLine($"    attr {a.Section}/{a.Key} kind={a.ValueKind} raw='{a.RawValue?.Value}' norm='{a.NormalizedValue?.Value}'");
    }

    return 0;
}

var wanted = sourceFilter.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .ToHashSet(StringComparer.OrdinalIgnoreCase);

var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", ".."));
var outDir = Path.Combine(root, ".debugging", "instruments", "full-ingest-e2e", "out");
var dbPath = Path.Combine(outDir, "ingest-e2e.db");
var attachDir = Path.Combine(outDir, "attachments");
var settingsPath = Path.Combine(outDir, "settings.json");
Directory.CreateDirectory(outDir);
Directory.CreateDirectory(attachDir);
if (!keepDb)
{
    foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
    {
        var path = dbPath + suffix;
        if (File.Exists(path)) File.Delete(path);
    }
}

var failures = new List<string>();
void Check(bool ok, string name, string? detail = null)
{
    Console.WriteLine($"{(ok ? "PASS"  : "FAIL")}  {name}{(detail is null ? "" : $"  [{detail}]")}");
    if (!ok) failures.Add(name);
}

// ---- real wiring: same objects the hosts build, minus UI-only services ----
var descriptors = new ISourceDescriptor[]
{
    MostaqlSource.Instance,
    NafezlySource.Instance,
    UpworkSource.Instance,
    ElharefaSource.Instance,
};
var active = descriptors.Where(d => wanted.Contains(d.Id.ToString())).ToArray();
Check(active.Length > 0, "at least one source selected", sourceFilter);

var factory = new SqliteConnectionFactory(
    FilePathBrand.From(PlainString.From(dbPath)),
    schemaModules:
    [
        new MostaqlK.Infrastructure.Database.Schema.CoreSchemaModule(),
        new ElharefaBronzeSchemaModule(),
        new MostaqlBronzeSchemaModule(),
        new NafezlyBronzeSchemaModule(),
        new UpworkBronzeSchemaModule(),
    ]);
using (factory.CreateConnection()) { } // applies migrations through the registered modules (sv16 + Bronze)
var registry = new SourceRegistry(active);
var projectRepository = new ProjectRepository(factory, registry);
var ownerRepository = new OwnerRepository(factory, registry);
var bidderRepository = new ProjectBidderRepository(factory);
var coordinator = new BronzeSilverCoordinator(
    factory,
    projectRepository,
    ownerRepository,
    bidderRepository,
    [
        new BronzeSilverCoordinator.SourceMedallionBinding(new ElharefaBronzeStore(), new ElharefaProjector()),
        new BronzeSilverCoordinator.SourceMedallionBinding(new MostaqlBronzeStore(), new MostaqlProjector()),
        new BronzeSilverCoordinator.SourceMedallionBinding(new NafezlyBronzeStore(), new NafezlyProjector()),
        new BronzeSilverCoordinator.SourceMedallionBinding(new UpworkBronzeStore(), new UpworkProjector()),
    ]);

var policyFactory = new HttpClientPolicyFactory();
var jars = new CookieJarProvider(descriptors);
var readiness = new SourceReadiness();
readiness.Initialize(() => Task.CompletedTask);

var engine = new LoxifiCffiHttpEngine();
Console.WriteLine($"cffi engine available: {engine.IsAvailable.Value}");
var pluginRegistry = new TransportPluginRegistry(engine);
var stateStore = new SqliteTransportLadderStateStore(factory);
var settings = new JsonSettingsRepository(settingsPath);
var wafTokens = new MostaqlWafTokenProvider(settings, new UnavailableTokenMint());
var wafBridge = new SourceWafTokenBridge([wafTokens]);
var pipeline = new SourceTransportPipeline(pluginRegistry, engine, policyFactory, stateStore, wafBridge);

var assetDownload = new AssetDownloadService(policyFactory, registry, jars, readiness, new AssetDownloadOptions
{
    AttachmentDirectory = FilePathBrand.From(PlainString.From(attachDir)),
}, pipeline);

var mostaqlFetcher = new MostaqlFetcher(policyFactory, jars, readiness, wafTokens, pipeline);
var nafezlyFetcher = new NafezlyFetcher(policyFactory, jars, readiness, pipeline);
var upworkFetcher = new UpworkFetcher(policyFactory, jars, readiness, pipeline);
var elharefaFetcher = new ElharefaFetcher(policyFactory, jars, readiness, pipeline);

(ISourceDiscovery Discovery, ISourceEnrichment Enrichment) PairFor(ISourceDescriptor d) => d.Id switch
{
    _ when d.Id == MostaqlSource.Instance.Id => (new MostaqlDiscovery(mostaqlFetcher), new MostaqlEnrichment(mostaqlFetcher)),
    _ when d.Id == NafezlySource.Instance.Id => (new NafezlyDiscovery(nafezlyFetcher), new NafezlyEnrichment(nafezlyFetcher)),
    _ when d.Id == UpworkSource.Instance.Id => (new UpworkDiscovery(upworkFetcher), new UpworkEnrichment(upworkFetcher)),
    _ when d.Id == ElharefaSource.Instance.Id => (new ElharefaDiscovery(elharefaFetcher), new ElharefaEnrichment(elharefaFetcher)),
    _ => throw new InvalidOperationException($"no services for {d.Id}"),
};

if (args.Contains("--detail-live"))
{
    var discovery = new UpworkDiscovery(upworkFetcher);
    var found = await discovery.DiscoverAsync(null, CancellationToken.None);
    if (found.IsError.Value)
    {
        Console.WriteLine($"DETAIL-LIVE discovery ERR {found.Error}");
        return 1;
    }

    foreach (var first in found.Value.Take(6))
    {
        var detailUrl = UpworkSource.Instance.BuildProjectUrl(first.ProjectId);
        var detail = await upworkFetcher.GetStringAsync(
            HttpUrl.From(PlainString.From(detailUrl.Primitive.Value)), CancellationToken.None);
        if (detail.IsError.Value)
        {
            Console.WriteLine($"DETAIL-LIVE {first.ProjectId} fetch ERR {detail.Error.Code}");
            continue;
        }

        var body = detail.Value.Value;
        Console.WriteLine($"DETAIL-LIVE {first.ProjectId} bytes={body.Length} nuxt={body.Contains("__NUXT_DATA__", StringComparison.Ordinal)} jobDetails={body.Contains("jobDetails", StringComparison.Ordinal)}");
        if (!body.Contains("jobDetails", StringComparison.Ordinal))
        {
            await File.WriteAllTextAsync(Path.Combine(outDir, $"upwork-detail-nodetails-{first.ProjectId}.html"), body);
        }
        try
        {
            var parsed = MostaqlK.Sources.Upwork.Parsing.UpworkDetailParser.Parse(first.ProjectId, PlainString.From(body));
            Console.WriteLine($"  parsed status={parsed.EnrichmentStatus} owner='{parsed.Owner.Name.Value}' budget='{parsed.Budget?.Primitive.Value}' type='{parsed.ProjectType?.Primitive.Value}' delivery={(parsed.DeliveryDays is null ? "null" : parsed.DeliveryDays.Value.Primitive.Value.ToString())} attrs={parsed.Attributes.Count} ownerAttrs={parsed.Owner.Attributes.Count}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  parse threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    return 0;
}

if (fetchDebug)
{
    var savedListing = Path.Combine(outDir, "upwork-listing-debug.html");
    if (File.Exists(savedListing))
    {
        var savedHtml = await File.ReadAllTextAsync(savedListing);
        var diagDoc = new HtmlAgilityPack.HtmlDocument();
        diagDoc.LoadHtml(savedHtml);
        var allAnchors = diagDoc.DocumentNode.SelectNodes("//a");
        var jobAnchors = diagDoc.DocumentNode.SelectNodes("//a[contains(@href, '/jobs/')]");
        Console.WriteLine($"HAP-DEBUG anchors={allAnchors?.Count ?? -1} jobAnchors={jobAnchors?.Count ?? -1}");
        if (jobAnchors is not null)
        {
            foreach (var a in jobAnchors.Take(3))
            {
                var t = a.InnerText.Trim();
                Console.WriteLine($"  href='{a.GetAttributeValue("href", "")}' text='{t[..Math.Min(50, t.Length)]}'");
            }
        }
        try
        {
            var parsed = MostaqlK.Sources.Upwork.Parsing.UpworkListingParser.Parse(PlainString.From(savedHtml));
            Console.WriteLine($"PARSE-DEBUG rows={parsed.Count}");
            foreach (var s in parsed.Take(5)) Console.WriteLine($"  {s.ProjectId} | {s.Title.Primitive.Value[..Math.Min(60, s.Title.Primitive.Value.Length)]}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"PARSE-DEBUG threw: {ex.GetType().Name}: {ex.Message}");
        }
    }

    foreach (var probeUrl in new[]
    {
        "https://www.upwork.com/jobs/~1975843305003900513",
        "https://www.upwork.com/jobs/~021975843305003900513",
        "https://www.upwork.com/jobs/Clash-Royale-Video-Editor_~021975843305003900513/",
    })
    {
        var r = await upworkFetcher.GetStringAsync(HttpUrl.From(PlainString.From(probeUrl)), CancellationToken.None);
        if (r.IsError.Value)
        {
            Console.WriteLine($"URLPROBE {probeUrl} -> ERR {r.Error}");
        }
        else
        {
            var b = r.Value.Value;
            Console.WriteLine($"URLPROBE {probeUrl} -> OK bytes={b.Length} hasJobDesc={b.Contains("job-description", StringComparison.Ordinal)}");
        }
    }

    var debugUrl = HttpUrl.From(PlainString.From("https://www.upwork.com/nx/search/jobs/"));
    var debugResult = await upworkFetcher.GetStringAsync(debugUrl, CancellationToken.None);
    if (debugResult.IsError.Value)
    {
        Console.WriteLine($"FETCH-DEBUG error: {debugResult.Error}");
    }
    else
    {
        var body = debugResult.Value.Value;
        Console.WriteLine($"FETCH-DEBUG bytes={body.Length} jobLinks={System.Text.RegularExpressions.Regex.Matches(body, "a\\[href\\*=\'/jobs/\'").Count} datadome={body.Contains("datadome", StringComparison.OrdinalIgnoreCase)} challenge={body.Contains("challenge", StringComparison.OrdinalIgnoreCase)}");
        Console.WriteLine($"FETCH-DEBUG head: {body[..Math.Min(400, body.Length)]}");
        var outFile = Path.Combine(outDir, "upwork-listing-debug.html");
        await File.WriteAllTextAsync(outFile, body);
        Console.WriteLine($"FETCH-DEBUG wrote {outFile}");
    }

    return 0;
}

var totalEnriched = 0;
var totalFailed = 0;
var totalAttributeRows = 0;

foreach (var descriptor in active)
{
    var sourceName = descriptor.Id.ToString();
    Console.WriteLine($"\n=== {sourceName} (per-source cap {perSource}) ===");
    var (discovery, enrichment) = PairFor(descriptor);
    // Debug harness pacing: the production default (2 rpm, safe spacing) is for live
    // politeness in the shipped apps; this instrument verifies volume, so it runs the
    // bucket hot and lets the transport ladder's own signal handling absorb pressure.
    var service = new EnrichmentService(
        enrichment,
        new TokenBucketRateLimiter(RateLimitRpm.From(PlainInt.From(600)), PlainBool.False),
        assetDownload)
    {
        DownloadAssets = PlainBool.False,
    };

    var discovered = await discovery.DiscoverAsync(null, CancellationToken.None);
    if (discovered.IsError.Value)
    {
        Check(false, $"{sourceName}: discovery ok", discovered.Error.ToString());
        continue;
    }

    var summaries = discovered.Value.Take(perSource).ToArray();
    Console.WriteLine($"  discovered {discovered.Value.Count}, ingesting {summaries.Length}");
    Check(summaries.Length > 0, $"{sourceName}: discovery returned rows");

    // Phase A — sequential summary inserts (SQLite is single-writer; these are local).
    var identities = new SourceProjectId?[summaries.Length];
    for (var i = 0; i < summaries.Length; i++)
    {
        var summary = summaries[i];
        var insert = await coordinator.CommitSummaryAsync(summary, CancellationToken.None);
        if (insert.IsError.Value)
        {
            Console.WriteLine($"  summary insert failed for {summary.ProjectId}: {insert.Error}");
        }
        else
        {
            identities[i] = new SourceProjectId(summary.Source, summary.ProjectId);
        }
    }

    // Phase B — parallel enrichment fetches. The transport pipeline + HttpClient are
    // concurrency-safe; only the DB writes below stay sequential.
    var enrichResults = new Result<ProjectDetails>?[summaries.Length];
    await Parallel.ForEachAsync(
        Enumerable.Range(0, summaries.Length),
        new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = CancellationToken.None },
        async (i, ct) =>
        {
            if (identities[i] is { } identity)
            {
                enrichResults[i] = await service.EnrichAsync(identity, ct).ConfigureAwait(false);
            }
        });

    // Phase C — sequential owner/details upserts + reporting.
    var enriched = 0;
    var failed = 0;
    var attributeRows = 0;
    for (var i = 0; i < summaries.Length; i++)
    {
        var summary = summaries[i];
        if (identities[i] is null || enrichResults[i] is not { } result)
        {
            continue;
        }

        if (result.IsError.Value)
        {
            failed++;
            Console.WriteLine($"  enrich ERR {summary.ProjectId}: {result.Error.Code}");
            continue;
        }

        var details = result.Value;
        if (details.EnrichmentStatus == EnrichmentStatus.Failed)
        {
            failed++;
            Console.WriteLine($"  detail FAILED {summary.ProjectId}: budget='{details.Budget?.Primitive.Value}' type='{details.ProjectType?.Primitive.Value}' owner='{details.Owner.Name.Value}' delivery={(details.DeliveryDays is null ? "null" : details.DeliveryDays.Value.Primitive.Value.ToString())} attrs={details.Attributes.Count}");
        }
        else
        {
            enriched++;
        }

        attributeRows += details.Attributes.Count + details.Owner.Attributes.Count;

        // Medallion path: Bronze upsert + owner + Silver details + bidders in one
        // transaction (owner upsert is handled inside the coordinator).
        var upsert = await coordinator.CommitDetailsAsync(details, CancellationToken.None);
        if (upsert.IsError.Value)
        {
            Console.WriteLine($"  details upsert failed {summary.ProjectId}: {upsert.Error}");
            failed++;
        }
    }

    totalEnriched += enriched;
    totalFailed += failed;
    totalAttributeRows += attributeRows;
    Console.WriteLine($"  => enriched={enriched} failed={failed} attributeRows={attributeRows}");
    Check(enriched > 0, $"{sourceName}: at least one project enriched", $"enriched={enriched} failed={failed}");
    Check(attributeRows > 0, $"{sourceName}: attribute rows emitted", attributeRows.ToString());
}

// ---- persisted-state verification ----
await using (var conn = factory.CreateConnection())
{
    async Task<long> ScalarAsync(string sql)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var value = await cmd.ExecuteScalarAsync();
        return value is null or DBNull ? 0 : Convert.ToInt64(value);
    }

    var projectCount = await ScalarAsync("SELECT COUNT(*) FROM projects;");
    var enrichedCount = await ScalarAsync("SELECT COUNT(*) FROM projects WHERE enrichment_status = 'Enriched';");
    var projectAttrCount = await ScalarAsync("SELECT COUNT(*) FROM project_attributes;");
    var ownerAttrCount = await ScalarAsync("SELECT COUNT(*) FROM owner_attributes;");
    var definitionCount = await ScalarAsync("SELECT COUNT(*) FROM source_attribute_definitions;");
    var bronzeCounts = new Dictionary<string, long>
    {
        ["elharefa"] = await ScalarAsync("SELECT COUNT(*) FROM elharefa_projects;"),
        ["mostaql"] = await ScalarAsync("SELECT COUNT(*) FROM mostaql_jobs;"),
        ["nafezly"] = await ScalarAsync("SELECT COUNT(*) FROM nafezly_jobs;"),
        ["upwork"] = await ScalarAsync("SELECT COUNT(*) FROM upwork_jobs;"),
    };
    var bronzeTotal = bronzeCounts.Values.Sum();
    var unsetBudgets = await ScalarAsync("SELECT COUNT(*) FROM projects WHERE budget_shape = 'unset';");
    var shapedBudgets = await ScalarAsync("SELECT COUNT(*) FROM projects WHERE budget_shape IS NOT NULL AND budget_shape <> 'unknown';");
    var syncedRows = await ScalarAsync("SELECT COUNT(*) FROM projects WHERE bronze_synced_at_utc IS NOT NULL;");

    Console.WriteLine($"\n=== DB truth ===\n  projects={projectCount} enriched={enrichedCount} " +
        $"project_attrs={projectAttrCount} owner_attrs={ownerAttrCount} definitions={definitionCount}");
    Console.WriteLine($"  bronze={bronzeTotal} ({string.Join(", ", bronzeCounts.Select(kv => $"{kv.Key}={kv.Value}"))}) " +
        $"silverShapes: unset={unsetBudgets} shaped={shapedBudgets} synced={syncedRows}");

    Check(projectCount >= totalEnriched, "projects rows persisted", $"{projectCount} vs {totalEnriched}");
    Check(enrichedCount >= totalEnriched, "enriched rows persisted", $"{enrichedCount} vs {totalEnriched}");
    Check(projectAttrCount > 0, "project_attributes populated");
    Check(definitionCount > 0, "source_attribute_definitions populated");
    Check(bronzeTotal >= enrichedCount, "Bronze rows cover every Enriched Silver row", $"bronze={bronzeTotal} enriched={enrichedCount}");
    Check(syncedRows >= enrichedCount, "bronze_synced_at_utc stamped on medallion writes", $"synced={syncedRows} enriched={enrichedCount}");

    // Read-back proof: GetDetailsAsync must return the attribute layer (Phase-2 gap closed).
    // Sample the first active source that actually persisted an Enriched row.
    ProjectSummary? sampleSummary = null;
    foreach (var descriptor in active)
    {
        var recent = await projectRepository.GetRecentAsync(
            descriptor.Id, PositiveInt.From(PlainInt.From(5)), CancellationToken.None);
        if (recent.IsOk.Value)
        {
            sampleSummary = recent.Value.FirstOrDefault(p => p.EnrichmentStatus == EnrichmentStatus.Enriched)
                ?? recent.Value.FirstOrDefault();
            if (sampleSummary is not null) break;
        }
    }

    if (sampleSummary is not null)
    {
        var details = await projectRepository.GetDetailsAsync(
            new SourceProjectId(sampleSummary.Source, sampleSummary.ProjectId), CancellationToken.None);
        var attrs = details.IsOk.Value && details.Value is not null ? details.Value.Attributes.Count : -1;
        Check(attrs > 0, "GetDetailsAsync returns project attributes", $"count={attrs}");
    }
    else
    {
        Check(false, "sample project available for read-back");
    }
}

Console.WriteLine(failures.Count == 0
    ? $"\nALL E2E CHECKS PASSED (enriched={totalEnriched} failed={totalFailed} attrRows={totalAttributeRows})"
    : $"\n{failures.Count} FAILURES (enriched={totalEnriched} failed={totalFailed})");
return failures.Count == 0 ? 0 : 1;
