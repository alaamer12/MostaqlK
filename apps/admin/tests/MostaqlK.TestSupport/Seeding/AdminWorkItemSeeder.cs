using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Seeding;

/// <summary>
/// Read-back projection of one <c>admin_work_items</c> row as stored. String
/// fields are returned exactly as persisted (canonical timestamp text,
/// lowercase status, source id text); <see cref="Priority"/> is null when the
/// column does not exist in the migrated schema yet.
/// </summary>
public sealed record WorkItemSeedRow(
    long Id,
    string SourceId,
    long SiteProjectId,
    string Kind,
    string Status,
    int Lane,
    string DueAtUtc,
    double IntervalMinutes,
    int AttemptCount,
    long? Priority);

/// <summary>
/// Seeds <c>admin_work_items</c> rows (and the minimal
/// <c>admin_project_state</c> parent each row's FK requires) directly through
/// <see cref="SqliteConnectionFactory"/>. Opens a pooled connection per call —
/// nothing to dispose. Upserts by the table's
/// <c>UNIQUE (source_id, site_project_id, kind)</c> key, so re-seeding the same
/// project+kind overwrites the row.
/// </summary>
/// <remarks>
/// The <c>priority</c> column is not yet part of the shipped schema; its
/// existence is probed once via <c>PRAGMA table_info</c> and the INSERT is built
/// dynamically so seeds work both before and after the migration lands.
/// </remarks>
public sealed class AdminWorkItemSeeder(SqliteConnectionFactory factory) : IAsyncDisposable
{
    private const string SeedErrorCode = "seed_error";

    private bool? _hasPriorityColumn;

    /// <summary>Upserts a single work-item seed (creating its project-state parent if missing).</summary>
    public async Task SeedAsync(WorkItemSeed seed, CancellationToken ct = default)
    {
        using var connection = factory.CreateConnection();
        var hasPriority = await HasPriorityColumnAsync(connection, ct);
        var now = DateTimeOffset.UtcNow;

        await EnsureProjectStateAsync(connection, seed, now, ct);
        await UpsertWorkItemAsync(connection, seed, now, hasPriority, ct);
    }

    /// <summary>Upserts each seed in order.</summary>
    public async Task SeedManyAsync(IEnumerable<WorkItemSeed> seeds, CancellationToken ct = default)
    {
        foreach (var seed in seeds)
        {
            await SeedAsync(seed, ct);
        }
    }

    /// <summary>Lists stored work items, optionally filtered to one source, ordered by id.</summary>
    public async Task<IReadOnlyList<WorkItemSeedRow>> ListAsync(
        SourceId? source = null,
        CancellationToken ct = default)
    {
        using var connection = factory.CreateConnection();
        var hasPriority = await HasPriorityColumnAsync(connection, ct);

        var priorityColumn = hasPriority ? ", priority" : string.Empty;
        var commandText =
            "SELECT id, source_id, site_project_id, kind, status, lane, due_at_utc," +
            " interval_minutes, attempt_count" + priorityColumn +
            " FROM admin_work_items" +
            " WHERE (@source IS NULL OR source_id = @source)" +
            " ORDER BY id";

        using var command = connection.CreateCommand();
        // priorityColumn varies only between two fixed literals based on a PRAGMA
        // schema probe — the column may not exist yet; all values stay parameterized.
#pragma warning disable S2077
        command.CommandText = commandText;
#pragma warning restore S2077
        command.Parameters.AddWithValue("@source", source?.ToString() is { } sourceText ? sourceText : DBNull.Value);

        var rows = new List<WorkItemSeedRow>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rows.Add(new WorkItemSeedRow(
                Id: reader.GetInt64(0),
                SourceId: reader.GetString(1),
                SiteProjectId: reader.GetInt64(2),
                Kind: reader.GetString(3),
                Status: reader.GetString(4),
                Lane: reader.GetInt32(5),
                DueAtUtc: reader.GetString(6),
                IntervalMinutes: reader.GetDouble(7),
                AttemptCount: reader.GetInt32(8),
                Priority: hasPriority && !reader.IsDBNull(9) ? reader.GetInt64(9) : null));
        }

