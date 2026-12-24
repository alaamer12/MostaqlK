using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Api.Platform;
using MostaqlK.Admin.Persistence;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// Ring-2/3 coverage for the saved-query store's P2 surface — due-selection, atomic poll
/// claiming, failure quarantine, hit attribution, and the per-query feed join — against the
/// real migrated schema (core + ingestion + platform_api modules), no mocks.
/// </summary>
public sealed class SavedQueryStoreTests
{
    private static TestDatabase CreateDb() => TestDatabase.Create(
    [
        new CoreSchemaModule(),
        new AdminIngestionSchemaModule(),
        new AdminPlatformApiSchemaModule(),
    ]);

    private static SavedQueryStore Store(TestDatabase db) => new(db.Factory);

    private static SavedQueryInput Input(string query = "category=design&sort=latest") => new(
        SourceId.Mostaql,
        query,
        SavedQueryCanonicalizer.ComputeHash(SourceId.Mostaql, query));

    private static string PastUtc() => "2020-01-01T00:00:00.0000000+00:00";
    private static string NowUtc() => DateTimeOffset.UtcNow.ToString("O");

    [Fact]
    public async Task PollLifecycle_ClaimOnce_FailuresAutoDisable()
    {
        using var db = CreateDb();
        var store = Store(db);
        var queryId = await store.UpsertAsync(Input(), PlainBool.True, NonNegativeInt.From(PlainInt.From(3)));
        await store.AdjustSubscribersAsync(queryId, 2);

        // A never-polled row (last_polled_at_utc NULL) is due immediately.
        var dueAll = await store.ListDueAsync("9999-01-01T00:00:00.0000000+00:00", 10);
        Assert.Single(dueAll);
        Assert.Equal(queryId, dueAll[0].QueryId);

        // Atomic claim: first wins, second loses. The claim stamps last_polled=now, so the
        // row is no longer due against a past cutoff — the interval doubles as the lease.
        Assert.True(await store.TryClaimPollAsync(queryId, PastUtc(), NowUtc()));
        Assert.False(await store.TryClaimPollAsync(queryId, PastUtc(), NowUtc()));
        Assert.Empty(await store.ListDueAsync(PastUtc(), 10));

        // Five consecutive failures quarantine the query.
        for (var i = 0; i < SavedQueryStore.MaxConsecutivePollFailures; i++)
        {
            var status = await store.RecordPollOutcomeAsync(queryId, succeeded: false);
            Assert.Equal(i + 1 < SavedQueryStore.MaxConsecutivePollFailures ? "active" : "disabled", status);
        }

        // Disabled rows are never due again.
        var after = await store.ListDueAsync("9999-01-01T00:00:00.0000000+00:00", 10);
        Assert.Empty(after);
    }

