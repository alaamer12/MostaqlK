using System.Globalization;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using Xunit;

namespace MostaqlK.Admin.Tests;

public sealed class ArchiveLateRowTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mostaqlk-archive-late-" + Guid.NewGuid().ToString("N"));
    private readonly AdminOptions _options;
    private readonly SqliteConnectionFactory _sqliteFactory;
    private readonly SourceRegistry _registry;
    private readonly DuckDbAnalyticsProjection _projection;

    public ArchiveLateRowTests()
    {
        Directory.CreateDirectory(_root);
        _options = new AdminOptions { DataRoot = _root };
        _sqliteFactory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(_options.LiveDatabasePath)));
        _registry = new SourceRegistry([MostaqlSource.Instance]);
        _ = new AdminIngestionStore(_sqliteFactory, _registry);
        _projection = new DuckDbAnalyticsProjection(
            _sqliteFactory,
            _options,
            new AnalyticsOperationLog(FilePathBrand.From(PlainString.From(_root))),
            new AnalyticsResourceProbe(FilePathBrand.From(PlainString.From(_root))),
            TimeProvider.System);
    }

    [Fact]
    public async Task Late_observation_in_archived_month_remains_visible()
    {
        SeedProject(90, new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero));
        SeedSnapshot(90, new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero), "archived");
        Assert.True((await _projection.RefreshAsync()).IsOk.Value);
        Assert.True((await _projection.ArchiveAsync()).IsOk.Value);

        SeedSnapshot(90, new DateTimeOffset(2026, 7, 20, 12, 0, 0, TimeSpan.Zero), "late");
        Assert.True((await _projection.RefreshAsync()).IsOk.Value);

        var result = await _projection.QueryRowsAsync(
            NonEmptyString.From(PlainString.From("SELECT event_id FROM analytics_observations WHERE event_id = 'snapshot:2';")),
            [],
            PositiveInt.From(PlainInt.From(1)));

        Assert.True(result.IsOk.Value, result.IsError.Value ? result.Error.ToString() : null);
        Assert.Single(result.Value);
    }

    private void SeedProject(long siteProjectId, DateTimeOffset discoveredAt)
    {
        var internalId = _registry.ToInternalProjectId(new SourceProjectId(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(siteProjectId)))).Primitive.Value;
        using var sqlite = _sqliteFactory.CreateConnection();
        using var command = sqlite.CreateCommand();
        command.CommandText = """
            INSERT INTO projects
                (project_id, source_id, site_project_id, title, url, publish_time_number, publish_time_text,
                 proposal_count, proposal_count_text, description, budget, delivery_days, project_status,
                 client_name, enrichment_status, discovered_at, enriched_at)
            VALUES
                ($id, 'mostaql', $site_id, 'Late archive synthetic', 'https://example.invalid/90', 5, '5 minutes ago',
                 4, '4 offers', 'Synthetic description for archive retention testing.', '150', 7, 'Open',
                 'Synthetic owner', 'Enriched', $discovered, $enriched);
            """;
        command.Parameters.AddWithValue("$id", internalId);
        command.Parameters.AddWithValue("$site_id", siteProjectId);
        command.Parameters.AddWithValue("$discovered", discoveredAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$enriched", discoveredAt.AddMinutes(1).ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    private void SeedSnapshot(long siteProjectId, DateTimeOffset observedAtUtc, string contentHash)
    {
        var internalId = _registry.ToInternalProjectId(new SourceProjectId(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(siteProjectId)))).Primitive.Value;
        using var sqlite = _sqliteFactory.CreateConnection();
        using var command = sqlite.CreateCommand();
        command.CommandText = """
            INSERT INTO project_snapshots
                (source_id, site_project_id, project_id, observed_at_utc, status,
                 proposal_count, budget_raw, description_hash, content_hash,
                 enrichment_status, auth_mode, fencing_token)
            VALUES
                ('mostaql', $site_project_id, $project_id, $observed_at, 'Open',
                 4, '150', 'description-hash', $content_hash,
                 'Enriched', 'anonymous', 'archive-test');
            """;
        command.Parameters.AddWithValue("$site_project_id", siteProjectId);
        command.Parameters.AddWithValue("$project_id", internalId);
        command.Parameters.AddWithValue("$observed_at", observedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$content_hash", contentHash);
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        _projection.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