        return rows;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<bool> HasPriorityColumnAsync(SqliteConnection connection, CancellationToken ct)
    {
        if (_hasPriorityColumn is { } cached)
        {
            return cached;
        }

        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA table_info(admin_work_items)";
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                columns.Add(reader.GetString(1));
            }
        }

        _hasPriorityColumn = columns.Contains("priority");
        return _hasPriorityColumn.Value;
    }

    /// <summary>
    /// Inserts a minimal <c>admin_project_state</c> parent when absent. The table
    /// itself FKs to <c>projects(source_id, site_project_id)</c>, so this only
    /// succeeds when a projects row already exists for the key — seed projects
    /// through the repository/ProjectGenerator first.
    /// </summary>
    private static async Task EnsureProjectStateAsync(
        SqliteConnection connection,
        WorkItemSeed seed,
        DateTimeOffset now,
        CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO admin_project_state
                (source_id, site_project_id, first_observed_at_utc, current_status,
                 current_proposal_count, tracking_state, lane, scheduled_interval_min,
                 next_recheck_at_utc, last_observed_at_utc)
            VALUES
                (@source, @project, @now, NULL, 0, 'Active', 1, 2, @now, @now);
            """;
        command.Parameters.AddWithValue("@source", seed.Source.ToString());
        command.Parameters.AddWithValue("@project", seed.SiteProjectId);
        command.Parameters.AddWithValue("@now", FormatUtc(now));
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task UpsertWorkItemAsync(
        SqliteConnection connection,
        WorkItemSeed seed,
        DateTimeOffset now,
        bool hasPriority,
        CancellationToken ct)
    {
        var isProcessing = seed.Status == WorkItemStatusSeed.Processing;
        var hasError = seed.Status is WorkItemStatusSeed.Retryable or WorkItemStatusSeed.Failed;
        var isCompleted = seed.Status == WorkItemStatusSeed.Completed;
        var priorityColumn = hasPriority ? ", priority" : string.Empty;
        var priorityValue = hasPriority ? ", @priority" : string.Empty;
        var priorityUpdate = hasPriority ? ",\n                priority = excluded.priority" : string.Empty;

        using var command = connection.CreateCommand();
        // {{priorityColumn}}/{{priorityValue}}/{{priorityUpdate}} interpolate only
        // fixed literals chosen by the PRAGMA schema probe — the column may not
        // exist yet; every value stays parameterized.
#pragma warning disable S2077
        command.CommandText = $$"""
            INSERT INTO admin_work_items
                (source_id, site_project_id, kind, status, lane, due_at_utc,
                 interval_minutes, attempt_count, lease_token, lease_until_utc,
                 last_error_code, last_error_at_utc, created_at_utc, completed_at_utc{{priorityColumn}})
            VALUES
                (@source, @project, @kind, @status, @lane, @due,
                 @interval, @attempts, @leaseToken, @leaseUntil,
                 @errorCode, @errorAt, @created, @completed{{priorityValue}})
            ON CONFLICT(source_id, site_project_id, kind) DO UPDATE SET
                status = excluded.status,
                lane = excluded.lane,
                due_at_utc = excluded.due_at_utc,
                interval_minutes = excluded.interval_minutes,
                attempt_count = excluded.attempt_count,
                lease_token = excluded.lease_token,
                lease_until_utc = excluded.lease_until_utc,
                last_error_code = excluded.last_error_code,
                last_error_at_utc = excluded.last_error_at_utc,
                completed_at_utc = excluded.completed_at_utc{{priorityUpdate}};
            """;
#pragma warning restore S2077

        command.Parameters.AddWithValue("@source", seed.Source.ToString());
        command.Parameters.AddWithValue("@project", seed.SiteProjectId);
        command.Parameters.AddWithValue("@kind", seed.Kind);
        command.Parameters.AddWithValue("@status", seed.Status.ToString().ToLowerInvariant());
        command.Parameters.AddWithValue("@lane", seed.Lane);
        command.Parameters.AddWithValue("@due", FormatUtc(seed.DueAtUtc));
        command.Parameters.AddWithValue("@interval", seed.IntervalMinutes);
        command.Parameters.AddWithValue("@attempts", seed.AttemptCount);
        command.Parameters.AddWithValue("@leaseToken", isProcessing ? Guid.NewGuid().ToString("N") : DBNull.Value);
        command.Parameters.AddWithValue(
            "@leaseUntil",
            isProcessing
                ? FormatUtc(now + (seed.LeaseRemaining ?? AdminIngestionStore.WorkLeaseDuration))
                : DBNull.Value);
        command.Parameters.AddWithValue("@errorCode", hasError ? SeedErrorCode : DBNull.Value);
        command.Parameters.AddWithValue("@errorAt", hasError ? FormatUtc(now) : DBNull.Value);
        command.Parameters.AddWithValue("@created", FormatUtc(now));
        command.Parameters.AddWithValue("@completed", isCompleted ? FormatUtc(now) : DBNull.Value);
        if (hasPriority)
        {
            command.Parameters.AddWithValue("@priority", seed.Priority);
        }

        await command.ExecuteNonQueryAsync(ct);
    }

    private static string FormatUtc(DateTimeOffset value) =>
        CanonicalTimestamp.FormatUtc(UtcInstant.From(value));
}