    [Fact]
    public async Task Hits_UpsertDistinct_And_ProjectCountReflectsTotal()
    {
        using var db = CreateDb();
        var store = Store(db);
        var queryId = await store.UpsertAsync(Input(), PlainBool.True, NonNegativeInt.Zero);
        await store.AdjustSubscribersAsync(queryId, 1);

        await store.RecordHitsAsync(queryId, SourceId.Mostaql, [11, 22, 33]);
        // Re-poll: overlapping ids keep first_seen, new ids extend; duplicates collapse.
        await store.RecordHitsAsync(queryId, SourceId.Mostaql, [22, 33, 44, 44]);

        var row = await store.FindByIdAsync(queryId);
        Assert.Equal(4, row!.ProjectCount);

        await using var connection = db.Factory.CreateConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT site_project_id, first_seen_at_utc = last_seen_at_utc
            FROM api_project_query_hits WHERE query_id = $q ORDER BY site_project_id;
            """;
        command.Parameters.AddWithValue("$q", queryId);
        var ids = new List<long>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            ids.Add(reader.GetInt64(0));
        }

        Assert.Equal("11,22,33,44", string.Join(',', ids));
    }

    [Fact]
    public async Task QueryFeed_JoinsHitsThroughProjectsAndEnrichedFeed()
    {
        using var db = CreateDb();
        var store = Store(db);
        var feed = new PlatformFeedStore(db.Factory);
        var queryId = await store.UpsertAsync(Input(), PlainBool.True, NonNegativeInt.Zero);
        await store.AdjustSubscribersAsync(queryId, 1);

        // Two projects: only project A reaches the enriched feed; project B stays pending.
        // 'Enriched' rows must satisfy the detail contract trigger (budget, status,
        // client_name, enriched_at, delivery_days|renewal_period).
        await ExecuteAsync(db.Factory, $$"""
            INSERT INTO projects (source_id, site_project_id, title, url, discovered_at,
                                  enrichment_status, budget, project_status, client_name,
                                  enriched_at, delivery_days)
            VALUES ('mostaql', 101, 'Alpha', '{{UrlFixtureGenerator.MostaqlCanonicalProjectUrl(101, "alpha")}}', '2026-01-01T00:00:00Z',
                    'Enriched', '$500', 'open', 'Client', '2026-01-02T00:00:00Z', 7),
                   ('mostaql', 102, 'Beta',  '{{UrlFixtureGenerator.MostaqlCanonicalProjectUrl(102, "beta")}}', '2026-01-01T00:00:00Z',
                    'Pending', NULL, NULL, NULL, NULL, NULL);
            """);
        await ExecuteAsync(db.Factory, """
            INSERT INTO api_enriched_feed (project_id, first_enriched_at_utc)
            SELECT project_id, '2026-01-02T00:00:00Z' FROM projects WHERE site_project_id = 101;
            """);

        // Query Q1 surfaces both; a DIFFERENT query Q2 surfaces only 102 (never enriched).
        var otherQueryId = await store.UpsertAsync(
            new SavedQueryInput(SourceId.Mostaql, "sort=latest", "hash-other"), PlainBool.True, NonNegativeInt.Zero);
        await store.AdjustSubscribersAsync(otherQueryId, 1);
        await store.RecordHitsAsync(queryId, SourceId.Mostaql, [101, 102]);
        await store.RecordHitsAsync(otherQueryId, SourceId.Mostaql, [102]);

        var rows = await feed.QuerySavedQueryFeedAsync(queryId, afterSeq: 0, pageSize: 10, CancellationToken.None);
        var row = Assert.Single(rows);
        Assert.Equal("Alpha", row.Title);
        Assert.Equal(101, row.SiteProjectId);

        // The other query's feed is empty — 102 never enriched, and hits don't leak across queries.
        Assert.Empty(await feed.QuerySavedQueryFeedAsync(otherQueryId, 0, 10, CancellationToken.None));

        // Keyset: afterSeq past the row yields nothing.
        Assert.Empty(await feed.QuerySavedQueryFeedAsync(queryId, row.Seq, 10, CancellationToken.None));
    }

    [Fact]
    public async Task Due_RespectsSubscriberCountAndStatus()
    {
        using var db = CreateDb();
        var store = Store(db);

        var noSubs = await store.UpsertAsync(Input("category=a"), PlainBool.True, NonNegativeInt.Zero);
        var disabled = await store.UpsertAsync(Input("category=b"), PlainBool.False, NonNegativeInt.Zero);
        var active = await store.UpsertAsync(Input("category=c"), PlainBool.True, NonNegativeInt.Zero);
        await store.AdjustSubscribersAsync(active, 1);

        var due = await store.ListDueAsync("9999-01-01T00:00:00.0000000+00:00", 10);
        Assert.Single(due);
        Assert.Equal(active, due[0].QueryId);
        Assert.DoesNotContain(due, row => row.QueryId.Equals(noSubs, StringComparison.Ordinal));
        Assert.DoesNotContain(due, row => row.QueryId.Equals(disabled, StringComparison.Ordinal));
    }

    private static async Task ExecuteAsync(SqliteConnectionFactory factory, string sql)
    {
        await using var connection = factory.CreateConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
