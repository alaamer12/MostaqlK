// Permanent instrument (dbug): live end-to-end enrichment probe.
// Exercises the REAL production components — source fetcher -> ISourceEnrichment ->
// EnrichmentService (DownloadAssets=true) -> AssetDownloadService -> ProjectRepository —
// against a scratch SQLite DB, then verifies the persisted row + downloaded bytes.
//
// Usage:
//   dotnet run -- [siteProjectId] [source=nafezly|mostaql] [--keep-db]
//   dotnet run -- --enqueue-live <adminDbPath> <siteProjectId> [source=nafezly|mostaql]
//     Requests expedited enrichment through the REAL AdminIngestionStore port against a
//     live admin database (the running admin app's workers claim it), then polls until
//     the project reports Enriched. Replaces hand-editing due_at_utc in admin_work_items.
using MostaqlK.Admin.Ingestion;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

if (args.Length > 0 && args[0] == "--enqueue-live")
{
    return await RunEnqueueLiveAsync(args.Skip(1).ToArray());
}

var siteProjectId = args.Length > 0 ? long.Parse(args[0]) : 60254L;
var sourceName = args.Length > 1 ? args[1] : "nafezly";
var keepDb = args.Contains("--keep-db");

ISourceDescriptor descriptor = sourceName.Equals("mostaql", StringComparison.OrdinalIgnoreCase)
    ? MostaqlSource.Instance
    : NafezlySource.Instance;

var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", ".."));
var outDir = Path.Combine(root, ".debugging", "instruments", "nafezly-enrichment-e2e", "out");
var dbPath = Path.Combine(outDir, $"e2e-{sourceName}-{siteProjectId}.db");
var attachDir = Path.Combine(outDir, "attachments");
Directory.CreateDirectory(outDir);
Directory.CreateDirectory(attachDir);
if (!keepDb) File.Delete(dbPath);

var failures = new List<string>();
void Check(bool ok, string name, string? detail = null)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail is null ? "" : $"  [{detail}]")}");
    if (!ok) failures.Add(name);
}

var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
using (factory.CreateConnection()) { } // applies current schema
var registry = new SourceRegistry([descriptor]);
var repository = new ProjectRepository(factory, registry);
var policyFactory = new HttpClientPolicyFactory();
var jars = new CookieJarProvider([descriptor]);
var readiness = new SourceReadiness();
readiness.Initialize(() => Task.CompletedTask);

ISourceEnrichment enrichment;
IDisposable fetcher;
if (descriptor.Id == NafezlySource.Instance.Id)
{
    var nf = new NafezlyFetcher(policyFactory, jars, readiness);
    fetcher = nf;
    enrichment = new NafezlyEnrichment(nf);
}
else
{
    var mf = new MostaqlFetcher(policyFactory, jars, readiness);
    fetcher = mf;
    enrichment = new MostaqlEnrichment(mf);
}

var assetDownload = new AssetDownloadService(policyFactory, registry, jars, readiness, new AssetDownloadOptions
{
    AttachmentDirectory = FilePathBrand.From(PlainString.From(attachDir)),
});
var limiter = new TokenBucketRateLimiter();
var service = new EnrichmentService(enrichment, limiter, assetDownload) { DownloadAssets = PlainBool.True };

var projectId = SourceProjectId.Of(descriptor.Id, SiteProjectId.From(PlainLong.From(siteProjectId)));
Console.WriteLine($"Enriching {sourceName} project {siteProjectId} (live HTTP)...");
var sw = System.Diagnostics.Stopwatch.StartNew();
var result = await service.EnrichAsync(projectId);
sw.Stop();

Check(result.IsOk.Value, "enrich returns Ok", result.IsError.Value ? result.Error.ToString() : null);
if (result.IsError.Value)
{
    Console.WriteLine($"ERROR: {result.Error}");
    return 1;
}

var details = result.Value;
Check(details.EnrichmentStatus == EnrichmentStatus.Enriched,
    "enrichment status Enriched", details.EnrichmentStatus.ToString());
Console.WriteLine($"  title: {details.Title.Primitive.Value}");
Console.WriteLine($"  budget: {details.Budget?.Primitive.Value}  status: {details.ProjectStatus?.Primitive.Value}  days: {details.DeliveryDays?.Primitive.Value}");
Console.WriteLine($"  attachments parsed: {details.Attachments.Count}");
foreach (var a in details.Attachments)
{
    Console.WriteLine($"    - {a.FileName.Value}  ext={a.Extension?.Primitive.Value}  size={a.SizeText?.Value}  auth={a.RequiresAuth.Value}  url={a.Url?.Primitive.Value ?? a.RawUrl?.Value}");
}
Console.WriteLine($"  elapsed: {sw.ElapsedMilliseconds}ms");

var upsert = await repository.UpsertDetailsAsync(details);
Check(upsert.IsOk.Value, "UpsertDetailsAsync ok", upsert.IsError.Value ? upsert.Error.ToString() : null);

