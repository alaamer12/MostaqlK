using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using Xunit;

namespace MostaqlK.Admin.Tests;

public sealed class SnapshotFactsTests
{
    [Fact]
    public void Snapshot_trigger_captures_immutable_project_and_relation_facts()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-snapshot-facts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var registry = new SourceRegistry([MostaqlSource.Instance]);
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(Path.Combine(directory, "admin_live.db"))), ensureSchema: false);
            _ = new AdminIngestionStore(factory, registry);
            var projectId = registry.ToInternalProjectId(new SourceProjectId(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(101)))).Primitive.Value;
            using (var connection = factory.CreateConnection())
            {
                using var command = connection.CreateCommand();
                command.CommandText = """
                    INSERT INTO projects
                        (project_id, source_id, site_project_id, title, url, description, budget, delivery_days,
                         project_status, client_name, enrichment_status, discovered_at, enriched_at)
                    VALUES
                        ($id, 'mostaql', 101, 'Original title', 'https://example.invalid/101', 'Original description',
                         '150', 7, 'Open', 'Synthetic owner', 'Enriched', '2026-11-30T00:00:00Z', '2026-11-30T00:01:00Z');
                    INSERT INTO project_skills (project_id, name, url) VALUES ($id, 'original-skill', NULL);
                    INSERT INTO project_snapshots
                        (source_id, site_project_id, project_id, observed_at_utc, content_hash, enrichment_status, auth_mode, fencing_token)
                    VALUES
                        ('mostaql', 101, $id, '2026-11-30T00:00:00Z', 'original-hash', 'Enriched', 'anonymous', 'test');
                    UPDATE projects SET description = 'Changed description' WHERE project_id = $id;
                    UPDATE project_skills SET name = 'changed-skill' WHERE project_id = $id;
                    """;
                command.Parameters.AddWithValue("$id", projectId);
                command.ExecuteNonQuery();
            }

            using var verification = factory.CreateConnection();
            using var read = verification.CreateCommand();
            read.CommandText = """
                SELECT description, skills_text, skill_count
                FROM project_snapshots
                WHERE source_id = 'mostaql' AND site_project_id = 101;
                """;
            using var reader = read.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal("Original description", reader.GetString(0));
            Assert.Equal("original-skill", reader.GetString(1));
            Assert.Equal(1, reader.GetInt32(2));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }
}
