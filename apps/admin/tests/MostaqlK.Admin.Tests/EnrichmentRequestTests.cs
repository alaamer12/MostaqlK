using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// Ring-3 conformance tests for the expedited-enrichment seam
/// (<see cref="AdminIngestionStore.RequestEnrichmentAsync"/>): real migrated
/// SQLite, real claim ordering, real lease fencing — no mocks.
/// </summary>
public sealed class EnrichmentRequestTests
{
    [Fact]
    public async Task Schema_v7_exposes_work_item_priority_column()
    {
        using var db = TestDatabase.Admin();
        var columns = await ColumnNamesAsync(db.Factory, "admin_work_items");
        Assert.Contains("priority", columns, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Request_queues_known_project_as_expedited()
    {
        using var db = TestDatabase.Admin();
        var store = CreateStore(db);
        var source = NafezlySource.Instance.Id;
        var key = await DiscoverAsync(store, source);

        var outcome = await store.RequestEnrichmentAsync(key, WorkPriority.Expedited, CancellationToken.None);

        Assert.Equal(EnrichmentRequestOutcome.Requested, outcome);
        var row = await ReadWorkItemAsync(db.Factory, key);
        Assert.Equal("pending", row.Status);
        Assert.Equal(1L, row.Priority);
        Assert.Equal(0, row.AttemptCount);
        Assert.Equal("enrichment", row.Kind);
    }

    [Fact]
    public async Task Claim_prefers_expedited_over_more_overdue_normal_item()
    {
        using var db = TestDatabase.Admin();
        var store = CreateStore(db);
        var source = NafezlySource.Instance.Id;
        var normal = await DiscoverAsync(store, source);
        var expedited = await DiscoverAsync(store, source);

        // Make the normal item far more overdue — priority must still win.
        await ExecuteAsync(db.Factory,
            "UPDATE admin_work_items SET due_at_utc = @due WHERE source_id = @source AND site_project_id = @project;",
            ("@due", "2020-01-01T00:00:00.0000000+00:00"),
            ("@source", source.ToString()),
            ("@project", normal.ProjectId.Primitive.Value));

        var outcome = await store.RequestEnrichmentAsync(expedited, WorkPriority.Expedited, CancellationToken.None);
        Assert.Equal(EnrichmentRequestOutcome.Requested, outcome);

        var claimed = await store.ClaimNextAsync(source, WorkLane.Discovery, CancellationToken.None);

        Assert.NotNull(claimed);
        Assert.Equal(expedited.ProjectId, claimed.ProjectId);
    }

    [Fact]
    public async Task Request_never_downgrades_existing_priority()
    {
        using var db = TestDatabase.Admin();
        var store = CreateStore(db);
        var source = NafezlySource.Instance.Id;
        var key = await DiscoverAsync(store, source);

        await store.RequestEnrichmentAsync(key, WorkPriority.Expedited, CancellationToken.None);
        var second = await store.RequestEnrichmentAsync(key, WorkPriority.Normal, CancellationToken.None);

        Assert.Equal(EnrichmentRequestOutcome.Requested, second);
        var row = await ReadWorkItemAsync(db.Factory, key);
        Assert.Equal(1L, row.Priority);
    }

    [Fact]
    public async Task Request_returns_AlreadyRunning_and_preserves_live_lease()
    {
        using var db = TestDatabase.Admin();
        var store = CreateStore(db);
        var source = NafezlySource.Instance.Id;
        var key = await DiscoverAsync(store, source);

        var lease = await store.ClaimNextAsync(source, WorkLane.Discovery, CancellationToken.None);
        Assert.NotNull(lease);
        Assert.Equal(key.ProjectId, lease.ProjectId);

        var outcome = await store.RequestEnrichmentAsync(key, WorkPriority.Expedited, CancellationToken.None);

        Assert.Equal(EnrichmentRequestOutcome.AlreadyRunning, outcome);
        var row = await ReadWorkItemAsync(db.Factory, key);
        Assert.Equal("processing", row.Status);
        Assert.NotNull(row.LeaseUntilUtc);
        Assert.Equal(lease.FencingToken.Primitive.Value, row.LeaseToken);
    }

    [Fact]
    public async Task Request_returns_ProjectUnknown_and_writes_nothing()
    {
        using var db = TestDatabase.Admin();
        var store = CreateStore(db);
        var source = NafezlySource.Instance.Id;
        var unknown = new SourceProjectId(source, SiteProjectId.From(PlainLong.From(999_999_001)));

        var outcome = await store.RequestEnrichmentAsync(unknown, WorkPriority.Expedited, CancellationToken.None);

        Assert.Equal(EnrichmentRequestOutcome.ProjectUnknown, outcome);
        await using var connection = db.Factory.CreateConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM admin_work_items
            WHERE source_id = @source AND site_project_id = @project;
            """;
        command.Parameters.AddWithValue("@source", source.ToString());
        command.Parameters.AddWithValue("@project", unknown.ProjectId.Primitive.Value);
        Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Terminal_failure_resets_priority()
    {
        using var db = TestDatabase.Admin();
        var store = CreateStore(db);
        var source = NafezlySource.Instance.Id;
        var key = await DiscoverAsync(store, source);
        await store.RequestEnrichmentAsync(key, WorkPriority.Expedited, CancellationToken.None);

        var lease = await store.ClaimNextAsync(source, WorkLane.Discovery, CancellationToken.None);
        Assert.NotNull(lease);

        var marked = await store.MarkFailureAsync(
            lease,
            IngestionErrors.DetailsIncomplete(),
            PlainBool.True,
            PlainBool.False,
            retryDelay: null,
            CancellationToken.None);

        Assert.True(marked.Value);
        var row = await ReadWorkItemAsync(db.Factory, key);
        Assert.Equal("failed", row.Status);
        Assert.Equal(0L, row.Priority);
    }

    [Fact]
    public async Task Retryable_failure_preserves_priority()
    {
        using var db = TestDatabase.Admin();
        var store = CreateStore(db);
        var source = NafezlySource.Instance.Id;
        var key = await DiscoverAsync(store, source);
        await store.RequestEnrichmentAsync(key, WorkPriority.Expedited, CancellationToken.None);

        var lease = await store.ClaimNextAsync(source, WorkLane.Discovery, CancellationToken.None);
        Assert.NotNull(lease);

        var marked = await store.MarkFailureAsync(
            lease,
            IngestionErrors.DetailsIncomplete(),
            PlainBool.False,
            PlainBool.False,
            retryDelay: TimeSpan.FromMinutes(1),
            CancellationToken.None);

        Assert.True(marked.Value);
        var row = await ReadWorkItemAsync(db.Factory, key);
        Assert.Equal("retryable", row.Status);
        Assert.Equal(1L, row.Priority);
    }

    [Fact]
    public async Task Successful_commit_resets_priority()
    {
        using var db = TestDatabase.Admin();
        var store = CreateStore(db);
        var source = NafezlySource.Instance.Id;
        var key = await DiscoverAsync(store, source);
        await store.RequestEnrichmentAsync(key, WorkPriority.Expedited, CancellationToken.None);

        var lease = await store.ClaimNextAsync(source, WorkLane.Discovery, CancellationToken.None);
        Assert.NotNull(lease);

        var details = ProjectGenerator.Enriched(source, key.ProjectId);
        var decision = new LifecycleDecision(
            TrackingState.Active,
            WorkLane.Discovery,
            NonNegativeDouble.From(PlainDouble.From(2)),
            UtcTimestamp.From(UtcInstant.From(DateTimeOffset.UtcNow.AddMinutes(2))),
            NonNegativeInt.Zero);
        var outcome = await store.CommitAsync(lease, details, decision, AuthMode.Anonymous, CancellationToken.None);

        Assert.False(outcome.Fenced.Value);
        var row = await ReadWorkItemAsync(db.Factory, key);
        Assert.Equal("completed", row.Status);
        Assert.Equal(0L, row.Priority);
    }

    private static AdminIngestionStore CreateStore(TestDatabase db)
    {
        var registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]);
        var store = new AdminIngestionStore(db.Factory, registry);
        store.InitializeSources(registry.All.Select(descriptor => descriptor.Id));
        return store;
    }

    private static async Task<SourceProjectId> DiscoverAsync(
        AdminIngestionStore store,
        SourceId source)
    {
        var id = ProjectGenerator.NextId();
        var key = new SourceProjectId(source, id);
        await store.SaveDiscoveryBatchAsync(
            source,
            [ProjectGenerator.Summary(source, id)],
            new HashSet<SourceProjectId> { key },
            AuthMode.Anonymous,
            CancellationToken.None);
        return key;
    }

    private sealed record WorkRow(
        string Status,
        string Kind,
        int AttemptCount,
        long Priority,
        string? LeaseToken,
        string? LeaseUntilUtc);

    private static async Task<WorkRow> ReadWorkItemAsync(
        SqliteConnectionFactory factory,
        SourceProjectId key)
    {
        await using var connection = factory.CreateConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT status, kind, attempt_count, priority, lease_token, lease_until_utc
            FROM admin_work_items
            WHERE source_id = @source AND site_project_id = @project AND kind = 'enrichment';
            """;
        command.Parameters.AddWithValue("@source", key.Source.ToString());
        command.Parameters.AddWithValue("@project", key.ProjectId.Primitive.Value);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync(), "expected an admin_work_items row");
        return new WorkRow(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt32(2),
            reader.GetInt64(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5));
    }

    private static async Task<IReadOnlyList<string>> ColumnNamesAsync(
        SqliteConnectionFactory factory,
        string table)
    {
        var names = new List<string>();
        await using var connection = factory.CreateConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({table});";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(1));
        }

        return names;
    }

    private static async Task ExecuteAsync(
        SqliteConnectionFactory factory,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var connection = factory.CreateConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }
}