await using (var conn = factory.CreateConnection())
await using (var cmd = conn.CreateCommand())
{
    cmd.CommandText = """
        SELECT p.enrichment_status, p.url,
               (SELECT COUNT(*) FROM assets a WHERE a.project_id = p.project_id) AS asset_count,
               (SELECT group_concat(file_name || '|' || COALESCE(local_path,'') || '|' || COALESCE(CAST(size_bytes AS TEXT),''), '; ')
                  FROM assets a WHERE a.project_id = p.project_id) AS asset_rows
        FROM projects p WHERE p.source_id = @src AND p.site_project_id = @id
        """;
    cmd.Parameters.AddWithValue("@src", sourceName);
    cmd.Parameters.AddWithValue("@id", siteProjectId);
    await using var reader = await cmd.ExecuteReaderAsync();
    Check(await reader.ReadAsync(), "project row persisted");
    if (reader.HasRows)
    {
        var status = reader.GetString(0);
        var url = reader.GetString(1);
        var assetCount = reader.GetInt32(2);
        var assetRows = reader.IsDBNull(3) ? null : reader.GetString(3);
        Check(status == "Enriched", "db enrichment_status Enriched", status);
        Check(url.Contains($"/project/{siteProjectId}-", StringComparison.Ordinal), "db url canonical", url);
        Check(assetCount == details.Attachments.Count, "db asset row count matches parsed", $"{assetCount} vs {details.Attachments.Count}");
        Console.WriteLine($"  db assets: {assetRows}");
    }
}

var downloaded = Directory.GetFiles(attachDir, "*", SearchOption.AllDirectories);
foreach (var f in downloaded)
{
    var len = new FileInfo(f).Length;
    Check(len > 0, $"downloaded file non-empty: {Path.GetFileName(f)}", $"{len} bytes");
}
if (details.Attachments.Count > 0)
{
    Check(downloaded.Length >= details.Attachments.Count, "all parsed attachments downloaded", $"{downloaded.Length} files");
}

Console.WriteLine(failures.Count == 0 ? "\nALL E2E CHECKS PASSED" : $"\n{failures.Count} FAILURES");
return failures.Count == 0 ? 0 : 1;

static async Task<int> RunEnqueueLiveAsync(string[] args)
{
    // --enqueue-live <adminDbPath> <siteProjectId> [source]
    if (args.Length < 2)
    {
        Console.Error.WriteLine("usage: --enqueue-live <adminDbPath> <siteProjectId> [source=nafezly|mostaql]");
        return 2;
    }

    var dbPath = Path.GetFullPath(args[0]);
    var projectId = long.Parse(args[1]);
    var sourceName = args.Length > 2 ? args[2] : "nafezly";
    ISourceDescriptor descriptor = sourceName.Equals("mostaql", StringComparison.OrdinalIgnoreCase)
        ? MostaqlSource.Instance
        : NafezlySource.Instance;

    var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
    var registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]);
    var store = new AdminIngestionStore(factory, registry);
    store.InitializeSources(registry.All.Select(d => d.Id));

    var key = new SourceProjectId(descriptor.Id, SiteProjectId.From(PlainLong.From(projectId)));
    Console.WriteLine($"Requesting expedited enrichment for {sourceName} project {projectId} on {dbPath}");
    var outcome = await store.RequestEnrichmentAsync(key, WorkPriority.Expedited, CancellationToken.None);
    Console.WriteLine($"request outcome: {outcome}");
    if (outcome != EnrichmentRequestOutcome.Requested)
    {
        return 1;
    }

    // The running admin app's workers claim the item on their next poll; the signal pulse
    // only exists in-process, so worst case we wait one worker tick. Poll the persisted
    // outcome — the same row the dashboard reads.
    var deadline = DateTimeOffset.UtcNow.AddMinutes(20);
    string lastStatus = "";
    while (DateTimeOffset.UtcNow < deadline)
    {
        string status = "?";
        int assetCount = -1;
        string? workStatus = null;
        await using (var conn = factory.CreateConnection())
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT COALESCE(enrichment_status, '?'),
                       (SELECT COUNT(*) FROM assets a JOIN projects p2
                          ON a.project_id = p2.project_id
                        WHERE p2.source_id = @src AND p2.site_project_id = @id)
                FROM projects
                WHERE source_id = @src AND site_project_id = @id;
                """;
            cmd.Parameters.AddWithValue("@src", sourceName);
            cmd.Parameters.AddWithValue("@id", projectId);
            await using var reader = await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                status = reader.GetString(0);
                assetCount = reader.GetInt32(1);
            }
        }

        await using (var conn = factory.CreateConnection())
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT status FROM admin_work_items
                WHERE source_id = @src AND site_project_id = @id AND kind = 'enrichment';
                """;
            cmd.Parameters.AddWithValue("@src", sourceName);
            cmd.Parameters.AddWithValue("@id", projectId);
            workStatus = (string?)await cmd.ExecuteScalarAsync();
        }

        var line = $"project={status} assets={assetCount} work={workStatus}";
        if (line != lastStatus)
        {
            Console.WriteLine($"[{DateTimeOffset.UtcNow:HH:mm:ss}] {line}");
            lastStatus = line;
        }

        if (status == "Enriched")
        {
            Console.WriteLine("ENRICHMENT COMPLETE");
            return 0;
        }

        if (workStatus is "failed" or "completed" && status != "Enriched")
        {
            Console.WriteLine($"work item reached '{workStatus}' but project is '{status}' — investigate");
            return 1;
        }

        await Task.Delay(TimeSpan.FromSeconds(15));
    }

    Console.WriteLine("TIMEOUT waiting for enrichment");
    return 1;
}
