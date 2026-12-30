using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace DbMigrationTests;

/// <summary>
/// Schema-level harness for the v1 -> v2 source-identity migration executed by
/// <c>SqliteConnectionFactory.EnsureSchema</c> (plan step 4 verification): builds a realistic
/// v1 database, opens it with the production factory, and asserts the upgrade, its
/// idempotency, fresh-install bootstrap, and composite-key collision behavior.
/// Run: dotnet run --project tools/DbMigrationTests
/// </summary>
internal static class Program
{
    /// <summary>Mirrors <c>SqliteConnectionFactory.CurrentSchemaVersion</c>.</summary>
    private const int CurrentSchemaVersion = SqliteConnectionFactory.CurrentSchemaVersion;

    private static int _failures;

    private static int Main(string[] args)
    {
        if (args.Length == 1)
        {
            // Real-data mode: the caller passes a COPY of a live v1 database (never the original).
            Console.WriteLine($"== upgrading real database copy: {args[0]} ==");
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(args[0])));
            using var connection = factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version;";
            Console.WriteLine($"user_version = {(long)command.ExecuteScalar()!}");
            Console.WriteLine("REAL-DATA UPGRADE OK");
            return 0;
        }

        var dir = Path.Combine(Path.GetTempPath(), "mostaqlk-dbtests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            TestV1ToV2Upgrade(Path.Combine(dir, "upgrade.db"));
            TestIdempotentRerun(Path.Combine(dir, "upgrade.db"));
            TestFreshInstallLandsAtV2(Path.Combine(dir, "fresh.db"));
            TestFreshInstallHasExecutorColumn(Path.Combine(dir, "fresh2.db"));
            TestV5ToV6BacklogOutcomeUpgrade(Path.Combine(dir, "v5.db"));
            TestV13ToV14ThreeNFNormalization(Path.Combine(dir, "v13.db"));
            TestV15ToV16MedallionUpgrade(Path.Combine(dir, "v15.db"));
            TestMedallionShapeContract(Path.Combine(dir, "medallion.db"));
            TestV3ToV4ExecutorUpgrade(Path.Combine(dir, "v3.db"));
            TestCrossSourceCollision(Path.Combine(dir, "upgrade.db"));
            TestNafezlyBandCoexistence(Path.Combine(dir, "coexist.db"));
            TestProfileSnapshotIsolation(Path.Combine(dir, "snapshots.db"));
            TestProfileReadMapping(Path.Combine(dir, "readmapping.db"));
            TestPerformerSourceIsolation(Path.Combine(dir, "performers.db"));
            TestUserProfileStructuredAndIsolated(Path.Combine(dir, "userprofile.db"));
            TestBidderRowsArePerSourceAndPerProject(Path.Combine(dir, "bidders.db"));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* temp scratch, best effort */ }
        }

        if (_failures == 0)
        {
            Console.WriteLine("ALL DB MIGRATION CHECKS PASSED");
            return 0;
        }

        Console.Error.WriteLine($"{_failures} CHECK(S) FAILED");
        return 1;
    }

    // ---------------------------------------------------------------- checks

    private static void TestV1ToV2Upgrade(string dbPath)
    {
        Console.WriteLine("== v1 -> v2 upgrade ==");
        File.Delete(dbPath);
        BuildV1Database(dbPath);

        var beforeIds = ReadIds(dbPath, "projects", "project_id");
        var beforeCounts = ReadCounts(dbPath);

        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (var connection = factory.CreateConnection())
        {
            var version = GetUserVersion(connection);
            Check(version == SqliteConnectionFactory.CurrentSchemaVersion, $"user_version is {SqliteConnectionFactory.CurrentSchemaVersion} after full upgrade chain (got {version})");

            var columns = ReadColumnNames(connection, "projects");
            Check(columns.Contains("source_id") && columns.Contains("site_project_id"), "projects has source_id + site_project_id");
            Check(columns.Contains("client_meta"), "projects has the v5 client_meta column");
            Check(columns.Contains("project_type") && columns.Contains("renewal_period"),
                "projects has the v9 project_type + renewal_period columns");
            Check(columns.Contains("enrichment_error") && columns.Contains("enrichment_error_at"),
                "projects has the v10 enrichment_error + enrichment_error_at columns");
            Check(SingleScalar(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name IN ('trg_projects_enriched_contract_ins', 'trg_projects_enriched_contract_upd');") == 2,
                "v11 enriched-contract triggers exist after upgrade");
            Check(ReadColumnNames(connection, "owners").Contains("source_id"), "owners has source_id");
            Check(ReadColumnNames(connection, "discovery_backlog").Contains("source_id"), "discovery_backlog has source_id");
            var backlogColumns = ReadColumnNames(connection, "discovery_backlog");
            Check(backlogColumns.Contains("status") && backlogColumns.Contains("last_error_code") && backlogColumns.Contains("last_error_at"),
                "discovery_backlog has durable outcome columns");

            var indexNames = ReadIndexNames(connection, "projects");
            Check(indexNames.Contains("ux_projects_source_site"), "unique index ux_projects_source_site exists");
            Check(SingleScalar(connection, "SELECT instr(sql, 'PRIMARY KEY (source_id, owner_id)') FROM sqlite_master WHERE type = 'table' AND name = 'owners';") > 0,
                "owners is keyed by the composite (source_id, owner_id)");

            var backlogPk = ReadPrimaryKeyColumns(connection, "discovery_backlog");
            Check(backlogPk.SequenceEqual(["source_id", "project_id"]),
                $"discovery_backlog is keyed (source_id, project_id) (got {string.Join(",", backlogPk)})");

            Check(SingleScalar(connection, "SELECT COUNT(*) FROM projects WHERE source_id = 'mostaql' AND site_project_id = project_id;") == 3,
                "all 3 v1 rows backfilled to source mostaql with site_project_id = project_id");

            var afterIds = ReadIds(dbPath, "projects", "project_id");
            Check(beforeIds.SequenceEqual(afterIds), "project rowids (internal ids) unchanged - child/FTS references stay valid");

            var afterCounts = ReadCounts(dbPath);
            foreach (var (table, before) in beforeCounts)
            {
                Check(afterCounts[table] == before, $"{table} row count unchanged ({before} -> {afterCounts[table]})");
            }

            Check(SingleScalar(connection, "SELECT COUNT(*) FROM owners WHERE source_id = 'mostaql';") == 1, "owner row backfilled to mostaql");
            Check(SingleScalar(connection, "SELECT COUNT(*) FROM discovery_backlog WHERE source_id = 'mostaql';") == 1, "backlog row backfilled to mostaql");
        }
    }

    private static void TestIdempotentRerun(string dbPath)
    {
        Console.WriteLine("== re-run is a no-op ==");
        var beforeCounts = ReadCounts(dbPath);

        // A brand-new factory instance = fresh _schemaVerified=false, exactly what a second app
        // launch does against the already-migrated file.
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (var connection = factory.CreateConnection())
        {
            Check(GetUserVersion(connection) == SqliteConnectionFactory.CurrentSchemaVersion, "user_version stays at the current version");
        }

        var afterCounts = ReadCounts(dbPath);
        foreach (var (table, before) in beforeCounts)
        {
            Check(afterCounts[table] == before, $"{table} row count unchanged on re-run ({before} -> {afterCounts[table]})");
        }
    }

    private static void TestFreshInstallLandsAtV2(string dbPath)
    {
        Console.WriteLine("== fresh install bootstraps at v2 ==");
        File.Delete(dbPath);
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using var connection = factory.CreateConnection();

        Check(GetUserVersion(connection) == SqliteConnectionFactory.CurrentSchemaVersion, "fresh db reaches the current user_version without running numbered steps");

        var columns = ReadColumnNames(connection, "projects");
        Check(columns.Contains("source_id") && columns.Contains("site_project_id"), "fresh projects table already carries the v2 columns");
        Check(columns.Contains("client_meta"), "fresh projects table carries the v5 client_meta column");
        Check(columns.Contains("project_type") && columns.Contains("renewal_period"),
            "fresh projects table carries the v9 project_type + renewal_period columns");
        Check(columns.Contains("enrichment_error") && columns.Contains("enrichment_error_at"),
            "fresh projects table carries the v10 enrichment_error + enrichment_error_at columns");
        Check(SingleScalar(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name IN ('trg_projects_enriched_contract_ins', 'trg_projects_enriched_contract_upd');") == 2,
            "fresh projects table carries the v11 enriched-contract triggers");
        var backlogColumns = ReadColumnNames(connection, "discovery_backlog");
        Check(backlogColumns.Contains("status") && backlogColumns.Contains("last_error_code") && backlogColumns.Contains("last_error_at"),
            "fresh discovery_backlog table carries durable outcome columns");

        // A fresh-schema projects table declares source_id NOT NULL without a DEFAULT, so a
        // source-blind insert must fail (v1's bare insert can no longer sneak through).
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO projects (project_id, title, url, discovered_at) VALUES (1, 't', 'u', 'now');";
            command.ExecuteNonQuery();
            Check(false, "insert without source_id rejected on fresh schema");
        }
        catch (SqliteException)
        {
            Check(true, "insert without source_id rejected on fresh schema");
        }
    }

    private static void TestCrossSourceCollision(string dbPath)
    {
        Console.WriteLine("== composite identity across sources ==");
        var mostaql = new StubDescriptor(SourceId.Mostaql, 0);
        var nafezly = new StubDescriptor(SourceId.From(PlainString.From("nafezly")), 1_000_000);
        var registry = new SourceRegistry([mostaql, nafezly]);

        var keyA = new SourceProjectId(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(101)));
        var keyB = new SourceProjectId(SourceId.From(PlainString.From("nafezly")), SiteProjectId.From(PlainLong.From(101)));
        var internalA = registry.ToInternalProjectId(keyA).Primitive.Value;
        var internalB = registry.ToInternalProjectId(keyB).Primitive.Value;

        Check(internalA == 101, "mostaql band 0 keeps site id as internal id (v1 rows untouched)");
        Check(internalA != internalB, $"colliding site ids map to distinct internal ids ({internalA} vs {internalB})");
        Check(registry.FromInternalProjectId(SourceId.Mostaql, InternalProjectId.From(PlainLong.From(internalA))) == keyA, "round-trip mostaql");
        Check(registry.FromInternalProjectId(nafezly.Id, InternalProjectId.From(PlainLong.From(internalB))) == keyB, "round-trip nafezly");

        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using var connection = factory.CreateConnection();

        // The migrated (mostaql, 101) row already exists at internal id 101; inserting nafezly's
        // colliding site id 101 must succeed (distinct internal id AND distinct unique-index pair).
        using (var insert = connection.CreateCommand())
        {
            insert.CommandText = """
                INSERT INTO projects (project_id, source_id, site_project_id, title, url, discovered_at)
                VALUES (@id, 'nafezly', 101, 'nafezly project', 'https://nafezly.com/project/101-x', '2026-01-01T00:00:00Z');
                """;
            insert.Parameters.AddWithValue("@id", internalB);
            insert.ExecuteNonQuery();
        }

        Check(SingleScalar(connection, "SELECT COUNT(*) FROM projects WHERE site_project_id = 101;") == 2,
            "same site id stored once per source without collision");

        // The committed-knowledge set (what SqliteCommittedProvider feeds DiffEngine) must treat
        // the two as separate projects - the cross-source suppression bug class this refactor kills.
        var committed = new HashSet<SourceProjectId>();
        using (var query = connection.CreateCommand())
        {
            query.CommandText = "SELECT source_id, project_id FROM projects;";
            using var reader = query.ExecuteReader();
            while (reader.Read())
            {
                committed.Add(registry.FromInternalProjectId(
                    SourceId.From(PlainString.From(reader.GetString(0))),
                    InternalProjectId.From(PlainLong.From(reader.GetInt64(1)))));
            }
        }

        Check(committed.Contains(keyA) && committed.Contains(keyB), "committed set holds both composites distinctly");

        // Re-inserting (mostaql, 101) under a different internal id must hit the composite unique
        // index - the (source_id, site_project_id) pair is the real identity.
        try
        {
            using var dup = connection.CreateCommand();
            dup.CommandText = "INSERT INTO projects (project_id, source_id, site_project_id, title, url, discovered_at) VALUES (999999, 'mostaql', 101, 'dup', 'u', 'now');";
            dup.ExecuteNonQuery();
            Check(false, "duplicate (mostaql, 101) rejected by ux_projects_source_site");
        }
        catch (SqliteException)
        {
            Check(true, "duplicate (mostaql, 101) rejected by ux_projects_source_site");
        }
    }

    // ---------------------------------------------------------------- fixtures

    /// <summary>
    /// Nafezly-band coexistence (contract §11, A3): drives the REAL nafezly internal-id band
    /// (1_000_000_000_000, <c>NafezlySource.InternalIdBand</c>) against a fresh production schema and
    /// inserts a mostaql row and a nafezly row that share the SAME site id (101) through raw SQL that
    /// mirrors the repository's columns. Asserts the composite identity guarantees each layer relies
    /// on: disjoint internal ids, the per-source composite UNIQUE indexes on projects/owners, the
    /// composite discovery_backlog key, and <see cref="SourceRegistry.FromInternalId"/> round-tripping
    /// both sources back to their (source, site id) composite. Unlike <see cref="TestCrossSourceCollision"/>
    /// (a toy 1_000_000 band on the migrated v1 db), this exercises the exact band nafezly ships with.
    /// </summary>
    private static void TestNafezlyBandCoexistence(string dbPath)
    {
        Console.WriteLine("== nafezly real-band coexistence ==");
        File.Delete(dbPath);
        const long nafezlyBand = 1_000_000_000_000;
        const long sharedSiteId = 101;

        var registry = new SourceRegistry([new StubDescriptor(SourceId.Mostaql, 0), new StubDescriptor(SourceId.From(PlainString.From("nafezly")), nafezlyBand)]);
        var mostaqlKey = new SourceProjectId(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(sharedSiteId)));
        var nafezlyKey = new SourceProjectId(SourceId.From(PlainString.From("nafezly")), SiteProjectId.From(PlainLong.From(sharedSiteId)));
        var mostaqlInternal = registry.ToInternalProjectId(mostaqlKey).Primitive.Value;
        var nafezlyInternal = registry.ToInternalProjectId(nafezlyKey).Primitive.Value;

        Check(mostaqlInternal == sharedSiteId, "mostaql band 0 keeps site id as internal id");
        Check(nafezlyInternal == nafezlyBand + sharedSiteId, $"nafezly band maps site {sharedSiteId} to {nafezlyBand + sharedSiteId} (got {nafezlyInternal})");
        Check(mostaqlInternal != nafezlyInternal, "identical site ids never share an internal id across sources");

        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using var connection = factory.CreateConnection();

        // Two projects, SAME site id 101, distinct source — inserted the way ProjectRepository would
        // (source_id + site_project_id + internal project_id all present).
        using (var insert = connection.CreateCommand())
        {
            insert.CommandText = """
                INSERT INTO projects (project_id, source_id, site_project_id, title, url, discovered_at, enrichment_status)
                VALUES
                    (@mostaqlId, 'mostaql', @site, 'mostaql 101', 'https://mostaql.com/project/101-x', '2026-10-21T10:00:00Z', 'Pending'),
                    (@nafezlyId, 'nafezly', @site, 'nafezly 101', 'https://nafezly.com/project/101-x', '2026-10-21T10:00:00Z', 'Pending');
                """;
            insert.Parameters.AddWithValue("@mostaqlId", mostaqlInternal);
            insert.Parameters.AddWithValue("@nafezlyId", nafezlyInternal);
            insert.Parameters.AddWithValue("@site", sharedSiteId);
            insert.ExecuteNonQuery();
        }

        Check(SingleScalar(connection, "SELECT COUNT(*) FROM projects WHERE site_project_id = 101;") == 2,
            "composite (source_id, site_project_id) stores the same site id once per source");
        Check(SingleScalar(connection, "SELECT COUNT(*) FROM projects WHERE source_id = 'nafezly' AND project_id = 1000000000101;") == 1,
            "nafezly row keyed at the real-band internal id");

        // A second (nafezly, 101) must be rejected by ux_projects_source_site — the pair, not the
        // internal id, is the real identity.
        var dupProjectSql = """
            INSERT INTO projects (project_id, source_id, site_project_id, title, url, discovered_at, enrichment_status)
            VALUES (987654321, 'nafezly', 101, 'dup', 'u', 'now', 'Pending');
            """;
        Check(InsertRejected(connection, dupProjectSql), "duplicate (nafezly, 101) rejected by ux_projects_source_site");

        // Owners are keyed by a band-differentiated INTERNAL owner id (mostaql 900, nafezly band+900).
        // The v7 composite primary key makes the band scheme a convenience rather than the only guard:
        // two sources may store the same numeric owner_id without overwriting each other, and a re-insert
        // of the same (source, owner) pair is still rejected.
        using (var owners = connection.CreateCommand())
        {
            owners.CommandText = """
                INSERT INTO owners (owner_id, source_id, name, last_seen_at)
                VALUES (900, 'mostaql', 'م', '2026-10-21T10:00:00Z'), (@nafezlyOwnerId, 'nafezly', 'ن', '2026-10-21T10:00:00Z');
                """;
            owners.Parameters.AddWithValue("@nafezlyOwnerId", nafezlyBand + 900);
            owners.ExecuteNonQuery();
        }

        Check(SingleScalar(connection, "SELECT COUNT(*) FROM owners;") == 2,
            "band-differentiated owner ids coexist across sources");
        var dupOwnerSql = """
            INSERT INTO owners (owner_id, source_id, name, last_seen_at) VALUES (1000000000900, 'nafezly', 'dup', '2026-10-21T10:00:00Z');
            """;
        Check(InsertRejected(connection, dupOwnerSql), "re-insert of (nafezly, band owner id) rejected by the composite owner key");

        using (var collision = connection.CreateCommand())
        {
            collision.CommandText = """
                INSERT INTO owners (owner_id, source_id, name, last_seen_at)
                VALUES (900, 'nafezly', 'ن', '2026-10-21T10:00:00Z');
                """;
            collision.ExecuteNonQuery();
        }

        Check(SingleScalar(connection, "SELECT COUNT(*) FROM owners WHERE owner_id = 900;") == 2,
            "the same numeric owner id from two sources is stored twice instead of overwriting");
        Check(SingleScalar(connection, "SELECT COUNT(*) FROM owners WHERE source_id = 'mostaql' AND owner_id = 900;") == 1,
            "the mostaql owner row survived the nafezly numeric collision");
        Check(InsertRejected(connection, """
            INSERT INTO owners (owner_id, source_id, name, last_seen_at) VALUES (900, 'nafezly', 'dup', '2026-10-21T10:00:00Z');
            """), "re-insert of (nafezly, 900) rejected by the composite owner key");

        // Discovery backlog is keyed (source_id, project_id) — internal ids differ, both survive; a
        // re-enqueue of the same composite is rejected by the composite primary key.
        using (var backlog = connection.CreateCommand())
        {
            backlog.CommandText = """
                INSERT INTO discovery_backlog (source_id, project_id, retry_count)
                VALUES ('mostaql', @mid, 0), ('nafezly', @nid, 0);
                """;
            backlog.Parameters.AddWithValue("@mid", mostaqlInternal);
            backlog.Parameters.AddWithValue("@nid", nafezlyInternal);
            backlog.ExecuteNonQuery();
        }

        Check(SingleScalar(connection, "SELECT COUNT(*) FROM discovery_backlog;") == 2, "backlog holds both sources' rows under its composite key");
        var dupBacklogSql = """
            INSERT INTO discovery_backlog (source_id, project_id) VALUES ('nafezly', 1000000000101);
            """;
        Check(InsertRejected(connection, dupBacklogSql), "re-enqueue of (nafezly, band-internal id) rejected by composite PK");

        // FromInternalId round-trips every stored row back to its (source, site id) composite.
        var roundTripped = new HashSet<SourceProjectId>();
        using (var query = connection.CreateCommand())
        {
            query.CommandText = "SELECT source_id, project_id FROM projects;";
            using var reader = query.ExecuteReader();
            while (reader.Read())
            {
                roundTripped.Add(registry.FromInternalProjectId(
                    SourceId.From(PlainString.From(reader.GetString(0))),
                    InternalProjectId.From(PlainLong.From(reader.GetInt64(1)))));
            }
        }

        Check(roundTripped.Contains(mostaqlKey) && roundTripped.Contains(nafezlyKey),
            "FromInternalId resolves both colliding site ids back to their distinct composites");
    }

    /// <summary>True when the statement throws a SqliteException (i.e. a constraint rejected it).</summary>
    private static bool InsertRejected(SqliteConnection connection, string sql)
    {
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
            return false;
        }
        catch (SqliteException)
        {
            return true;
        }
    }

    /// <summary>
    /// B4: an existing database sitting exactly at v3 (source-identity schema, no
    /// <c>executor_name</c>) upgrading one step to v4. Asserts the additive ALTER ran, the column
    /// exists, every pre-existing row survived untouched, and a second launch is a clean no-op.
    /// Uses a throwaway temp DB (never a live user file).
    /// </summary>
    private static void TestV3ToV4ExecutorUpgrade(string dbPath)
    {
        Console.WriteLine("== v3 -> v4 executor-column upgrade ==");
        File.Delete(dbPath);
        BuildV3Database(dbPath);

        var beforeIds = ReadIds(dbPath, "projects", "project_id");
        var beforeCounts = ReadCounts(dbPath);

        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (var connection = factory.CreateConnection())
        {
            Check(GetUserVersion(connection) == SqliteConnectionFactory.CurrentSchemaVersion, "user_version advanced 3 -> 4 -> 5 -> 6 -> 7 -> current");
            Check(ReadColumnNames(connection, "projects").Contains("executor_name"), "projects gained executor_name column");
            Check(ReadColumnNames(connection, "projects").Contains("client_meta"), "projects gained client_meta column");

            // The pre-existing rows must be byte-preserved: same ids, same counts, same source split.
            var afterIds = ReadIds(dbPath, "projects", "project_id");
            Check(beforeIds.SequenceEqual(afterIds), "project rowids unchanged by the ALTER");

            var afterCounts = ReadCounts(dbPath);
            foreach (var (table, before) in beforeCounts)
            {
                Check(afterCounts[table] == before, $"{table} row count unchanged ({before} -> {afterCounts[table]})");
            }

            // executor_name is nullable: existing rows read back NULL, not ''.
            Check(SingleScalar(connection, "SELECT COUNT(*) FROM projects WHERE executor_name IS NULL;")
                    == SingleScalar(connection, "SELECT COUNT(*) FROM projects;"),
                "all pre-existing rows have a NULL executor_name");
        }

        // Idempotent re-run: a brand-new factory against the already-v4 file must neither re-ALTER
        // nor error (the ALTER would otherwise throw duplicate-column).
        var factory2 = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (var connection2 = factory2.CreateConnection())
        {
            Check(GetUserVersion(connection2) == SqliteConnectionFactory.CurrentSchemaVersion, "user_version stays at the current version on re-run");
        }

        var afterCounts2 = ReadCounts(dbPath);
        foreach (var (table, before) in beforeCounts)
        {
            Check(afterCounts2[table] == before, $"{table} row count unchanged on re-run ({before} -> {afterCounts2[table]})");
        }
    }

    /// <summary>
    /// B4: a fresh install lands directly at v4 (via <c>InitialSchemaSql</c>) already carrying the
    /// <c>executor_name</c> column, so brand-new databases never replay the numbered steps.
    /// </summary>
    private static void TestFreshInstallHasExecutorColumn(string dbPath)
    {
        Console.WriteLine("== fresh install v4 carries executor_name ==");
        File.Delete(dbPath);
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using var connection = factory.CreateConnection();

        Check(GetUserVersion(connection) == SqliteConnectionFactory.CurrentSchemaVersion, "fresh db lands at the current schema version");
        Check(ReadColumnNames(connection, "projects").Contains("executor_name"), "fresh projects table already carries executor_name");
        Check(ReadColumnNames(connection, "projects").Contains("client_meta"), "fresh projects table already carries client_meta");
        Check(ReadColumnNames(connection, "projects").Contains("project_type")
                && ReadColumnNames(connection, "projects").Contains("renewal_period"),
            "fresh projects table already carries project_type + renewal_period");
        Check(ReadColumnNames(connection, "projects").Contains("enrichment_error")
                && ReadColumnNames(connection, "projects").Contains("enrichment_error_at"),
            "fresh projects table already carries enrichment_error + enrichment_error_at");
        Check(ReadColumnNames(connection, "discovery_backlog").Contains("status"), "fresh backlog table already carries status");
    }

    private static void TestV5ToV6BacklogOutcomeUpgrade(string dbPath)
    {
        Console.WriteLine("== v5 -> v6 durable backlog outcome upgrade ==");
        File.Delete(dbPath);

        var current = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (current.CreateConnection()) { }

        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString()))
        {
            connection.Open();
            Exec(connection, """
                -- A real v5 database predates the v11 contract triggers; drop them first so the
                -- column removals below mimic the historical shape (the triggers reference
                -- renewal_period, which does not exist yet at v5).
                DROP TRIGGER IF EXISTS trg_projects_enriched_contract_ins;
                DROP TRIGGER IF EXISTS trg_projects_enriched_contract_upd;
                ALTER TABLE discovery_backlog DROP COLUMN status;
                ALTER TABLE discovery_backlog DROP COLUMN last_error_code;
                ALTER TABLE discovery_backlog DROP COLUMN last_error_at;
                -- A real v5 database predates schema steps 9 and 10, so its projects table lacks
                -- the columns the current bootstrap already carries.
                ALTER TABLE projects DROP COLUMN project_type;
                ALTER TABLE projects DROP COLUMN renewal_period;
                ALTER TABLE projects DROP COLUMN enrichment_error;
                ALTER TABLE projects DROP COLUMN enrichment_error_at;
                -- A real v5 database also predates v13: strip the profile identity columns and the
                -- saved_projects table so replaying 0013 exercises the real ALTER/CREATE path.
                ALTER TABLE user_profile DROP COLUMN display_name;
                ALTER TABLE user_profile DROP COLUMN headline;
                ALTER TABLE user_profile DROP COLUMN bio;
                DROP TABLE IF EXISTS saved_projects;
                -- A real v5 database predates v14 too: the v8 competitor tables must be dropped
                -- outright so replaying 0008 recreates their original (unnormalized) shapes,
                -- projects regains is_unread, and the v14-only tables disappear.
                DROP TABLE IF EXISTS user_profile_missing_fields;
                DROP TABLE IF EXISTS project_read_state;
                DROP TABLE IF EXISTS user_profile;
                DROP TABLE IF EXISTS user_profile_tags;
                DROP TABLE IF EXISTS profile_snapshots;
                DROP TABLE IF EXISTS performers;
                DROP TABLE IF EXISTS project_bidders;
                DROP TABLE IF EXISTS user_bids;
                ALTER TABLE projects ADD COLUMN is_unread INTEGER NOT NULL DEFAULT 1;
                INSERT INTO discovery_backlog (source_id, project_id, retry_count)
                VALUES ('mostaql', 7001, 2);
                PRAGMA user_version = 5;
                """);
        }

        var upgraded = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (var connection = upgraded.CreateConnection())
        {
            Check(GetUserVersion(connection) == CurrentSchemaVersion, "v5 database upgraded to the current version");
            var columns = ReadColumnNames(connection, "discovery_backlog");
            Check(columns.Contains("status") && columns.Contains("last_error_code") && columns.Contains("last_error_at"),
                "v6 backlog outcome columns exist");
            Check(ReadColumnNames(connection, "projects").Contains("project_type")
                    && ReadColumnNames(connection, "projects").Contains("renewal_period"),
                "v9 project_type + renewal_period columns exist after upgrade");
            Check(ReadColumnNames(connection, "projects").Contains("enrichment_error")
                    && ReadColumnNames(connection, "projects").Contains("enrichment_error_at"),
                "v10 enrichment_error + enrichment_error_at columns exist after upgrade");
            using (var statusCommand = connection.CreateCommand())
            {
                statusCommand.CommandText = "SELECT status FROM discovery_backlog WHERE project_id = 7001;";
                Check((string?)statusCommand.ExecuteScalar() == "pending", "existing backlog work remains pending");
            }
            Check(SingleScalar(connection, "SELECT retry_count FROM discovery_backlog WHERE project_id = 7001;") == 2,
                "existing retry count is preserved");
        }

        var rerun = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (var connection = rerun.CreateConnection())
        {
            Check(GetUserVersion(connection) == CurrentSchemaVersion, "the v6 and v7 steps are idempotent on re-run");
        }
    }

    /// <summary>
    /// Builds a database sitting exactly at the v13 schema (pre-3NF): the v14 column set minus
    /// the normalized tables, seeded with the exact shapes 0014 must transform — a read/unread
    /// mix on <c>projects.is_unread</c>, duplicate <c>project_skills</c> rows, bidder
    /// <c>display_name</c> values with no performers rows, <c>user_bids</c> carrying transitive
    /// title/category, and <c>user_profile.completeness_missing_json</c> holding valid, invalid,
    /// and NULL payloads.
    /// </summary>
    private static void BuildV13Database(string dbPath)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString());
        connection.Open();

        Exec(connection, V13SchemaSql);
        Exec(connection, """
            -- 10 projects: even ids read (is_unread = 0), odd ids unread (is_unread = 1).
            INSERT INTO projects
                (project_id, source_id, site_project_id, title, url, client_name, client_meta,
                 publish_time_number, publish_time_text, proposal_count, proposal_count_text,
                 description, budget, project_type, renewal_period, delivery_days, project_status,
                 executor_name, owner_id, is_unread, enrichment_status, enrichment_error,
                 enrichment_error_at, discovered_at, enriched_at)
            VALUES
                (201, 'mostaql', 201, 'read one',   'https://mostaql.com/project/201-x', 'Client A', NULL, 1, 'now', 3, '3', 'desc', '$100', 'fixed', NULL, 10, 'Open', 'Exec', 9001, 0, 'Enriched', NULL, NULL, '2026-10-01T10:00:00Z', '2026-10-01T11:00:00Z'),
                (202, 'mostaql', 202, 'unread two', 'https://mostaql.com/project/202-x', 'Client B', NULL, 2, 'now', 5, '5', 'desc', '$200', 'fixed', NULL, 20, 'Open', 'Exec', 9002, 1, 'Pending',  NULL, NULL, '2026-10-02T10:00:00Z', NULL),
                (203, 'mostaql', 203, 'read three',  'https://mostaql.com/project/203-x', 'Client C', NULL, 3, 'now', 7, '7', 'desc', '$300', 'fixed', NULL, 30, 'Open', 'Exec', 9003, 0, 'Enriched', NULL, NULL, '2026-10-03T10:00:00Z', '2026-10-03T11:00:00Z'),
                (204, 'mostaql', 204, 'unread four', 'https://mostaql.com/project/204-x', 'Client D', NULL, 4, 'now', 9, '9', 'desc', '$400', 'fixed', NULL, 40, 'Open', 'Exec', 9004, 1, 'Pending',  NULL, NULL, '2026-10-04T10:00:00Z', NULL),
                (205, 'mostaql', 205, 'read five',   'https://mostaql.com/project/205-x', 'Client E', NULL, 5, 'now', 11, '11', 'desc', '$500', 'fixed', NULL, 50, 'Open', 'Exec', 9005, 0, 'Enriched', NULL, NULL, '2026-10-05T10:00:00Z', '2026-10-05T11:00:00Z'),
                (206, 'mostaql', 206, 'unread six',  'https://mostaql.com/project/206-x', 'Client F', NULL, 6, 'now', 13, '13', 'desc', '$600', 'fixed', NULL, 60, 'Open', 'Exec', 9006, 1, 'Pending',  NULL, NULL, '2026-10-06T10:00:00Z', NULL),
                (207, 'mostaql', 207, 'read seven',  'https://mostaql.com/project/207-x', 'Client G', NULL, 7, 'now', 15, '15', 'desc', '$700', 'fixed', NULL, 70, 'Open', 'Exec', 9007, 0, 'Enriched', NULL, NULL, '2026-10-07T10:00:00Z', '2026-10-07T11:00:00Z'),
                (208, 'mostaql', 208, 'unread eight', 'https://mostaql.com/project/208-x', 'Client H', NULL, 8, 'now', 17, '17', 'desc', '$800', 'fixed', NULL, 80, 'Open', 'Exec', 9008, 1, 'Pending',  NULL, NULL, '2026-10-08T10:00:00Z', NULL),
                (209, 'mostaql', 209, 'read nine',   'https://mostaql.com/project/209-x', 'Client I', NULL, 9, 'now', 19, '19', 'desc', '$900', 'fixed', NULL, 90, 'Open', 'Exec', 9009, 0, 'Enriched', NULL, NULL, '2026-10-09T10:00:00Z', '2026-10-09T11:00:00Z'),
                (210, 'mostaql', 210, 'unread ten',  'https://mostaql.com/project/210-x', 'Client J', NULL, 10, 'now', 21, '21', 'desc', '$1000', 'fixed', NULL, 100, 'Open', 'Exec', 9010, 1, 'Pending',  NULL, NULL, '2026-10-10T10:00:00Z', NULL);

            -- Duplicate legacy skill rows collapse under the new (project_id, name) PK.
            INSERT INTO project_skills (project_id, name, url) VALUES
                (201, 'تصميم', NULL), (201, 'تصميم', NULL), (201, 'برمجة', 'https://example.invalid/s/1'),
                (202, 'كتابة', NULL);

            -- Bidder display_name exists only on project_bidders pre-v14; performers is empty,
            -- so the migration must backfill performers before enforcing the new FK.
            INSERT INTO project_bidders
                (source_id, site_project_id, performer_key, display_name, bid_amount, bid_text,
                 delivered_days, state, seen_at)
            VALUES
                ('mostaql', 201, 'perf-a', 'Alice', 100.0, 'proposal a', 10, 'submitted', '2026-10-02T00:00:00Z'),
                ('mostaql', 201, 'perf-b', 'Bob',   200.0, 'proposal b', 20, 'submitted', '2026-10-02T01:00:00Z'),
                ('mostaql', 203, 'perf-a', 'Alice', 300.0, 'proposal c', 30, 'awarded',   '2026-10-04T00:00:00Z');

            -- user_bids carries transitive project_title/category pre-v14; one row references a
            -- project that no longer exists (historical prune) — reads must tolerate the miss.
            INSERT INTO user_bids
                (source_id, site_project_id, my_bid_amount, agreed_deal_price, outcome,
                 project_title, category, delivered_days, bid_created_at, awarded_at)
            VALUES
                ('mostaql', 201, 150.0, 150.0, 'won',     'read one',   'Development', 10, '2026-10-03T00:00:00Z', '2026-10-05T00:00:00Z'),
                ('mostaql', 202, 250.0, NULL,  'pending', 'unread two', 'Design',      20, '2026-10-04T00:00:00Z', NULL),
                ('mostaql', 999, 999.0, NULL,  'lost',    'pruned',      'Other',       30, '2026-09-01T00:00:00Z', NULL);

            INSERT INTO user_profile
                (source_id, username, display_name, headline, bio, target_band, availability,
                 usual_speed_days, completeness_missing_json, updated_at)
            VALUES
                ('mostaql', 'dev-user', 'Dev', 'Headline', 'Bio', 'small', 'available', 5, '["bio","headline"]', '2026-10-01T00:00:00Z'),
                ('nafezly', 'nf-user',  'NF',   NULL,        NULL,   NULL,    NULL,        NULL, 'not-json-at-all', '2026-10-01T00:00:00Z'),
                ('demo',     'demo-user', 'Demo',  NULL,        NULL,   NULL,    NULL,        NULL, NULL,               '2026-10-01T00:00:00Z');
            """);
        Exec(connection, "PRAGMA user_version = 13;");
    }

    /// <summary>The v13 (pre-3NF) shape of every table 0014 touches, plus the FTS table
    /// <c>CoreSchemaModule.OnAfterApply</c> rebuilds after the step runs.</summary>
    private const string V13SchemaSql = """
        CREATE TABLE IF NOT EXISTS projects (
            project_id INTEGER PRIMARY KEY,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            title TEXT NOT NULL,
            url TEXT NOT NULL,
            client_name TEXT,
            client_meta TEXT,
            publish_time_number INTEGER,
            publish_time_text TEXT,
            proposal_count INTEGER,
            proposal_count_text TEXT,
            description TEXT,
            budget TEXT,
            project_type TEXT,
            renewal_period TEXT,
            delivery_days INTEGER,
            project_status TEXT,
            executor_name TEXT,
            owner_id INTEGER,
            is_unread INTEGER NOT NULL DEFAULT 1,
            enrichment_status TEXT NOT NULL DEFAULT 'Pending',
            enrichment_error TEXT,
            enrichment_error_at TEXT,
            discovered_at TEXT NOT NULL,
            enriched_at TEXT
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ux_projects_source_site ON projects(source_id, site_project_id);

        CREATE TABLE IF NOT EXISTS project_skills (
            project_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            url TEXT,
            FOREIGN KEY (project_id) REFERENCES projects (project_id)
        );

        CREATE TABLE IF NOT EXISTS assets (
            asset_id INTEGER PRIMARY KEY AUTOINCREMENT,
            project_id INTEGER NOT NULL,
            file_name TEXT NOT NULL,
            url TEXT,
            raw_url TEXT,
            local_path TEXT,
            size_bytes INTEGER,
            extension TEXT,
            requires_auth INTEGER NOT NULL DEFAULT 0,
            size_text TEXT,
            FOREIGN KEY (project_id) REFERENCES projects (project_id)
        );

        CREATE TABLE IF NOT EXISTS performers (
            source_id TEXT NOT NULL,
            performer_key TEXT NOT NULL,
            display_name TEXT,
            profile_url TEXT,
            avatar_url TEXT,
            rating REAL,
            completed_projects_count INTEGER,
            completion_rate REAL,
            live_presence TEXT,
            last_seen_at TEXT,
            fields_json TEXT,
            PRIMARY KEY (source_id, performer_key)
        );

        CREATE TABLE IF NOT EXISTS project_bidders (
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            performer_key TEXT NOT NULL,
            display_name TEXT,
            bid_amount REAL,
            bid_text TEXT,
            delivered_days INTEGER,
            state TEXT,
            seen_at TEXT NOT NULL DEFAULT (datetime('now')),
            PRIMARY KEY (source_id, site_project_id, performer_key)
        );

        CREATE TABLE IF NOT EXISTS user_bids (
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            my_bid_amount REAL,
            agreed_deal_price REAL,
            outcome TEXT,
            project_title TEXT,
            category TEXT,
            delivered_days INTEGER,
            bid_created_at TEXT,
            awarded_at TEXT,
            PRIMARY KEY (source_id, site_project_id)
        );

        CREATE TABLE IF NOT EXISTS user_profile (
            source_id TEXT NOT NULL,
            username TEXT,
            display_name TEXT,
            headline TEXT,
            bio TEXT,
            target_band TEXT,
            availability TEXT,
            usual_speed_days INTEGER,
            completeness_missing_json TEXT,
            updated_at TEXT NOT NULL DEFAULT (datetime('now')),
            PRIMARY KEY (source_id)
        );

        CREATE VIRTUAL TABLE IF NOT EXISTS projects_fts USING fts5(
            project_id UNINDEXED,
            title,
            description,
            skills,
            tokenize = 'unicode61 remove_diacritics 2'
        );
        """;

    private static void TestV13ToV14ThreeNFNormalization(string dbPath)
    {
        Console.WriteLine("== v13 -> v14 3NF normalization upgrade ==");
        File.Delete(dbPath);
        BuildV13Database(dbPath);

        var upgraded = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (var connection = upgraded.CreateConnection())
        {
            Check(GetUserVersion(connection) == CurrentSchemaVersion, "v13 database upgraded to the current version");

            var projectColumns = ReadColumnNames(connection, "projects");
            Check(!projectColumns.Contains("is_unread"), "projects no longer carries is_unread");
            // v16 adds the seven medallion columns (budget/duration/client
            // shapes + bounds + bronze sync stamp) on top of the v14 shape.
            Check(projectColumns.Count == 31, $"projects holds the 31-column v16 shape (got {projectColumns.Count})");
            Check(projectColumns.Contains("budget_shape") && projectColumns.Contains("client_identity_state")
                    && projectColumns.Contains("bronze_synced_at_utc"),
                "v16 medallion shape columns present");
            Check(ReadColumnNames(connection, "project_bidders").Contains("performer_key")
                    && !ReadColumnNames(connection, "project_bidders").Contains("display_name"),
                "project_bidders dropped display_name");
            var bidColumns = ReadColumnNames(connection, "user_bids");
            Check(!bidColumns.Contains("project_title") && !bidColumns.Contains("category"),
                "user_bids dropped project_title/category");
            var profileColumns = ReadColumnNames(connection, "user_profile");
            Check(!profileColumns.Contains("completeness_missing_json"),
                "user_profile dropped completeness_missing_json");

            // Read-state backfill: exactly the 5 is_unread = 0 projects gained a row.
            Check(SingleScalar(connection, "SELECT COUNT(*) FROM project_read_state;") == 5,
                "project_read_state backfilled exactly the read projects");
            Check(SingleScalar(connection,
                    "SELECT COUNT(*) FROM project_read_state WHERE source_id = 'mostaql' AND site_project_id = 201 AND read_at_utc = '2026-10-01T11:00:00Z';") == 1,
                "read_at_utc prefers enriched_at over discovered_at");
            Check(SingleScalar(connection, """
                    SELECT COUNT(*) FROM projects p
                    LEFT JOIN project_read_state prs
                      ON prs.source_id = p.source_id AND prs.site_project_id = p.site_project_id
                    WHERE prs.site_project_id IS NULL;
                    """) == 5,
                "five projects remain unread (no read-state row)");

            // project_skills: PK dedupes the doubled (201, 'تصميم') row.
            Check(SingleScalar(connection, "SELECT COUNT(*) FROM project_skills;") == 3,
                "duplicate project_skills rows collapsed under the new PK");
            Check(SingleScalar(connection,
                    "SELECT COUNT(*) FROM pragma_table_info('project_skills') WHERE pk > 0;") == 2,
                "project_skills PRIMARY KEY is (project_id, name)");

            // performers backfilled from bidder display_name before the FK was enforced.
            Check(SingleScalar(connection,
                    "SELECT COUNT(*) FROM performers WHERE source_id = 'mostaql' AND performer_key = 'perf-a' AND display_name = 'Alice';") == 1,
                "performers backfilled display_name from project_bidders");
            Check(SingleScalar(connection, "SELECT COUNT(*) FROM project_bidders;") == 3,
                "all bidder rows preserved");

            // user_bids rebuilt without the transitive columns; every row survived.
            Check(SingleScalar(connection, "SELECT COUNT(*) FROM user_bids;") == 3,
                "all user_bids rows preserved");

            // completeness_missing_json exploded; invalid JSON and NULL produced zero rows, no crash.
            Check(SingleScalar(connection,
                    "SELECT COUNT(*) FROM user_profile_missing_fields WHERE source_id = 'mostaql' AND field_key IN ('bio','headline');") == 2,
                "valid JSON array exploded into missing-field rows");
            Check(SingleScalar(connection,
                    "SELECT COUNT(*) FROM user_profile_missing_fields WHERE source_id IN ('nafezly','demo');") == 0,
                "invalid JSON and NULL produced no missing-field rows");

            // New indexes + recreated contract/url triggers.
            var projectIndexes = ReadIndexNames(connection, "projects");
            Check(projectIndexes.Contains("ix_projects_source_id_project_id"),
                "ix_projects_source_id_project_id exists");
            Check(ReadIndexNames(connection, "project_skills").Contains("ix_project_skills_project_id"),
                "ix_project_skills_project_id exists");
            // v16: the rigid v14 contract/url triggers are replaced by the
            // shape-consistent medallion set; URL shape checks moved to Bronze.
            Check(SingleScalar(connection,
                    "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name IN ('trg_projects_budget_bounds_ins','trg_projects_budget_bounds_upd','trg_projects_budget_bounds_order_ins','trg_projects_budget_bounds_order_upd','trg_projects_duration_bucket_ins','trg_projects_duration_bucket_upd','trg_projects_duration_unset_ins','trg_projects_duration_unset_upd','trg_projects_client_identity_ins','trg_projects_client_identity_upd','trg_projects_budget_shape_text_ins','trg_projects_budget_shape_text_upd','trg_projects_enriched_contract_ins','trg_projects_enriched_contract_upd');") == 14,
                "all fourteen medallion projects triggers present after the rebuild");
            Check(SingleScalar(connection,
                    "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name IN ('trg_projects_url_shape_ins','trg_projects_url_shape_upd');") == 0,
                "url shape triggers moved out of Core into source Bronze schemas");

            // The runner's contract: FK enforcement restored and zero violations after rebuilds.
            Check(SingleScalar(connection, "PRAGMA foreign_keys;") == 1,
                "PRAGMA foreign_keys restored to ON after the migration");
            Check(SingleScalar(connection, "SELECT COUNT(*) FROM pragma_foreign_key_check;") == 0,
                "PRAGMA foreign_key_check reports zero violations");
        }

        // Fresh-install parity: the bootstrap must land the identical v14 shape.
        var freshPath = dbPath + ".fresh";
        File.Delete(freshPath);
        var fresh = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(freshPath)));
        using (var freshConnection = fresh.CreateConnection())
        {
            foreach (var table in new[]
                     {
                         "projects", "project_read_state", "project_skills", "project_bidders",
                         "user_bids", "user_profile", "user_profile_missing_fields",
                     })
            {
                using var upgradedConnection = upgraded.CreateConnection();
                var upgradedCols = ReadColumnNames(upgradedConnection, table);
                var freshCols = ReadColumnNames(freshConnection, table);
                Check(upgradedCols.SetEquals(freshCols),
                    $"fresh install matches upgraded schema for {table}");
            }
        }
    }

    /// <summary>
    /// Builds a genuine historical v15 database (no v16 shape columns, carrying
    /// the rigid v11/v14 enriched-contract triggers and v12 URL triggers),
    /// seeds enriched legacy rows with the retired 'Elharefa client' and
    /// 'Upwork client' fabrications, and proves 0016 drops the old triggers
    /// before backfilling so the upgrade succeeds cleanly.
    /// </summary>
    private static void TestV15ToV16MedallionUpgrade(string dbPath)
    {
        Console.WriteLine("== v15 -> v16 medallion upgrade (legacy fabricated client names) ==");
        File.Delete(dbPath);
        using (var raw = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString()))
        {
            raw.Open();
            Exec(raw, V15SchemaSql);
            Exec(raw, """
                INSERT INTO projects
                    (project_id, source_id, site_project_id, title, url, client_name,
                     description, budget, delivery_days, renewal_period, project_status,
                     enrichment_status, discovered_at, enriched_at)
                VALUES
                    (3001, 'elharefa', 3001, 'Elharefa job', 'https://www.elharefa.com/jobs/elharefa-job', 'Elharefa client',
                     'desc', '500 - 900 EGP', 14, NULL, 'Open',
                     'Enriched', '2026-11-01T10:00:00Z', '2026-11-01T11:00:00Z'),
                    (4001, 'upwork', 4001, 'Upwork job', 'https://www.upwork.com/jobs/upwork-job_~024001', 'Upwork client',
                     'desc', '$25.00 - $45.00/hr', 30, NULL, 'Open',
                     'Enriched', '2026-11-02T10:00:00Z', '2026-11-02T11:00:00Z'),
                    (5001, 'mostaql', 5001, 'Mostaql named', 'https://mostaql.com/project/5001-named', 'Real Client',
                     'desc', '$100 - $250', 7, NULL, 'Open',
                     'Enriched', '2026-11-03T10:00:00Z', '2026-11-03T11:00:00Z'),
                    (5002, 'mostaql', 5002, 'Mostaql recurring', 'https://mostaql.com/project/5002-rec', 'Real Client',
                     'desc', '$500', NULL, 'monthly', 'Open',
                     'Enriched', '2026-11-04T10:00:00Z', '2026-11-04T11:00:00Z'),
                    (5003, 'mostaql', 5003, 'Mostaql pending', 'https://mostaql.com/project/5003-pend', NULL,
                     NULL, NULL, NULL, NULL, NULL,
                     'Pending', '2026-11-05T10:00:00Z', NULL);
                PRAGMA user_version = 15;
                """);
        }

        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (var connection = factory.CreateConnection())
        {
            Check(GetUserVersion(connection) == CurrentSchemaVersion, "v15 database upgraded cleanly to v16");
            Check(SingleScalar(connection,
                    "SELECT COUNT(*) FROM projects WHERE project_id = 3001 AND client_name IS NULL AND client_identity_state = 'auth_gated';") == 1,
                "legacy 'Elharefa client' cleared to NULL with client_identity_state='auth_gated'");
            Check(SingleScalar(connection,
                    "SELECT COUNT(*) FROM projects WHERE project_id = 4001 AND client_name IS NULL AND client_identity_state = 'anonymous';") == 1,
                "legacy 'Upwork client' cleared to NULL with client_identity_state='anonymous'");
            Check(SingleScalar(connection,
                    "SELECT COUNT(*) FROM projects WHERE project_id = 5001 AND client_name = 'Real Client' AND client_identity_state = 'named' AND duration_shape = 'exact_days';") == 1,
                "real client preserved as 'named' with duration_shape='exact_days'");
            Check(SingleScalar(connection,
                    "SELECT COUNT(*) FROM projects WHERE project_id = 5002 AND duration_shape = 'recurring';") == 1,
                "renewal_period row backfilled to duration_shape='recurring'");
            Check(SingleScalar(connection,
                    "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name IN ('trg_projects_url_shape_ins','trg_projects_url_shape_upd');") == 0,
                "v12 URL shape triggers retired from Core on v15->v16 upgrade");
            Check(SingleScalar(connection, "PRAGMA foreign_keys;") == 1,
                "PRAGMA foreign_keys restored to ON after v15->v16 upgrade");
            Check(SingleScalar(connection, "SELECT COUNT(*) FROM pragma_foreign_key_check;") == 0,
                "zero FK violations after v15->v16 upgrade");
        }

        // Idempotent re-run must remain a no-op.
        var rerun = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (var connection = rerun.CreateConnection())
        {
            Check(GetUserVersion(connection) == CurrentSchemaVersion, "v15->v16 upgrade is idempotent on re-run");
        }
    }

    private const string V15SchemaSql = """
        CREATE TABLE IF NOT EXISTS projects (
            project_id INTEGER PRIMARY KEY,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            title TEXT NOT NULL,
            url TEXT NOT NULL,
            client_name TEXT,
            client_meta TEXT,
            publish_time_number INTEGER,
            publish_time_text TEXT,
            proposal_count INTEGER,
            proposal_count_text TEXT,
            description TEXT,
            budget TEXT,
            project_type TEXT,
            renewal_period TEXT,
            delivery_days INTEGER,
            project_status TEXT,
            executor_name TEXT,
            owner_id INTEGER,
            enrichment_status TEXT NOT NULL DEFAULT 'Pending',
            enrichment_error TEXT,
            enrichment_error_at TEXT,
            discovered_at TEXT NOT NULL,
            enriched_at TEXT
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ux_projects_source_site ON projects(source_id, site_project_id);
        CREATE INDEX IF NOT EXISTS ix_projects_source_id_project_id ON projects(source_id, project_id);

        CREATE TABLE IF NOT EXISTS owners (
            source_id TEXT NOT NULL,
            owner_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            profile_url TEXT,
            avatar_url TEXT,
            rating REAL,
            completed_projects_count INTEGER,
            hiring_rate_percent REAL,
            registered_at TEXT,
            open_projects_count INTEGER,
            in_progress_projects_count INTEGER,
            ongoing_communications_count INTEGER,
            last_seen_at TEXT NOT NULL,
            PRIMARY KEY (source_id, owner_id)
        );

        CREATE TABLE IF NOT EXISTS project_read_state (
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            read_at_utc TEXT NOT NULL,
            PRIMARY KEY (source_id, site_project_id)
        );

        CREATE TABLE IF NOT EXISTS project_skills (
            project_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            url TEXT,
            PRIMARY KEY (project_id, name),
            FOREIGN KEY (project_id) REFERENCES projects (project_id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS assets (
            asset_id INTEGER PRIMARY KEY AUTOINCREMENT,
            project_id INTEGER NOT NULL,
            file_name TEXT NOT NULL,
            url TEXT,
            raw_url TEXT,
            local_path TEXT,
            size_bytes INTEGER,
            extension TEXT,
            requires_auth INTEGER NOT NULL DEFAULT 0,
            size_text TEXT,
            FOREIGN KEY (project_id) REFERENCES projects (project_id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS source_attribute_definitions (
            source_id TEXT NOT NULL,
            attribute_key TEXT NOT NULL,
            section TEXT NOT NULL,
            label TEXT,
            value_kind TEXT NOT NULL,
            unit TEXT,
            PRIMARY KEY (source_id, attribute_key)
        );

        CREATE TABLE IF NOT EXISTS project_attributes (
            project_id INTEGER NOT NULL,
            attribute_key TEXT NOT NULL,
            section TEXT NOT NULL,
            ordinal INTEGER NOT NULL DEFAULT 0 CHECK (ordinal >= 0),
            raw_value TEXT,
            normalized_value TEXT,
            value_kind TEXT NOT NULL,
            unit TEXT,
            captured_at_utc TEXT NOT NULL,
            PRIMARY KEY (project_id, attribute_key, ordinal),
            FOREIGN KEY (project_id) REFERENCES projects (project_id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS owner_attributes (
            source_id TEXT NOT NULL,
            owner_id INTEGER NOT NULL,
            attribute_key TEXT NOT NULL,
            section TEXT NOT NULL,
            ordinal INTEGER NOT NULL DEFAULT 0 CHECK (ordinal >= 0),
            raw_value TEXT,
            normalized_value TEXT,
            value_kind TEXT NOT NULL,
            unit TEXT,
            captured_at_utc TEXT NOT NULL,
            PRIMARY KEY (source_id, owner_id, attribute_key, ordinal),
            FOREIGN KEY (source_id, owner_id) REFERENCES owners (source_id, owner_id) ON DELETE CASCADE,
            FOREIGN KEY (source_id, attribute_key) REFERENCES source_attribute_definitions (source_id, attribute_key)
        );

        CREATE TABLE IF NOT EXISTS discovery_backlog (
            source_id TEXT NOT NULL,
            project_id INTEGER NOT NULL,
            discovered_at DATETIME DEFAULT CURRENT_TIMESTAMP,
            retry_count INTEGER DEFAULT 0,
            status TEXT NOT NULL DEFAULT 'pending',
            last_error_code TEXT,
            last_error_at TEXT,
            PRIMARY KEY (source_id, project_id)
        );

        CREATE VIRTUAL TABLE IF NOT EXISTS projects_fts USING fts5(
            project_id UNINDEXED,
            title,
            description,
            skills,
            tokenize = 'unicode61 remove_diacritics 2'
        );

        CREATE TRIGGER IF NOT EXISTS trg_projects_enriched_contract_ins
        BEFORE INSERT ON projects
        WHEN NEW.enrichment_status = 'Enriched'
         AND (NEW.budget IS NULL
              OR NEW.project_status IS NULL
              OR (NEW.delivery_days IS NULL AND NEW.renewal_period IS NULL)
              OR NEW.client_name IS NULL
              OR NEW.client_name = ''
              OR NEW.enriched_at IS NULL)
        BEGIN
            SELECT RAISE(ABORT, 'projects: Enriched row violates the detail contract');
        END;

        CREATE TRIGGER IF NOT EXISTS trg_projects_enriched_contract_upd
        BEFORE UPDATE ON projects
        WHEN NEW.enrichment_status = 'Enriched'
         AND (OLD.enrichment_status IS NOT 'Enriched'
              OR NEW.budget IS NOT OLD.budget
              OR NEW.project_status IS NOT OLD.project_status
              OR NEW.delivery_days IS NOT OLD.delivery_days
              OR NEW.renewal_period IS NOT OLD.renewal_period
              OR NEW.client_name IS NOT OLD.client_name
              OR NEW.enriched_at IS NOT OLD.enriched_at)
         AND (NEW.budget IS NULL
              OR NEW.project_status IS NULL
              OR (NEW.delivery_days IS NULL AND NEW.renewal_period IS NULL)
              OR NEW.client_name IS NULL
              OR NEW.client_name = ''
              OR NEW.enriched_at IS NULL)
        BEGIN
            SELECT RAISE(ABORT, 'projects: Enriched row violates the detail contract');
        END;

        CREATE TRIGGER IF NOT EXISTS trg_projects_url_shape_ins
        BEFORE INSERT ON projects
        WHEN NEW.url IS NOT NULL
         AND ((NEW.source_id = 'mostaql' AND NEW.url NOT LIKE 'https://mostaql.com/%')
              OR (NEW.source_id = 'nafezly' AND NEW.url NOT LIKE 'https://nafezly.com/%'))
        BEGIN
            SELECT RAISE(ABORT, 'projects: placeholder v12 trigger');
        END;

        CREATE TRIGGER IF NOT EXISTS trg_projects_url_shape_upd
        BEFORE UPDATE ON projects
        WHEN NEW.url IS NOT NULL
         AND ((NEW.source_id = 'mostaql' AND NEW.url NOT LIKE 'https://mostaql.com/%')
              OR (NEW.source_id = 'nafezly' AND NEW.url NOT LIKE 'https://nafezly.com/%'))
        BEGIN
            SELECT RAISE(ABORT, 'projects: placeholder v12 trigger');
        END;
        """;

    /// <summary>
    /// v16 medallion contract proof (ADR-0023): the shape-consistent triggers
    /// accept honest 'unset'/'anonymous'/'auth_gated'/'bucket' rows that the
    /// retired rigid contract rejected, while incoherent shape/text/bounds
    /// combinations still abort.
    /// </summary>
    private static void TestMedallionShapeContract(string dbPath)
    {
        Console.WriteLine("== v16 medallion shape contract ==");
        File.Delete(dbPath);
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using var connection = factory.CreateConnection();

        const string insertSql = """
            INSERT INTO projects
                (project_id, source_id, site_project_id, title, url, discovered_at,
                 enrichment_status, enriched_at, project_status,
                 budget, client_name, delivery_days, renewal_period,
                 budget_shape, budget_min, budget_max, budget_currency,
                 duration_shape, client_identity_state)
            VALUES
                (@id, 'elharefa', @sid, 't', 'https://example.com/j', '2026-01-01T00:00:00Z',
                 'Enriched', '2026-01-01T01:00:00Z', 'Open',
                 @budget, @client, @days, @renewal,
                 @bshape, @bmin, @bmax, @bcur,
                 @dshape, @cidentity);
            """;

        void TryInsert(string label, string? budget, string? client, int? days, string? renewal,
            string? bshape, double? bmin, double? bmax, string? bcur,
            string? dshape, string? cidentity, bool expectSuccess)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = insertSql;
            cmd.Parameters.AddWithValue("@id", Random.Shared.Next(1, int.MaxValue));
            cmd.Parameters.AddWithValue("@sid", Random.Shared.Next(1, int.MaxValue));
            cmd.Parameters.AddWithValue("@budget", (object?)budget ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@client", (object?)client ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@days", (object?)days ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@renewal", (object?)renewal ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@bshape", (object?)bshape ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@bmin", (object?)bmin ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@bmax", (object?)bmax ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@bcur", (object?)bcur ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@dshape", (object?)dshape ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@cidentity", (object?)cidentity ?? DBNull.Value);
            var threw = false;
            try
            {
                cmd.ExecuteNonQuery();
            }
            catch (SqliteException)
            {
                threw = true;
            }

            Check(threw != expectSuccess, $"{label} (expected {(expectSuccess ? "accept" : "reject")})");
        }

        // Honest absences the v14 contract rejected are now first-class.
        TryInsert("unset budget + auth_gated client + unset duration accepted",
            budget: null, client: null, days: null, renewal: null,
            bshape: "unset", bmin: null, bmax: null, bcur: null,
            dshape: "unset", cidentity: "auth_gated", expectSuccess: true);
        TryInsert("anonymous client with real budget accepted",
            budget: "$500 USD", client: null, days: 30, renewal: null,
            bshape: "qualitative", bmin: null, bmax: null, bcur: null,
            dshape: "exact_days", cidentity: "anonymous", expectSuccess: true);
        TryInsert("bucket duration without delivery_days accepted",
            budget: "500 - 900 EGP", client: "Client", days: null, renewal: null,
            bshape: "range", bmin: 500, bmax: 900, bcur: "EGP",
            dshape: "bucket", cidentity: "named", expectSuccess: true);

        // Incoherent combinations still abort.
        TryInsert("unset shape carrying budget text rejected",
            budget: "0 - 0 EGP", client: "Client", days: 10, renewal: null,
            bshape: "unset", bmin: null, bmax: null, bcur: null,
            dshape: "exact_days", cidentity: "named", expectSuccess: false);
        TryInsert("unknown shape with NULL budget rejected by enriched contract",
            budget: null, client: "Client", days: 10, renewal: null,
            bshape: null, bmin: null, bmax: null, bcur: null,
            dshape: "exact_days", cidentity: "named", expectSuccess: false);
        TryInsert("named shape with empty client_name rejected",
            budget: "$500 USD", client: "", days: 10, renewal: null,
            bshape: "qualitative", bmin: null, bmax: null, bcur: null,
            dshape: "exact_days", cidentity: "named", expectSuccess: false);
        TryInsert("numeric bounds without currency rejected",
            budget: "$500 USD", client: "Client", days: 10, renewal: null,
            bshape: "exact", bmin: 500, bmax: 500, bcur: null,
            dshape: "exact_days", cidentity: "named", expectSuccess: false);
        TryInsert("unordered bounds rejected",
            budget: "$900 - $500 USD", client: "Client", days: 10, renewal: null,
            bshape: "range", bmin: 900, bmax: 500, bcur: "USD",
            dshape: "exact_days", cidentity: "named", expectSuccess: false);
        TryInsert("bucket duration carrying delivery_days rejected",
            budget: "$500 USD", client: "Client", days: 10, renewal: null,
            bshape: "qualitative", bmin: null, bmax: null, bcur: null,
            dshape: "bucket", cidentity: "named", expectSuccess: false);
        TryInsert("exact shape without budget text rejected",
            budget: null, client: "Client", days: 10, renewal: null,
            bshape: "exact", bmin: 500, bmax: 500, bcur: "USD",
            dshape: "exact_days", cidentity: "named", expectSuccess: false);
        TryInsert("anonymous client carrying client_name rejected",
            budget: "$500 USD", client: "Fake Name", days: 10, renewal: null,
            bshape: "qualitative", bmin: null, bmax: null, bcur: null,
            dshape: "exact_days", cidentity: "anonymous", expectSuccess: false);
        TryInsert("auth_gated client carrying client_name rejected",
            budget: "$500 USD", client: "Fake Name", days: 10, renewal: null,
            bshape: "qualitative", bmin: null, bmax: null, bcur: null,
            dshape: "exact_days", cidentity: "auth_gated", expectSuccess: false);
        TryInsert("unset duration carrying delivery_days rejected",
            budget: "$500 USD", client: "Client", days: 10, renewal: null,
            bshape: "qualitative", bmin: null, bmax: null, bcur: null,
            dshape: "unset", cidentity: "named", expectSuccess: false);
    }

    /// <summary>
    /// Builds a database sitting exactly at the v3 schema (post source-identity, pre executor):
    /// the current bootstrap shape minus the <c>executor_name</c> column, <c>user_version = 3</c>,
    /// with a small mix of mostaql + nafezly rows so the upgrade preserves cross-source data.
    /// </summary>
    private static void BuildV3Database(string dbPath)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString());
        connection.Open();

        Exec(connection, V3SchemaSql);
        Exec(connection, """
            INSERT INTO projects
                (project_id, source_id, site_project_id, title, url, description, discovered_at, enrichment_status)
            VALUES
                (101, 'mostaql', 101, 'مشروع مستقل أول', 'https://mostaql.com/project/101-x', 'وصف', '2026-10-19T10:00:00Z', 'Enriched'),
                (102, 'mostaql', 102, 'مشروع مستقل ثانٍ', 'https://mostaql.com/project/102-x', NULL, '2026-10-20T10:00:00Z', 'Pending'),
                (1000000000101, 'nafezly', 101, 'مشروع نفذلي', 'https://nafezly.com/project/101-x', 'وصف', '2026-10-21T10:00:00Z', 'Enriched');

            INSERT INTO owners (owner_id, source_id, name, last_seen_at)
            VALUES (5001, 'mostaql', 'عميل', '2026-10-21T10:00:00Z');
            INSERT INTO project_skills (project_id, name) VALUES (101, 'تصميم');
            INSERT INTO assets (project_id, file_name) VALUES (101, 'a.pdf');
            INSERT INTO projects_fts (project_id, title, description, skills)
            VALUES (101, 'مشروع مستقل أول', 'وصف', 'تصميم'), (102, 'مشروع مستقل ثانٍ', '', ''), (1000000000101, 'مشروع نفذلي', 'وصف', '');
            INSERT INTO discovery_backlog (source_id, project_id) VALUES ('mostaql', 102);
            """);
        Exec(connection, "PRAGMA user_version = 3;");
    }

    /// <summary>The v3 schema as it stood before B4 (source-identity, no executor_name column).</summary>
    private const string V3SchemaSql = """
        CREATE TABLE IF NOT EXISTS projects (
            project_id INTEGER PRIMARY KEY,
            source_id TEXT NOT NULL,
            site_project_id INTEGER NOT NULL,
            title TEXT NOT NULL,
            url TEXT NOT NULL,
            client_name TEXT,
            publish_time_number INTEGER,
            publish_time_text TEXT,
            proposal_count INTEGER,
            proposal_count_text TEXT,
            description TEXT,
            budget TEXT,
            delivery_days INTEGER,
            project_status TEXT,
            owner_id INTEGER,
            is_unread INTEGER NOT NULL DEFAULT 1,
            enrichment_status TEXT NOT NULL DEFAULT 'Pending',
            discovered_at TEXT NOT NULL,
            enriched_at TEXT
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ux_projects_source_site ON projects(source_id, site_project_id);

        CREATE TABLE IF NOT EXISTS owners (
            owner_id INTEGER PRIMARY KEY,
            source_id TEXT NOT NULL,
            name TEXT NOT NULL,
            profile_url TEXT,
            avatar_url TEXT,
            rating REAL,
            completed_projects_count INTEGER,
            hiring_rate_percent REAL,
            registered_at TEXT,
            open_projects_count INTEGER,
            in_progress_projects_count INTEGER,
            ongoing_communications_count INTEGER,
            last_seen_at TEXT NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS ux_owners_source_owner ON owners(source_id, owner_id);

        CREATE TABLE IF NOT EXISTS project_skills (
            project_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            url TEXT,
            FOREIGN KEY (project_id) REFERENCES projects (project_id)
        );

        CREATE TABLE IF NOT EXISTS assets (
            asset_id INTEGER PRIMARY KEY AUTOINCREMENT,
            project_id INTEGER NOT NULL,
            file_name TEXT NOT NULL,
            url TEXT,
            raw_url TEXT,
            local_path TEXT,
            size_bytes INTEGER,
            extension TEXT,
            requires_auth INTEGER NOT NULL DEFAULT 0,
            size_text TEXT,
            FOREIGN KEY (project_id) REFERENCES projects (project_id)
        );

        CREATE TABLE IF NOT EXISTS discovery_backlog (
            source_id TEXT NOT NULL,
            project_id INTEGER NOT NULL,
            discovered_at DATETIME DEFAULT CURRENT_TIMESTAMP,
            retry_count INTEGER DEFAULT 0,
            PRIMARY KEY (source_id, project_id)
        );

        CREATE VIRTUAL TABLE IF NOT EXISTS projects_fts USING fts5(
            project_id UNINDEXED,
            title,
            description,
            skills,
            tokenize = 'unicode61 remove_diacritics 2'
        );
        """;


    /// <summary>The historical v1 bootstrap schema, byte-for-byte what shipped pre-refactor.</summary>
    private const string V1SchemaSql = """
        CREATE TABLE IF NOT EXISTS projects (
            project_id INTEGER PRIMARY KEY,
            title TEXT NOT NULL,
            url TEXT NOT NULL,
            client_name TEXT,
            publish_time_number INTEGER,
            publish_time_text TEXT,
            proposal_count INTEGER,
            proposal_count_text TEXT,
            description TEXT,
            budget TEXT,
            delivery_days INTEGER,
            project_status TEXT,
            owner_id INTEGER,
            is_unread INTEGER NOT NULL DEFAULT 1,
            enrichment_status TEXT NOT NULL DEFAULT 'Pending',
            discovered_at TEXT NOT NULL,
            enriched_at TEXT
        );

        CREATE TABLE IF NOT EXISTS owners (
            owner_id INTEGER PRIMARY KEY,
            name TEXT NOT NULL,
            profile_url TEXT,
            avatar_url TEXT,
            rating REAL,
            completed_projects_count INTEGER,
            hiring_rate_percent REAL,
            registered_at TEXT,
            open_projects_count INTEGER,
            in_progress_projects_count INTEGER,
            ongoing_communications_count INTEGER,
            last_seen_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS project_skills (
            project_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            url TEXT,
            FOREIGN KEY (project_id) REFERENCES projects (project_id)
        );

        CREATE TABLE IF NOT EXISTS assets (
            asset_id INTEGER PRIMARY KEY AUTOINCREMENT,
            project_id INTEGER NOT NULL,
            file_name TEXT NOT NULL,
            url TEXT,
            raw_url TEXT,
            local_path TEXT,
            size_bytes INTEGER,
            extension TEXT,
            requires_auth INTEGER NOT NULL DEFAULT 0,
            size_text TEXT,
            FOREIGN KEY (project_id) REFERENCES projects (project_id)
        );

        CREATE TABLE IF NOT EXISTS discovery_backlog (
            project_id INTEGER PRIMARY KEY,
            discovered_at DATETIME DEFAULT CURRENT_TIMESTAMP,
            retry_count INTEGER DEFAULT 0
        );

        CREATE VIRTUAL TABLE IF NOT EXISTS projects_fts USING fts5(
            project_id UNINDEXED,
            title,
            description,
            skills,
            tokenize = 'unicode61 remove_diacritics 2'
        );
        """;

    private static void BuildV1Database(string dbPath)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString());
        connection.Open();

        Exec(connection, V1SchemaSql);
        Exec(connection, """
            INSERT INTO projects (project_id, title, url, description, budget, owner_id, discovered_at, enrichment_status)
            VALUES
                (101, 'مشروع أول', 'https://mostaql.com/project/101-x', 'وصف 1', '500 ر.س', 5001, '2026-10-19T10:00:00Z', 'Enriched'),
                (102, 'مشروع ثانٍ', 'https://mostaql.com/project/102-x', 'وصف 2', NULL, 5001, '2026-10-20T10:00:00Z', 'Enriched'),
                (103, 'مشروع ثالث', 'https://mostaql.com/project/103-x', NULL, NULL, NULL, '2026-10-21T10:00:00Z', 'Pending');

            INSERT INTO owners (owner_id, name, last_seen_at) VALUES (5001, 'عميل', '2026-10-21T10:00:00Z');
            INSERT INTO project_skills (project_id, name) VALUES (101, 'تصميم'), (101, 'شعار'), (102, 'برمجة');
            INSERT INTO assets (project_id, file_name) VALUES (101, 'a.pdf');
            INSERT INTO projects_fts (project_id, title, description, skills)
            VALUES (101, 'مشروع أول', 'وصف 1', 'تصميم شعار'), (102, 'مشروع ثانٍ', 'وصف 2', 'برمجة'), (103, 'مشروع ثالث', '', '');
            INSERT INTO discovery_backlog (project_id) VALUES (103);
            """);
        Exec(connection, "PRAGMA user_version = 1;");
    }

    private sealed class StubDescriptor(SourceId id, long band, long capacity = 1_000_000) : ISourceDescriptor
    {
        private static NonEmptyString NE(string s) => NonEmptyString.From(PlainString.From(s));
        private static HexColor Hex(string s) => HexColor.From(PlainString.From(s));

        public SourceId Id { get; } = id;
        public NonEmptyString DisplayNameAr => NE(Id.ToString());
        public NonEmptyString DisplayNameLatin => NE(Id.ToString());
        public DomainName Domain => DomainName.From(PlainString.From(Id.ToString() + ".test"));
        public NonEmptyString RailGlyph => NE("X");
        public NonEmptyString RailIconImageName => NE($"icon_{Id.ToString()}");
        public NonEmptyString ToastBannerImageName => NE($"banner_{Id.ToString()}");
        public BrandTokenSet Brands => new(
            Hex("#000000"), Hex("#000000"), Hex("#000000"), Hex("#FFFFFF"),
            Hex("#0000FF"), Hex("#4040FF"), Hex("#555555"), Hex("#555555"),
            Hex("#24555555"), Hex("#111111"));
        public RateLimitRpm DefaultRequestsPerMinute => RateLimitRpm.From(PlainInt.From(2));
        public NonEmptyString CurrencySuffix => NE("$");
        public NonEmptyString? OwnerFallbackMeta => null;
        public SourceCapabilities Capabilities => new(PlainBool.True, PlainBool.True, PlainBool.False);
        // A1 added Profile/Selectors/SchemaMap to ISourceDescriptor; the migration harness never
        // parses or renders, so it answers with the shared empty data singletons.
        public MostaqlK.Core.Parsing.ParseProfile Profile => MostaqlK.Core.Parsing.ParseProfile.Empty;
        public MostaqlK.Core.Parsing.SelectorMap Selectors => MostaqlK.Core.Parsing.SelectorMap.Empty;
        public IReadOnlyList<MostaqlK.Core.Sources.FieldSpec> SchemaMap => [];
        // The B3 facet-vocabulary members the migration harness never exercises (it only checks
        // schema/identity), answered with the empty-data shapes so the stub stays valid.
        public IReadOnlyList<MostaqlK.Core.Sources.FilterFacetSpec> FilterFacets => [];
        public QueryString BuildQueryFromFacets(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections) => QueryString.Empty;
        public IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams) =>
            new Dictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>>();
        public SecretKey CookieSecretKey => SecretKey.From(PlainString.From("cookie_" + Id.ToString()));
        public CookieName? SessionCookieName => null;
        public SecretKey? LegacyCookieSecretKey => SecretKey.From(PlainString.From("cookie_legacy_" + Id.ToString()));
        public NonEmptyString LegacyCookieEnvInlineVar => NE("TEST_COOKIE_" + Id.ToString().ToUpperInvariant());
        public NonEmptyString LegacyCookieEnvFileVar => NE("TEST_COOKIE_" + Id.ToString().ToUpperInvariant() + "_FILE");
        public NonEmptyString SettingsContainerId => NE(Id.ToString());
        public NonEmptyString UserAgent => NE("test-agent");
        public NonEmptyString AcceptHeader => NE("text/html");
        public NonEmptyString AcceptLanguageHeader => NE("en");
        public NonNegativeLong InternalIdBand => NonNegativeLong.From(PlainLong.From(band));
        public PositiveLong InternalIdCapacity => PositiveLong.From(PlainLong.From(capacity));
        public HttpUrl BuildListingUrl(QueryString? queryParams) => HttpUrl.From(PlainString.From($"https://{Domain}/projects"));
        public ProjectUrl BuildProjectUrl(SiteProjectId siteProjectId) => ProjectUrl.From(PlainString.From($"https://{Domain}/projects/{siteProjectId.Primitive.Value}"));
        public CanonicalProjectUrl BuildCanonicalProjectUrl(SiteProjectId siteProjectId, ProjectTitle title) =>
            CanonicalProjectUrl.FromParts(PlainString.From($"https://{Domain}"), siteProjectId, UrlSlug.From(PlainString.From("project")));
        public HttpUrl BuildAbsoluteUrl(PlainString pathOrUrl) => HttpUrl.From(PlainString.From(
            pathOrUrl.Value.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? pathOrUrl.Value
                : $"https://{Domain}/{pathOrUrl.Value.TrimStart('/')}"));
        public PlainBool IsSameSiteUrl(HttpUrl url) => PlainBool.From(url.ToString().Contains(Domain.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    // ---------------------------------------------------------------- helpers

    private static void Check(bool condition, string label)
    {
        if (condition)
        {
            Console.WriteLine($"  PASS  {label}");
        }
        else
        {
            _failures++;
            Console.Error.WriteLine($"  FAIL  {label}");
        }
    }

    private static void Exec(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static long GetUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return (long)command.ExecuteScalar()!;
    }

    private static long SingleScalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }

    private static List<long> ReadIds(string dbPath, string table, string column)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {column} FROM {table} ORDER BY {column};";
        var ids = new List<long>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    private static Dictionary<string, long> ReadCounts(string dbPath)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString());
        connection.Open();
        var counts = new Dictionary<string, long>();
        foreach (var table in new[] { "projects", "owners", "project_skills", "assets", "discovery_backlog", "projects_fts" })
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM {table};";
            counts[table] = (long)command.ExecuteScalar()!;
        }

        return counts;
    }

    private static HashSet<string> ReadColumnNames(SqliteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({table});";
        var names = new HashSet<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            names.Add(reader.GetString(1));
        }

        return names;
    }

    private static HashSet<string> ReadIndexNames(SqliteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA index_list({table});";
        var names = new HashSet<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            names.Add(reader.GetString(1));
        }

        return names;
    }

    /// <summary>The table's PRIMARY KEY columns in key order (PRAGMA table_info pk&gt;0 gives position).</summary>
    private static List<string> ReadPrimaryKeyColumns(SqliteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({table});";
        var keyed = new List<(int Position, string Name)>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var position = reader.GetInt32(5);
            if (position > 0)
            {
                keyed.Add((position, reader.GetString(1)));
            }
        }

        return keyed.OrderBy(k => k.Position).Select(k => k.Name).ToList();
    }

    // v4 R2.8: drive the REAL ProfileSnapshotRepository against a fresh v6 schema to prove, in code
    // rather than intent, the three properties behind "a failed crawl can never poison a profile":
    // the read path returns only ok=1; a failed row stores no fields; retention is per-source.
    private static void TestProfileSnapshotIsolation(string dbPath)
    {
        Console.WriteLine("== v4 profile_snapshots: ok=1-only read, per-source isolation, retention ==");
        File.Delete(dbPath);
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (factory.CreateConnection()) { } // applies migrations → v6, profile_snapshots exists

        var repo = new ProfileSnapshotRepository(factory);
        var mq = SourceId.From(PlainString.From("mostaql"));
        var nf = SourceId.From(PlainString.From("nafezly"));
        var now = DateTimeOffset.UtcNow;

        var http200 = HttpStatusCodeValue.From(PlainInt.From(200));
        long goodId = repo.InsertAsync(new ProfileSnapshot(
            default, mq, PlainBool.True, PlainString.From("{\"hire\":36}"), null,
            http200, ByteSize.From(PlainLong.From(200000)), NonNegativeInt.From(PlainInt.From(4)),
            UtcTimestamp.From(UtcInstant.From(now.AddMinutes(-10))))).GetAwaiter().GetResult().Value.Primitive.Value;
        long badId = repo.InsertAsync(new ProfileSnapshot(
            default, mq, PlainBool.False, PlainString.From("MUST-BE-DROPPED"), ProfileReadErrorKind.SessionExpired,
            http200, ByteSize.From(PlainLong.From(2219)), NonNegativeInt.Zero,
            UtcTimestamp.From(UtcInstant.From(now)))).GetAwaiter().GetResult().Value.Primitive.Value;
        repo.InsertAsync(new ProfileSnapshot(
            default, nf, PlainBool.True, PlainString.From("{\"nf\":1}"), null,
            http200, ByteSize.From(PlainLong.From(150000)), NonNegativeInt.From(PlainInt.From(3)),
            UtcTimestamp.From(UtcInstant.From(now)))).GetAwaiter().GetResult();

        var latest = repo.GetLatestOkAsync(mq).GetAwaiter().GetResult().Value;
        Check(latest is not null && latest.Ok.Value && latest.Id.Primitive.Value == goodId && latest.FieldsJson?.Value == "{\"hire\":36}",
            "newest ok=1 wins over a later failed attempt (read filters ok=1)");
        Check(StoredFieldsJson(dbPath, badId) is null,
            "failed snapshot stored fields_json = NULL though the caller passed a value (insert invariant)");
        var nfLatest = repo.GetLatestOkAsync(nf).GetAwaiter().GetResult().Value;
        Check(nfLatest is not null && nfLatest.FieldsJson?.Value == "{\"nf\":1}", "nafezly read never returns mostaql data");

        for (int i = 0; i < 23; i++)
        {
            repo.InsertAsync(new ProfileSnapshot(
                default, mq, PlainBool.True, PlainString.From("{\"i\":" + i + "}"), null,
                http200, ByteSize.From(PlainLong.From(1000)), NonNegativeInt.From(PlainInt.From(4)),
                UtcTimestamp.From(UtcInstant.From(now.AddSeconds(i))))).GetAwaiter().GetResult();
        }
        repo.PruneToNewestAsync(mq, PositiveInt.From(PlainInt.From(20))).GetAwaiter().GetResult();
        Check(CountSource(dbPath, "mostaql") == 20, $"mostaql pruned to newest 20 (got {CountSource(dbPath, "mostaql")})");
        Check(CountSource(dbPath, "nafezly") == 1, "pruning mostaql deleted zero nafezly rows (retention is per-source)");
    }

    /// <summary>
    /// dev116: what a crawl answer becomes on disk, proven through the real store on its own database.
    /// Kept separate from <see cref="TestProfileSnapshotIsolation"/> because that section deliberately
    /// leaves rows stamped seconds into the future to exercise retention — and "newest ok=1 wins" is
    /// only meaningful when the writer controls the ordering. (The first version of this test ran
    /// inside that section and failed for exactly that reason: the code was right, the assertion was
    /// sitting in someone else's data.)
    /// </summary>
    private static void TestProfileReadMapping(string dbPath)
    {
        Console.WriteLine("== v4 ProfileReadResult -> snapshot mapping and writer/reader agreement ==");
        File.Delete(dbPath);
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (factory.CreateConnection()) { }

        var repo = new ProfileSnapshotRepository(factory);
        var mq = SourceId.From(PlainString.From("mostaql"));
        var fields = new Dictionary<ProfileCanonKey, PlainString?>
        {
            [ProfileCanonKey.From(PlainString.From("name"))] = PlainString.From("فلان"),
            [ProfileCanonKey.From(PlainString.From("completion_rate"))] = PlainString.From("جيد جدًا"),
            [ProfileCanonKey.From(PlainString.From("rating"))] = PlainString.From("0"),
            [ProfileCanonKey.From(PlainString.From("skills"))] = PlainString.From("a, b, c"),
            [ProfileCanonKey.From(PlainString.From("bio"))] = null,
        };

        var http200 = HttpStatusCodeValue.From(PlainInt.From(200));
        var goodRow = new ProfileReadResult(
            PlainBool.True, fields, null, http200, ByteSize.From(PlainLong.From(75_864)), PositiveInt.From(PlainInt.From(1))).ToSnapshot(mq);
        Check(goodRow.Ok.Value && goodRow.ErrorKind is null, "an ok read maps to an ok row with no error kind");
        Check(goodRow.FieldsJson is not null && !goodRow.FieldsJson.Value.Value.Contains("75864"),
            "the ok row carries fields, and measurement bytes are not inside the payload");

        // The D39 line: a failed attempt that still hands over fields must not be able to store them.
        var deadRow = new ProfileReadResult(
            PlainBool.False, fields, ProfileReadErrorKind.SessionExpired, http200, ByteSize.From(PlainLong.From(2_219)), null).ToSnapshot(mq);
        Check(!deadRow.Ok.Value && deadRow.FieldsJson is null,
            "a failed read maps to FieldsJson=NULL even though the caller supplied field values");
        Check(deadRow.ErrorKind == ProfileReadErrorKind.SessionExpired, "the failure kind survives the mapping for the UI to name");

        // An "ok" answer that found nothing is not a profile: it must degrade to parse_empty rather
        // than write an empty-but-successful row the projection would read as a real profile.
        var nothingRow = new ProfileReadResult(
            PlainBool.True, new Dictionary<ProfileCanonKey, PlainString?>(), null, http200, ByteSize.From(PlainLong.From(500)), PositiveInt.From(PlainInt.From(1))).ToSnapshot(mq);
        Check(!nothingRow.Ok.Value && nothingRow.ErrorKind == ProfileReadErrorKind.ParseEmpty,
            "an ok read with zero fields becomes a parse_empty failure, not an empty success");

        long mappedGood = repo.InsertAsync(goodRow).GetAwaiter().GetResult().Value.Primitive.Value;
        repo.InsertAsync(nothingRow).GetAwaiter().GetResult();
        repo.InsertAsync(deadRow).GetAwaiter().GetResult();
        var surviving = repo.GetLatestOkAsync(mq).GetAwaiter().GetResult().Value;
        Check(surviving is not null && surviving.Id.Primitive.Value == mappedGood,
            $"the two later failures cannot displace the earlier good read (got id={surviving?.Id.Primitive.Value})");
        Check(StoredFieldsJson(dbPath, mappedGood) is not null, "the good mapped row kept its fields on disk");

        // Writer and reader must agree: this is the exact pair dev115's parser and dev116's runner
        // produce, and the canon judges whatever this call returns.
        var parsedBack = ProfileFacts.ParseScrapedFields(surviving!.FieldsJson);
        Check(parsedBack.TryGetValue(ProfileCanonKey.From(PlainString.From("completion_rate")), out var completion) && completion?.Value == "جيد جدًا",
            $"the band word round-trips through the writer and reader (got «{completion}»)");
        Check(parsedBack.TryGetValue(ProfileCanonKey.From(PlainString.From("rating")), out var ratingBack) && ratingBack?.Value == "0",
            "an answered-but-zero rating survives as an answer, not as an absence");
        Check(parsedBack.TryGetValue(ProfileCanonKey.From(PlainString.From("skills")), out var skillsBack) && skillsBack?.Value == "a, b, c",
            $"the flattened skill list comes back intact (got «{skillsBack}»)");
        var bioKey = ProfileCanonKey.From(PlainString.From("bio"));
        Check(!parsedBack.ContainsKey(bioKey) || parsedBack[bioKey] is null,
            "a null field stays unfilled rather than reading as an answer");
    }

    // v4 R3: drive the REAL PerformerRepository to prove the composite (source_id, performer_key)
    // keeps a Mostaql username and a Nafezly numeric id that happen to be the same STRING as two
    // distinct rows (the §1 isolation guarantee for rival files), and an upsert refreshes stats
    // without duplicating the row.
    private static void TestPerformerSourceIsolation(string dbPath)
    {
        Console.WriteLine("== v4 performers: composite (source, key) isolation + upsert ==");
        File.Delete(dbPath);
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (factory.CreateConnection()) { } // schema at v6
        var repo = new PerformerRepository(factory);

        var sameKey = PerformerKey.From(PlainString.From("12345")); // a Mostaql username that equals a Nafezly numeric id as a string
        repo.UpsertAsync(new Performer
        {
            Source = SourceId.From(PlainString.From("mostaql")),
            PerformerKey = sameKey,
            DisplayName = PlainString.From("Mostaql Joe"),
            Rating = RatingScore.From(PlainDouble.From(4.8)),
            CompletionRate = PercentageDecimal.From(PlainDecimal.From(92.0m)),
            LivePresence = NonEmptyString.From(PlainString.From("\u0645\u062a\u0635\u0644 \u0627\u0644\u0622\u0646")),
        }).GetAwaiter().GetResult();
        repo.UpsertAsync(new Performer
        {
            Source = SourceId.From(PlainString.From("nafezly")),
            PerformerKey = sameKey,
            DisplayName = PlainString.From("Nafezly Joe"),
            Rating = RatingScore.From(PlainDouble.From(3.1)),
        }).GetAwaiter().GetResult();

        var mq = repo.GetByKeyAsync(SourceId.From(PlainString.From("mostaql")), sameKey).GetAwaiter().GetResult().Value;
        var nf = repo.GetByKeyAsync(SourceId.From(PlainString.From("nafezly")), sameKey).GetAwaiter().GetResult().Value;
        Check(mq is not null && nf is not null && mq.DisplayName.Value == "Mostaql Joe" && nf.DisplayName.Value == "Nafezly Joe",
            "identical key strings stay two distinct per-source rows (no cross-source overwrite)");
        Check(mq!.CompletionRate?.Value == 92.0m && mq.LivePresence is not null && nf!.CompletionRate is null,
            "each source keeps its own fields");

        // Upsert same (source,key): stats refresh, identity kept, row count unchanged.
        repo.UpsertAsync(new Performer
        {
            Source = SourceId.From(PlainString.From("mostaql")),
            PerformerKey = sameKey,
            DisplayName = PlainString.From("IGNORED-IDENTITY"),
            Rating = RatingScore.From(PlainDouble.From(5.0)),
        }).GetAwaiter().GetResult();
        var mq2 = repo.GetByKeyAsync(SourceId.From(PlainString.From("mostaql")), sameKey).GetAwaiter().GetResult().Value;
        Check(mq2 is not null && mq2.Rating?.Primitive.Value == 5.0 && mq2.DisplayName.Value == "Mostaql Joe" && mq2.ProfileUrl == mq.ProfileUrl,
            "upsert refreshes stats but not identity, and does not duplicate (composite conflict)");
        Check(repo.ListBySourceAsync(SourceId.From(PlainString.From("mostaql"))).GetAwaiter().GetResult().Value!.Count == 1,
            "nafezly row never appears in a mostaql listing (per-source read scoping)");
    }

    // v4 R2.1/R2.2: drive the REAL UserProfileRepository — skills/interests are structured rows
    // (not a query string), a re-write REPLACES them, and the per-source transaction means a Mostaql
    // profile write never disturbs a Nafezly one.
    private static void TestUserProfileStructuredAndIsolated(string dbPath)
    {
        Console.WriteLine("== v4 user_profile: structured tags + per-source atomic write ==");
        File.Delete(dbPath);
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (factory.CreateConnection()) { }
        var repo = new UserProfileRepository(factory);
        var mq = SourceId.From(PlainString.From("mostaql"));
        var nf = SourceId.From(PlainString.From("nafezly"));

        static ProfileTag Tag(string slug, string name) =>
            new(NonEmptyString.From(PlainString.From(slug)), NonEmptyString.From(PlainString.From(name)));

        repo.UpsertAsync(new UserProfile
        {
            Source = mq,
            Username = NonEmptyString.From(PlainString.From("amr")),
            TargetBand = NonEmptyString.From(PlainString.From("25-50")),
            UsualSpeedDays = DurationDays.From(PlainInt.From(5)),
            Skills = [Tag("python", "Python"), Tag("design", "تصميم")],
            Interests = [Tag("ai", "ذكاء اصطناعي")],
            CompletenessMissing = [ProfileCanonKey.From(PlainString.From("portfolio")), ProfileCanonKey.From(PlainString.From("certification"))],
        }).GetAwaiter().GetResult();
        repo.UpsertAsync(new UserProfile
        {
            Source = nf,
            TargetBand = NonEmptyString.From(PlainString.From("10-25")),
            Skills = [Tag("excel", "Excel")],
        }).GetAwaiter().GetResult();

        var p = repo.GetAsync(mq).GetAwaiter().GetResult().Value;
        Check(p is not null && p.Skills.Count == 2 && p.Interests.Count == 1,
            "skills/interests come back as structured rows, not a parsed string");
        Check(p is not null && p.CompletenessMissing.Count == 2 && p.UsualSpeedDays?.Primitive.Value == 5 && p.TargetBand?.Value == "25-50",
            "manual facts + maturity list round-trip");

        var pn = repo.GetAsync(nf).GetAwaiter().GetResult().Value;
        Check(pn is not null && pn.Skills.Count == 1 && pn.Skills[0].Slug.Value == "excel" && pn.Interests.Count == 0,
            "nafezly profile is its own record; a mostaql write left it intact");

        // Re-write mostaql with different skills: tags REPLACE (no accumulation), nafezly untouched.
        repo.UpsertAsync(new UserProfile { Source = mq, Skills = [Tag("flutter", "Flutter")] }).GetAwaiter().GetResult();
        var p2 = repo.GetAsync(mq).GetAwaiter().GetResult().Value;
        Check(p2 is not null && p2.Skills.Count == 1 && p2.Skills[0].Slug.Value == "flutter",
            "re-write replaces the skill set rather than appending");
        Check(repo.GetAsync(nf).GetAwaiter().GetResult().Value!.Skills[0].Slug.Value == "excel",
            "the mostaql re-write did not touch nafezly tags (per-source transaction)");

        // The parity harness's cleanup path deletes by source, so a mostaql purge must leave nafezly's
        // profile and its tag rows standing (§1 I3 again, this time on the destructive branch).
        repo.DeleteAsync(mq).GetAwaiter().GetResult();
        Check(repo.GetAsync(mq).GetAwaiter().GetResult().Value is null,
            "DeleteAsync removes the profile it was asked to remove");
        var afterDelete = repo.GetAsync(nf).GetAwaiter().GetResult().Value;
        Check(afterDelete is not null && afterDelete.Skills.Count == 1 && afterDelete.Skills[0].Slug.Value == "excel",
            "a mostaql profile delete left nafezly's row and tags untouched");
    }

    /// <summary>
    /// v4 R3.4: drive the REAL ProjectBidderRepository against the real 0006 table. What has to be
    /// proven is that a re-crawl replaces ONE project's bidder set on ONE source — the same site
    /// project number exists on both platforms, and a bidder list that leaked across would corrupt the
    /// competition factor for a project the user never even opened.
    /// </summary>
    private static void TestBidderRowsArePerSourceAndPerProject(string dbPath)
    {
        Console.WriteLine("== v4 project_bidders: replace-scoped by source AND project ==");
        File.Delete(dbPath);
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath)));
        using (factory.CreateConnection()) { }
        var repo = new ProjectBidderRepository(factory);
        var mq = SourceId.From(PlainString.From("mostaql"));
        var nf = SourceId.From(PlainString.From("nafezly"));

        var site56540 = SiteProjectId.From(PlainLong.From(56540));
        var site57334 = SiteProjectId.From(PlainLong.From(57334));
        var perf318530 = PerformerKey.From(PlainString.From("318530"));
        var perfUnresolved = PerformerKey.From(PlainString.From(ProjectBidder.UnresolvedKeyPrefix.Value + "422149"));

        // The two sources carry the SAME site project number and the SAME performer key on purpose:
        // only the source column can tell them apart (§1 I2 — band disjointness is not the guard).
        repo.ReplaceForProjectAsync(mq, site56540,
            [
                new ProjectBidder { Source = mq, SiteProjectId = site56540, PerformerKey = perf318530, DisplayName = NonEmptyString.From(PlainString.From("أحمد")) },
                new ProjectBidder { Source = mq, SiteProjectId = site56540, PerformerKey = perfUnresolved, DisplayName = NonEmptyString.From(PlainString.From("محمود")) },
            ]).GetAwaiter().GetResult();
        repo.ReplaceForProjectAsync(nf, site56540,
            [new ProjectBidder { Source = nf, SiteProjectId = site56540, PerformerKey = perf318530, DisplayName = NonEmptyString.From(PlainString.From("Ahmed Waleed")), BidText = NonEmptyString.From(PlainString.From("نص العرض")) }])
            .GetAwaiter().GetResult();

        var mostaql = repo.GetForProjectAsync(mq, site56540).GetAwaiter().GetResult().Value;
        var nafezly = repo.GetForProjectAsync(nf, site56540).GetAwaiter().GetResult().Value;
        Check(mostaql.Count == 2 && nafezly.Count == 1,
            $"same site project id + same performer id stay two rows, one per source (mq={mostaql.Count} nf={nafezly.Count})");
        Check(mostaql.All(b => b.Source == mq) && nafezly.All(b => b.Source == nf),
            "each source reads only its own bidder rows");
        Check(mostaql.Count(b => !b.IsResolvedIdentity.Value) == 1,
            "the unresolved-identity marker survives the round trip");
        Check(nafezly[0].BidAmount is null && nafezly[0].DeliveredDays is null,
            "a missing price stays missing, never zero");

        // Re-crawl finds fewer offers: the stale row must go, and the other source must not notice.
        repo.ReplaceForProjectAsync(mq, site56540,
            [new ProjectBidder { Source = mq, SiteProjectId = site56540, PerformerKey = perf318530, DisplayName = NonEmptyString.From(PlainString.From("أحمد")) }])
            .GetAwaiter().GetResult();
        Check(repo.GetForProjectAsync(mq, site56540).GetAwaiter().GetResult().Value.Count == 1,
            "a re-crawl replaces the set instead of appending");
        Check(repo.GetForProjectAsync(nf, site56540).GetAwaiter().GetResult().Value.Count == 1,
            "the mostaql re-crawl left nafezly's bidder row standing");

        // A different project on the same source is a different set, even with the same performer id.
        repo.ReplaceForProjectAsync(mq, site57334,
            [new ProjectBidder { Source = mq, SiteProjectId = site57334, PerformerKey = perf318530 }]).GetAwaiter().GetResult();
        Check(repo.GetForProjectAsync(mq, site57334).GetAwaiter().GetResult().Value.Count == 1
            && repo.GetForProjectAsync(mq, site56540).GetAwaiter().GetResult().Value.Count == 1,
            "the same bidder on two projects is two rows, and neither project loses its own");
    }

    private static long CountSource(string dbPath, string source)
    {
        using var c = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath))).CreateConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM profile_snapshots WHERE source_id = @s;";
        cmd.Parameters.AddWithValue("@s", source);
        return (long)cmd.ExecuteScalar()!;
    }

    private static string? StoredFieldsJson(string dbPath, long id)
    {
        using var c = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(dbPath))).CreateConnection();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT fields_json FROM profile_snapshots WHERE id = @id;";
        cmd.Parameters.AddWithValue("@id", id);
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : (string)v;
    }
}
