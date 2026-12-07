using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;

namespace MostaqlK.Admin.Ingestion;

public sealed class AdminIngestionStore
{
    public const int MaxAttempts = 5;
    public static readonly TimeSpan WorkLeaseDuration = TimeSpan.FromMinutes(2);
    public const int MaxDiscoveryRows = 500;
    public const int MaxLifecycleBatch = 100;

    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly SourceRegistry _registry;

    public AdminIngestionStore(SqliteConnectionFactory connectionFactory, SourceRegistry registry)
    {
        _connectionFactory = connectionFactory;
        _registry = registry;
        IngestionSchema.Ensure(connectionFactory);
        InitializeSources(registry.All.Select(descriptor => descriptor.Id));
    }

    public void InitializeSources(IEnumerable<SourceId> sources)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        foreach (var source in sources)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR IGNORE INTO admin_source_state
                    (source_id, next_discovery_at_utc, effective_rpm)
                VALUES (@source, @now, @rpm);
                """;
            command.Parameters.AddWithValue("@source", source.Value);
            command.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("@rpm", _registry.Get(source).DefaultRequestsPerMinute);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public async Task<DiscoveryLease?> ReserveDiscoveryAsync(
        SourceId source,
        bool force,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var token = Guid.NewGuid().ToString("N");
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE admin_source_state
            SET discovery_lease_token = @token,
                discovery_lease_until_utc = @leaseUntil,
                next_discovery_at_utc = CASE WHEN @force = 1 THEN @next ELSE next_discovery_at_utc END
            WHERE source_id = @source
              AND (discovery_lease_until_utc IS NULL OR discovery_lease_until_utc <= @now)
              AND (@force = 1 OR next_discovery_at_utc <= @now)
            RETURNING source_id, discovery_lease_token;
            """;
        command.Parameters.AddWithValue("@token", token);
        command.Parameters.AddWithValue("@leaseUntil", now.Add(WorkLeaseDuration).ToString("O"));
        command.Parameters.AddWithValue("@next", now.Add(TimeSpan.FromMinutes(1)).ToString("O"));
        command.Parameters.AddWithValue("@force", force ? 1 : 0);
        command.Parameters.AddWithValue("@source", source.Value);
        command.Parameters.AddWithValue("@now", now.ToString("O"));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new DiscoveryLease(source, token, now, now.Add(WorkLeaseDuration));
    }

    public async Task ReleaseDiscoveryAsync(
        DiscoveryLease lease,
        DomainError? error,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE admin_source_state
            SET discovery_lease_token = NULL,
                discovery_lease_until_utc = NULL,
                next_discovery_at_utc = @next,
                last_discovery_at_utc = @now,
                last_success_at_utc = CASE WHEN @succeeded = 1 THEN @now ELSE last_success_at_utc END,
                last_error_code = CASE WHEN @succeeded = 1 THEN NULL ELSE @errorCode END
            WHERE source_id = @source AND discovery_lease_token = @token;
            """;
        command.Parameters.AddWithValue("@next", now.Add(TimeSpan.FromMinutes(1)).ToString("O"));
        command.Parameters.AddWithValue("@now", now.ToString("O"));
        command.Parameters.AddWithValue("@succeeded", error is null ? 1 : 0);
        command.Parameters.AddWithValue("@errorCode", (object?)error?.Code ?? DBNull.Value);
        command.Parameters.AddWithValue("@source", lease.Source.Value);
        command.Parameters.AddWithValue("@token", lease.FencingToken);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateSourceAuthModeAsync(
        SourceId source,
        string authMode,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE admin_source_state SET auth_mode = @mode WHERE source_id = @source;";
        command.Parameters.AddWithValue("@mode", authMode);
        command.Parameters.AddWithValue("@source", source.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateSourceErrorAsync(
        SourceId source,
        string? errorCode,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE admin_source_state SET last_error_code = @error WHERE source_id = @source;";
        command.Parameters.AddWithValue("@error", (object?)errorCode ?? DBNull.Value);
        command.Parameters.AddWithValue("@source", source.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateSourcePolicyAsync(
        SourceId source,
        double effectiveRpm,
        DateTimeOffset? coldFrozenUntilUtc,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE admin_source_state
            SET effective_rpm = @rpm, cold_frozen_until_utc = @coldUntil
            WHERE source_id = @source;
            """;
        command.Parameters.AddWithValue("@rpm", effectiveRpm);
        command.Parameters.AddWithValue("@coldUntil", (object?)coldFrozenUntilUtc?.ToString("O") ?? DBNull.Value);
        command.Parameters.AddWithValue("@source", source.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<DiscoveryBatchOutcome> SaveDiscoveryBatchAsync(
        SourceId source,
        IReadOnlyList<ProjectSummary> summaries,
        IReadOnlySet<SourceProjectId> newProjectIds,
        string authMode,
        CancellationToken cancellationToken,
        string? discoveryFencingToken = null)
    {
        var now = DateTimeOffset.UtcNow;
        var seen = 0;
        var reopened = 0;
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();

        if (discoveryFencingToken is not null)
        {
            using var fence = connection.CreateCommand();
            fence.Transaction = transaction;
            fence.CommandText = """
                SELECT 1 FROM admin_source_state
                WHERE source_id = @source
                  AND discovery_lease_token = @token
                  AND discovery_lease_until_utc > @now;
                """;
            fence.Parameters.AddWithValue("@source", source.Value);
            fence.Parameters.AddWithValue("@token", discoveryFencingToken);
            fence.Parameters.AddWithValue("@now", now.ToString("O"));
            if (await fence.ExecuteScalarAsync(cancellationToken) is null)
            {
                return new DiscoveryBatchOutcome(0, 0, 0, Fenced: true);
            }
        }

        foreach (var summary in summaries.Take(MaxDiscoveryRows))
        {
            if (summary.Source != source || summary.ProjectId <= 0)
            {
                continue;
            }

            seen++;
            var key = new SourceProjectId(source, summary.ProjectId);
            var previousState = await ReadTrackingStateAsync(connection, transaction, key, cancellationToken);
            var isNew = previousState is null;
            var isReopened = previousState is not null && previousState != TrackingState.Active;

            await UpsertSummaryAsync(connection, transaction, summary, now, cancellationToken);
            await UpsertListingStateAsync(
                connection,
                transaction,
                key,
                summary,
                now,
                isReopened,
                cancellationToken);
            if (isReopened)
            {
                await ResetLifecycleWorkAsync(connection, transaction, key, now, cancellationToken);
            }

            await InsertSnapshotAsync(
                connection,
                transaction,
                key,
                summary.ProjectStatus,
                summary.ProposalCount,
                summary.Budget,
                SummaryHash(summary),
                SnapshotHash(summary),
                summary.EnrichmentStatus,
                authMode,
                discoveryFencingToken ?? "discovery",
                now,
                cancellationToken);

            if (isNew || isReopened || newProjectIds.Contains(key))
            {
                await UpsertEnrichmentWorkAsync(
                    connection,
                    transaction,
                    key,
                    now,
                    resetAttempts: isNew || isReopened,
                    cancellationToken);
            }

            if (isReopened)
            {
                reopened++;
                await InsertLifecycleEventAsync(
                    connection,
                    transaction,
                    key,
                    "reopened",
                    previousState?.ToString(),
                    TrackingState.Active.ToString(),
                    summary.ProjectStatus,
                    summary.ProjectStatus,
                    "discovery",
                    now,
                    null,
                    cancellationToken);
            }
        }

        if (discoveryFencingToken is not null)
        {
            using var fence = connection.CreateCommand();
            fence.Transaction = transaction;
            fence.CommandText = """
                SELECT 1 FROM admin_source_state
                WHERE source_id = @source
                  AND discovery_lease_token = @token
                  AND discovery_lease_until_utc > @now;
                """;
            fence.Parameters.AddWithValue("@source", source.Value);
            fence.Parameters.AddWithValue("@token", discoveryFencingToken);
            fence.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
            if (await fence.ExecuteScalarAsync(cancellationToken) is null)
            {
                return new DiscoveryBatchOutcome(0, 0, 0, Fenced: true);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return new DiscoveryBatchOutcome(seen, newProjectIds.Count, reopened);
    }

    public async Task<IReadOnlySet<int>> GetDueWorkLanesAsync(
        SourceId source,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DISTINCT w.lane
            FROM admin_work_items w
            WHERE w.source_id = @source
              AND w.due_at_utc <= @now
              AND (w.status IN ('pending', 'retryable')
                   OR (w.status = 'processing' AND w.lease_until_utc <= @now))
              AND NOT EXISTS (
                  SELECT 1 FROM admin_work_items other
                  WHERE other.source_id = w.source_id
                    AND other.site_project_id = w.site_project_id
                    AND other.id != w.id
                    AND other.status = 'processing'
                    AND other.lease_until_utc > @now
              );
            """;
        command.Parameters.AddWithValue("@source", source.Value);
        command.Parameters.AddWithValue("@now", nowUtc.ToString("O"));
        var lanes = new HashSet<int>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            lanes.Add(reader.GetInt32(0));
        }

        return lanes;
    }

    public async Task<WorkLease?> ClaimNextAsync(
        SourceId source,
        int lane,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var token = Guid.NewGuid().ToString("N");
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE admin_work_items
            SET status = 'processing',
                lease_token = @token,
                lease_until_utc = @leaseUntil
            WHERE id = (
                SELECT w.id
                FROM admin_work_items w
                WHERE w.source_id = @source
                  AND w.lane = @lane
                  AND w.due_at_utc <= @now
                  AND (w.status IN ('pending', 'retryable')
                       OR (w.status = 'processing' AND w.lease_until_utc <= @now))
                  AND NOT EXISTS (
                      SELECT 1 FROM admin_work_items other
                      WHERE other.source_id = w.source_id
                        AND other.site_project_id = w.site_project_id
                        AND other.id != w.id
                        AND other.status = 'processing'
                        AND other.lease_until_utc > @now
                  )
                ORDER BY
                    ((julianday(@now) - julianday(w.due_at_utc)) * 1440.0)
                        / MAX(1.0, w.interval_minutes) DESC,
                    w.due_at_utc ASC,
                    w.id ASC
                LIMIT 1
            )
            RETURNING id, source_id, site_project_id, kind, lane, attempt_count, lease_token;
            """;
        command.Parameters.AddWithValue("@token", token);
        command.Parameters.AddWithValue("@leaseUntil", now.Add(WorkLeaseDuration).ToString("O"));
        command.Parameters.AddWithValue("@source", source.Value);
        command.Parameters.AddWithValue("@lane", lane);
        command.Parameters.AddWithValue("@now", now.ToString("O"));

        WorkLease? claimed;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            claimed = new WorkLease(
                reader.GetInt64(0),
                SourceId.From(reader.GetString(1)),
                reader.GetInt64(2),
                Enum.Parse<IngestionWorkKind>(reader.GetString(3), ignoreCase: true),
                reader.GetInt32(4),
                reader.GetInt32(5),
                reader.GetString(6),
                now,
                now,
                null,
                null,
                0,
                TrackingState.Active,
                0,
                0);
        }

        using var stateCommand = connection.CreateCommand();
        stateCommand.CommandText = """
            SELECT first_observed_at_utc, reopened_at_utc, current_status,
                   current_proposal_count, tracking_state, unchanged_streak, missing_count
            FROM admin_project_state
            WHERE source_id = @source AND site_project_id = @project;
            """;
        stateCommand.Parameters.AddWithValue("@source", claimed.Source.Value);
        stateCommand.Parameters.AddWithValue("@project", claimed.ProjectId);
        await using var stateReader = await stateCommand.ExecuteReaderAsync(cancellationToken);
        if (!await stateReader.ReadAsync(cancellationToken))
        {
            return claimed;
        }

        return claimed with
        {
            FirstObservedAtUtc = ParseDate(stateReader.GetString(0)),
            ReopenedAtUtc = stateReader.IsDBNull(1) ? null : ParseDate(stateReader.GetString(1)),
            CurrentStatus = stateReader.IsDBNull(2) ? null : stateReader.GetString(2),
            CurrentProposalCount = stateReader.GetInt32(3),
            TrackingState = Enum.Parse<TrackingState>(stateReader.GetString(4), ignoreCase: true),
            UnchangedStreak = stateReader.GetInt32(5),
            MissingCount = stateReader.GetInt32(6),
        };
    }

    public async Task<int> GetDueLifecycleCountAsync(
        SourceId source,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM admin_project_state
            WHERE source_id = @source
              AND tracking_state != 'Settled'
              AND next_recheck_at_utc <= @now;
            """;
        command.Parameters.AddWithValue("@source", source.Value);
        command.Parameters.AddWithValue("@now", nowUtc.ToString("O"));
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }

    public async Task<IReadOnlySet<int>> GetDueLifecycleLanesAsync(
        SourceId source,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DISTINCT p.lane
            FROM admin_project_state p
            WHERE p.source_id = @source
              AND p.tracking_state != 'Settled'
              AND p.next_recheck_at_utc <= @now
              AND NOT EXISTS (
                  SELECT 1 FROM admin_work_items w
                  WHERE w.source_id = p.source_id
                    AND w.site_project_id = p.site_project_id
                    AND w.kind = 'lifecycle'
                    AND w.status IN ('pending', 'retryable', 'processing', 'failed')
              );
            """;
        command.Parameters.AddWithValue("@source", source.Value);
        command.Parameters.AddWithValue("@now", nowUtc.ToString("O"));
        var lanes = new HashSet<int>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            lanes.Add(reader.GetInt32(0));
        }

        return lanes;
    }

    public async Task<int> EnqueueDueLifecycleBatchAsync(
        SourceId source,
        int lane,
        int limit,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var select = connection.CreateCommand();
        select.Transaction = transaction;
        select.CommandText = """
            SELECT p.site_project_id, p.next_recheck_at_utc, p.scheduled_interval_min
            FROM admin_project_state p
            WHERE p.source_id = @source
              AND p.lane = @lane
              AND p.tracking_state != 'Settled'
              AND p.next_recheck_at_utc <= @now
              AND NOT EXISTS (
                  SELECT 1 FROM admin_work_items w
                  WHERE w.source_id = p.source_id
                    AND w.site_project_id = p.site_project_id
                    AND w.kind = 'lifecycle'
                    AND w.status IN ('pending', 'retryable', 'processing', 'failed')
              )
            ORDER BY
                ((julianday(@now) - julianday(p.next_recheck_at_utc)) * 1440.0)
                    / MAX(1.0, p.scheduled_interval_min) DESC,
                p.next_recheck_at_utc ASC,
                p.site_project_id ASC
            LIMIT @limit;
            """;
        select.Parameters.AddWithValue("@source", source.Value);
        select.Parameters.AddWithValue("@lane", lane);
        select.Parameters.AddWithValue("@now", now.ToString("O"));
        select.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, MaxLifecycleBatch));

        var rows = new List<(long ProjectId, string DueAt, double Interval)>();
        await using (var reader = await select.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add((reader.GetInt64(0), reader.GetString(1), reader.GetDouble(2)));
            }
        }

        foreach (var row in rows)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO admin_work_items
                    (source_id, site_project_id, kind, status, lane, due_at_utc,
                     interval_minutes, attempt_count, created_at_utc)
                VALUES
                    (@source, @project, 'lifecycle', 'pending', @lane, @due,
                     @interval, 0, @created)
                ON CONFLICT(source_id, site_project_id, kind) DO UPDATE SET
                    status = 'pending',
                    lane = excluded.lane,
                    due_at_utc = excluded.due_at_utc,
                    interval_minutes = excluded.interval_minutes,
                    attempt_count = 0,
                    lease_token = NULL,
                    lease_until_utc = NULL,
                    last_error_code = NULL,
                    last_error_at_utc = NULL,
                    completed_at_utc = NULL
                WHERE admin_work_items.status = 'completed';
                """;
            insert.Parameters.AddWithValue("@source", source.Value);
            insert.Parameters.AddWithValue("@project", row.ProjectId);
            insert.Parameters.AddWithValue("@lane", lane);
            insert.Parameters.AddWithValue("@due", row.DueAt);
            insert.Parameters.AddWithValue("@interval", row.Interval);
            insert.Parameters.AddWithValue("@created", now.ToString("O"));
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return rows.Count;
    }

    public async Task<CommitOutcome> CommitAsync(
        WorkLease lease,
        ProjectDetails details,
        LifecycleDecision decision,
        string authMode,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        if (!await GuardLeaseAsync(connection, transaction, lease, now, cancellationToken))
        {
            return new CommitOutcome(Fenced: true, EnrichmentFailed: false);
        }

        var key = new SourceProjectId(lease.Source, lease.ProjectId);
        var enrichmentFailed = details.EnrichmentStatus != EnrichmentStatus.Enriched;
        if (enrichmentFailed)
        {
            await MarkProjectEnrichmentFailedAsync(connection, transaction, key, IngestionErrors.DetailsIncomplete(), cancellationToken);
        }
        else
        {
            if (details.Owner.OwnerId > 0)
            {
                details.Owner.Source = lease.Source;
                await UpsertOwnerAsync(connection, transaction, details.Owner, now, cancellationToken);
            }

            await UpsertDetailsProjectAsync(connection, transaction, details, now, cancellationToken);
            await ReplaceSkillsAndAssetsAsync(connection, transaction, key, details, cancellationToken);
            if (details.Bidders.Count > 0)
            {
                await ReplaceBiddersAndObservationsAsync(connection, transaction, key, details, lease.ObservedAtUtc, cancellationToken);
            }

            await RefreshProjectFtsAsync(connection, transaction, InternalId(key.Source, key.ProjectId), cancellationToken);
        }

        await InsertSnapshotAsync(
            connection,
            transaction,
            key,
            details.ProjectStatus,
            details.ProposalCount,
            details.Budget,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(details.Description))).ToLowerInvariant(),
            SnapshotHash(details),
            details.EnrichmentStatus,
            authMode,
            lease.FencingToken,
            lease.ObservedAtUtc,
            cancellationToken);

        await UpdateStateAfterCommitAsync(
            connection,
            transaction,
            lease,
            details,
            decision,
            enrichmentFailed,
            cancellationToken);
        await InsertLifecycleEventAsync(
            connection,
            transaction,
            key,
            lease.Kind == IngestionWorkKind.Enrichment
                ? enrichmentFailed ? "enrichment_failed" : "enriched"
                : "rechecked",
            lease.CurrentStatus,
            enrichmentFailed ? lease.CurrentStatus : details.ProjectStatus,
            lease.TrackingState.ToString(),
            enrichmentFailed ? lease.TrackingState.ToString() : decision.State.ToString(),
            lease.FencingToken,
            lease.ObservedAtUtc,
            enrichmentFailed ? IngestionErrors.DetailsIncomplete().Code : null,
            cancellationToken);

        using var complete = connection.CreateCommand();
        complete.Transaction = transaction;
        complete.CommandText = """
            UPDATE admin_work_items
            SET status = @status,
                lease_token = NULL,
                lease_until_utc = NULL,
                last_error_code = @error,
                last_error_at_utc = @errorAt,
                completed_at_utc = @completed
            WHERE id = @id AND lease_token = @token AND status = 'processing';
            """;
        complete.Parameters.AddWithValue("@status", enrichmentFailed ? "failed" : "completed");
        complete.Parameters.AddWithValue("@error", enrichmentFailed ? IngestionErrors.DetailsIncomplete().Code : DBNull.Value);
        complete.Parameters.AddWithValue("@errorAt", enrichmentFailed ? now.ToString("O") : DBNull.Value);
        complete.Parameters.AddWithValue("@completed", now.ToString("O"));
        complete.Parameters.AddWithValue("@id", lease.WorkItemId);
        complete.Parameters.AddWithValue("@token", lease.FencingToken);
        var completedRows = await complete.ExecuteNonQueryAsync(cancellationToken);
        if (completedRows != 1)
        {
            return new CommitOutcome(Fenced: true, EnrichmentFailed: false);
        }

        await transaction.CommitAsync(cancellationToken);
        return new CommitOutcome(Fenced: false, enrichmentFailed);
    }

    public async Task<bool> MarkFailureAsync(
        WorkLease lease,
        DomainError error,
        bool terminal,
        bool missing,
        TimeSpan? retryDelay,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        if (!await GuardLeaseAsync(connection, transaction, lease, now, cancellationToken))
        {
            return false;
        }

        var missingCount = lease.MissingCount + (missing ? 1 : 0);
        terminal = terminal || lease.Attempt >= MaxAttempts || (missing && missingCount >= 2);
        var delay = retryDelay
            ?? (IsRateLimit(error.Code) ? TimeSpan.FromMinutes(10) : ComputeBackoff(lease.Attempt));
        var key = new SourceProjectId(lease.Source, lease.ProjectId);

        using var state = connection.CreateCommand();
        state.Transaction = transaction;
        state.CommandText = """
            UPDATE admin_project_state
            SET missing_count = @missingCount,
                last_error_code = @error,
                last_observed_at_utc = @now,
                current_status = CASE WHEN @markDeleted = 1 THEN 'Deleted' ELSE current_status END,
                tracking_state = CASE WHEN @markDeleted = 1 THEN 'Settled' ELSE tracking_state END,
                close_reason = CASE WHEN @markDeleted = 1 THEN 'Deleted' ELSE close_reason END,
                next_recheck_at_utc = CASE WHEN @markDeleted = 1 THEN NULL ELSE next_recheck_at_utc END
            WHERE source_id = @source AND site_project_id = @project;
            """;
        state.Parameters.AddWithValue("@missingCount", missingCount);
        state.Parameters.AddWithValue("@error", error.Code);
        state.Parameters.AddWithValue("@now", now.ToString("O"));
        state.Parameters.AddWithValue("@markDeleted", missing && missingCount >= 2 ? 1 : 0);
        state.Parameters.AddWithValue("@source", lease.Source.Value);
        state.Parameters.AddWithValue("@project", lease.ProjectId);
        await state.ExecuteNonQueryAsync(cancellationToken);

        // Same diagnosable-half rule as the desktop backlog path: the projects row carries the
        // bounded failure detail on every attempt, and flips to Failed only when terminal —
        // a later successful UpsertDetailsProjectAsync clears both columns again.
        using var projectStamp = connection.CreateCommand();
        projectStamp.Transaction = transaction;
        projectStamp.CommandText = """
            UPDATE projects
            SET enrichment_status = CASE WHEN @terminal = 1 THEN 'Failed' ELSE enrichment_status END,
                enrichment_error = @detail,
                enrichment_error_at = @now
            WHERE source_id = @source AND site_project_id = @project;
            """;
        projectStamp.Parameters.AddWithValue("@terminal", terminal ? 1 : 0);
        projectStamp.Parameters.AddWithValue("@detail", error.PersistenceDetail());
        projectStamp.Parameters.AddWithValue("@now", now.ToString("O"));
        projectStamp.Parameters.AddWithValue("@source", lease.Source.Value);
        projectStamp.Parameters.AddWithValue("@project", lease.ProjectId);
        await projectStamp.ExecuteNonQueryAsync(cancellationToken);

        using var work = connection.CreateCommand();
        work.Transaction = transaction;
        work.CommandText = """
            UPDATE admin_work_items
            SET status = @status,
                due_at_utc = CASE WHEN @terminal = 1 THEN due_at_utc ELSE @due END,
                lease_token = NULL,
                lease_until_utc = NULL,
                last_error_code = @error,
                last_error_at_utc = @now,
                completed_at_utc = @completed
            WHERE id = @id AND lease_token = @token AND status = 'processing';
            """;
        work.Parameters.AddWithValue("@status", terminal ? "failed" : "retryable");
        work.Parameters.AddWithValue("@terminal", terminal ? 1 : 0);
        work.Parameters.AddWithValue("@due", now.Add(delay).ToString("O"));
        work.Parameters.AddWithValue("@error", error.Code);
        work.Parameters.AddWithValue("@now", now.ToString("O"));
        work.Parameters.AddWithValue("@completed", terminal ? now.ToString("O") : DBNull.Value);
        work.Parameters.AddWithValue("@id", lease.WorkItemId);
        work.Parameters.AddWithValue("@token", lease.FencingToken);
        var rows = await work.ExecuteNonQueryAsync(cancellationToken);
        if (rows != 1)
        {
            return false;
        }

        await InsertLifecycleEventAsync(
            connection,
            transaction,
            key,
            missing ? "missing" : "failed",
            lease.CurrentStatus,
            missing && missingCount >= 2 ? "Deleted" : lease.CurrentStatus,
            lease.TrackingState.ToString(),
            missing && missingCount >= 2 ? TrackingState.Settled.ToString() : lease.TrackingState.ToString(),
            lease.FencingToken,
            now,
            error.Code,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> RenewWorkLeaseAsync(WorkLease lease, CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE admin_work_items SET lease_until_utc = @leaseUntil
            WHERE id = @id AND lease_token = @token AND status = 'processing';
            """;
        command.Parameters.AddWithValue("@leaseUntil", DateTimeOffset.UtcNow.Add(WorkLeaseDuration).ToString("O"));
        command.Parameters.AddWithValue("@id", lease.WorkItemId);
        command.Parameters.AddWithValue("@token", lease.FencingToken);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <summary>
    /// Atomically starts the single execution attempt owned by a claimed lease and renews it.
    /// </summary>
    public async Task<WorkLease?> StartWorkExecutionAsync(
        WorkLease lease,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE admin_work_items
            SET attempt_count = attempt_count + 1,
                lease_until_utc = @leaseUntil
            WHERE id = @id
              AND lease_token = @token
              AND status = 'processing'
              AND attempt_count = @expectedAttempt
            RETURNING attempt_count;
            """;
        command.Parameters.AddWithValue("@leaseUntil", now.Add(WorkLeaseDuration).ToString("O"));
        command.Parameters.AddWithValue("@id", lease.WorkItemId);
        command.Parameters.AddWithValue("@token", lease.FencingToken);
        command.Parameters.AddWithValue("@expectedAttempt", lease.Attempt);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return lease with
        {
            Attempt = reader.GetInt32(0),
            ObservedAtUtc = now,
        };
    }

    /// <summary>
    /// Releases a claimed lease before execution without consuming an attempt or applying
    /// execution-failure terminal rules.
    /// </summary>
    public async Task ReleaseLeaseAsync(
        WorkLease lease,
        DomainError error,
        TimeSpan retryDelay,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        if (!await GuardLeaseAsync(connection, transaction, lease, now, cancellationToken))
        {
            return;
        }

        using var state = connection.CreateCommand();
        state.Transaction = transaction;
        state.CommandText = """
            UPDATE admin_project_state
            SET last_error_code = @error
            WHERE source_id = @source AND site_project_id = @project;
            """;
        state.Parameters.AddWithValue("@error", error.Code);
        state.Parameters.AddWithValue("@source", lease.Source.Value);
        state.Parameters.AddWithValue("@project", lease.ProjectId);
        await state.ExecuteNonQueryAsync(cancellationToken);

        using var work = connection.CreateCommand();
        work.Transaction = transaction;
        work.CommandText = """
            UPDATE admin_work_items
            SET status = 'retryable',
                due_at_utc = @due,
                lease_token = NULL,
                lease_until_utc = NULL,
                last_error_code = @error,
                last_error_at_utc = @now,
                completed_at_utc = NULL
            WHERE id = @id AND lease_token = @token AND status = 'processing';
            """;
        work.Parameters.AddWithValue("@due", now.Add(retryDelay).ToString("O"));
        work.Parameters.AddWithValue("@error", error.Code);
        work.Parameters.AddWithValue("@now", now.ToString("O"));
        work.Parameters.AddWithValue("@id", lease.WorkItemId);
        work.Parameters.AddWithValue("@token", lease.FencingToken);
        var rows = await work.ExecuteNonQueryAsync(cancellationToken);
        if (rows != 1)
        {
            return;
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SourceOperationalSnapshot>> GetSourceSnapshotsAsync(
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.source_id, s.last_discovery_at_utc, s.last_success_at_utc,
                   s.last_error_code, s.auth_mode, s.effective_rpm,
                   s.discovery_lease_until_utc,
                   (SELECT COUNT(*) FROM admin_work_items w
                    WHERE w.source_id = s.source_id
                      AND w.status IN ('pending', 'retryable', 'processing'))
            FROM admin_source_state s;
            """;
        var snapshots = new List<SourceOperationalSnapshot>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            snapshots.Add(new SourceOperationalSnapshot(
                SourceId.From(reader.GetString(0)),
                reader.IsDBNull(1) ? null : ParseDate(reader.GetString(1)),
                reader.IsDBNull(2) ? null : ParseDate(reader.GetString(2)),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetString(4),
                reader.GetDouble(5),
                reader.IsDBNull(6) ? null : ParseDate(reader.GetString(6)),
                reader.GetInt32(7)));
        }

        return snapshots;
    }

    public async Task<JobRunSnapshot?> GetRunAsync(string logicalRunKey, CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT logical_run_key, kind, source_id, hangfire_job_id, status,
                   created_at_utc, error_code
            FROM job_runs WHERE logical_run_key = @key;
            """;
        command.Parameters.AddWithValue("@key", logicalRunKey);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadRun(reader) : null;
    }

    public async Task<IReadOnlyList<JobRunSnapshot>> GetQueuedManualPipelineRunsAsync(
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT logical_run_key, kind, source_id, hangfire_job_id, status,
                   created_at_utc, error_code
            FROM job_runs
            WHERE kind = 'pipeline'
              AND status = 'queued'
              AND logical_run_key LIKE 'pipeline:manual:%'
              AND (hangfire_job_id IS NULL OR hangfire_job_id = '')
            ORDER BY created_at_utc;
            """;
        var runs = new List<JobRunSnapshot>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            runs.Add(ReadRun(reader));
        }

        return runs;
    }

    public async Task<JobRunSnapshot> CreateManualRunAsync(
        string kind,
        string? source,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var active = connection.CreateCommand();
        active.Transaction = transaction;
        active.CommandText = """
            SELECT logical_run_key, kind, source_id, hangfire_job_id, status,
                   created_at_utc, error_code
            FROM job_runs
            WHERE kind = @kind
              AND (@source IS NULL AND source_id IS NULL OR source_id = @source)
              AND status IN ('queued', 'running')
            ORDER BY created_at_utc DESC
            LIMIT 1;
            """;
        active.Parameters.AddWithValue("@kind", kind);
        active.Parameters.AddWithValue("@source", (object?)source ?? DBNull.Value);
        await using (var reader = await active.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                return ReadRun(reader);
            }
        }

        var runKey = $"{kind}:manual:{source ?? "all"}:{now.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}:{Guid.NewGuid():N}";
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT INTO job_runs
                (logical_run_key, kind, source_id, status, created_at_utc)
            VALUES (@key, @kind, @source, 'queued', @created);
            """;
        insert.Parameters.AddWithValue("@key", runKey);
        insert.Parameters.AddWithValue("@kind", kind);
        insert.Parameters.AddWithValue("@source", (object?)source ?? DBNull.Value);
        insert.Parameters.AddWithValue("@created", now.ToString("O"));
        await insert.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (await GetRunAsync(runKey, cancellationToken))!;
    }

    public async Task<JobRunLease> StartRunAsync(
        string kind,
        string logicalRunKey,
        string? source,
        string? hangfireJobId,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var token = Guid.NewGuid().ToString("N");
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT OR IGNORE INTO job_runs
                (logical_run_key, kind, source_id, hangfire_job_id, status, created_at_utc)
            VALUES (@key, @kind, @source, @jobId, 'queued', @created);
            """;
        insert.Parameters.AddWithValue("@key", logicalRunKey);
        insert.Parameters.AddWithValue("@kind", kind);
        insert.Parameters.AddWithValue("@source", (object?)source ?? DBNull.Value);
        insert.Parameters.AddWithValue("@jobId", (object?)hangfireJobId ?? DBNull.Value);
        insert.Parameters.AddWithValue("@created", now.ToString("O"));
        await insert.ExecuteNonQueryAsync(cancellationToken);

        using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = """
            UPDATE job_runs
            SET status = 'running', fence_token = @token, started_at_utc = @now,
                hangfire_job_id = COALESCE(hangfire_job_id, @jobId)
            WHERE logical_run_key = @key AND status = 'queued';
            """;
        update.Parameters.AddWithValue("@token", token);
        update.Parameters.AddWithValue("@now", now.ToString("O"));
        update.Parameters.AddWithValue("@jobId", (object?)hangfireJobId ?? DBNull.Value);
        update.Parameters.AddWithValue("@key", logicalRunKey);
        var updated = await update.ExecuteNonQueryAsync(cancellationToken);

        JobRunSnapshot snapshot;
        using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = """
                SELECT logical_run_key, kind, source_id, hangfire_job_id, status,
                       created_at_utc, error_code
                FROM job_runs WHERE logical_run_key = @key;
                """;
            select.Parameters.AddWithValue("@key", logicalRunKey);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The durable job run disappeared after start.");
            }

            snapshot = ReadRun(reader);
        }

        await transaction.CommitAsync(cancellationToken);
        return new JobRunLease(
            snapshot.LogicalRunKey,
            updated == 1 ? token : string.Empty,
            CanExecute: updated == 1,
            snapshot.Status,
            snapshot.CreatedAtUtc);
    }

    public async Task CompleteRunAsync(
        JobRunLease lease,
        string status,
        string? errorCode,
        int itemsProcessed,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE job_runs
            SET status = @status, finished_at_utc = @now, error_code = @error,
                items_processed = @items
            WHERE logical_run_key = @key AND fence_token = @token AND status = 'running';
            """;
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@error", (object?)errorCode ?? DBNull.Value);
        command.Parameters.AddWithValue("@items", itemsProcessed);
        command.Parameters.AddWithValue("@key", lease.LogicalRunKey);
        command.Parameters.AddWithValue("@token", lease.FencingToken);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task BindHangfireJobAsync(
        string logicalRunKey,
        string hangfireJobId,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE job_runs SET hangfire_job_id = @jobId
            WHERE logical_run_key = @key AND (hangfire_job_id IS NULL OR hangfire_job_id = @jobId);
            """;
        command.Parameters.AddWithValue("@jobId", hangfireJobId);
        command.Parameters.AddWithValue("@key", logicalRunKey);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task MarkRunEnqueueFailedAsync(
        string logicalRunKey,
        string errorCode,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE job_runs
            SET status = 'failed', finished_at_utc = @now, error_code = @error
            WHERE logical_run_key = @key AND status = 'queued';
            """;
        command.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@error", errorCode);
        command.Parameters.AddWithValue("@key", logicalRunKey);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RecoverInterruptedRunsAsync(CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE job_runs
            SET status = 'failed', finished_at_utc = @now, error_code = 'INGEST-JOB-002'
            WHERE status = 'running' AND started_at_utc <= @cutoff;
            """;
        command.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@cutoff", DateTimeOffset.UtcNow.Subtract(TimeSpan.FromMinutes(10)).ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlySet<SourceProjectId>> GetActiveWorkIdsAsync(
        IReadOnlyCollection<SourceProjectId> candidates,
        CancellationToken cancellationToken)
    {
        var known = new HashSet<SourceProjectId>();
        foreach (var sourceGroup in candidates.GroupBy(key => key.Source))
        {
            foreach (var chunk in sourceGroup.Chunk(100))
            {
                using var connection = OpenConnection();
                using var command = connection.CreateCommand();
                var parameters = new List<string>();
                for (var index = 0; index < chunk.Length; index++)
                {
                    var name = $"@project{index}";
                    parameters.Add(name);
                    command.Parameters.AddWithValue(name, chunk[index].ProjectId);
                }

                command.CommandText = $"""
                    SELECT site_project_id FROM admin_work_items
                    WHERE source_id = @source
                      AND status IN ('pending', 'retryable', 'processing')
                      AND site_project_id IN ({string.Join(',', parameters)});
                    """;
                command.Parameters.AddWithValue("@source", sourceGroup.Key.Value);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    known.Add(new SourceProjectId(sourceGroup.Key, reader.GetInt64(0)));
                }
            }
        }

        return known;
    }

    private SqliteConnection OpenConnection()
    {
        var connection = _connectionFactory.CreateConnection();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = """
            PRAGMA foreign_keys = ON;
            PRAGMA synchronous = NORMAL;
            PRAGMA cache_size = -8000;
            PRAGMA wal_autocheckpoint = 4000;
            """;
        pragma.ExecuteNonQuery();
        return connection;
    }

    private static async Task<TrackingState?> ReadTrackingStateAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SourceProjectId key,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT tracking_state FROM admin_project_state
            WHERE source_id = @source AND site_project_id = @project;
            """;
        command.Parameters.AddWithValue("@source", key.Source.Value);
        command.Parameters.AddWithValue("@project", key.ProjectId);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull
            ? null
            : Enum.Parse<TrackingState>(value.ToString()!, ignoreCase: true);
    }

    private async Task UpsertSummaryAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ProjectSummary summary,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var internalId = InternalId(summary.Source, summary.ProjectId);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO projects
                (project_id, source_id, site_project_id, title, url, client_name, client_meta,
                 publish_time_number, publish_time_text, proposal_count, proposal_count_text,
                 description, budget, delivery_days, project_status, is_unread,
                 enrichment_status, discovered_at)
            VALUES
                (@projectId, @source, @siteProjectId, @title, @url, @clientName, @clientMeta,
                 @publishNumber, @publishText, @proposalCount, @proposalText,
                 @description, @budget, @deliveryDays, @status, @unread,
                 @enrichmentStatus, @discovered)
            ON CONFLICT(source_id, site_project_id) DO UPDATE SET
                title = excluded.title,
                url = excluded.url,
                client_name = excluded.client_name,
                client_meta = excluded.client_meta,
                publish_time_number = excluded.publish_time_number,
                publish_time_text = excluded.publish_time_text,
                proposal_count = excluded.proposal_count,
                proposal_count_text = excluded.proposal_count_text,
                description = CASE
                    WHEN projects.enrichment_status = 'Enriched' AND projects.description <> '' THEN projects.description
                    WHEN excluded.description = '' THEN projects.description
                    ELSE excluded.description
                END,
                budget = COALESCE(excluded.budget, projects.budget),
                delivery_days = COALESCE(excluded.delivery_days, projects.delivery_days),
                project_status = COALESCE(excluded.project_status, projects.project_status);
            """;
        AddSummaryParameters(command, summary, internalId, now);
        await command.ExecuteNonQueryAsync(cancellationToken);

        using var fts = connection.CreateCommand();
        fts.Transaction = transaction;
        fts.CommandText = """
            DELETE FROM projects_fts WHERE project_id = @projectId;
            INSERT INTO projects_fts (project_id, title, description, skills)
            SELECT project_id, title, COALESCE(description, ''),
                   COALESCE((SELECT group_concat(name, ' ') FROM project_skills WHERE project_id = @projectId), '')
            FROM projects WHERE project_id = @projectId;
            """;
        fts.Parameters.AddWithValue("@projectId", internalId);
        await fts.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task UpsertListingStateAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SourceProjectId key,
        ProjectSummary summary,
        DateTimeOffset now,
        bool reopened,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO admin_project_state
                (source_id, site_project_id, first_observed_at_utc, current_status,
                 current_proposal_count, tracking_state, lane, scheduled_interval_min,
                 next_recheck_at_utc, last_observed_at_utc)
            VALUES
                (@source, @project, @now, @status, @proposals, 'Active', 1, 2, @now, @now)
            ON CONFLICT(source_id, site_project_id) DO UPDATE SET
                current_status = COALESCE(excluded.current_status, admin_project_state.current_status),
                current_proposal_count = excluded.current_proposal_count,
                tracking_state = CASE WHEN @reopened = 1 THEN 'Active' ELSE admin_project_state.tracking_state END,
                lane = CASE WHEN @reopened = 1 THEN 1 ELSE admin_project_state.lane END,
                scheduled_interval_min = CASE WHEN @reopened = 1 THEN 2 ELSE admin_project_state.scheduled_interval_min END,
                unchanged_streak = CASE WHEN @reopened = 1 THEN 0 ELSE admin_project_state.unchanged_streak END,
                missing_count = CASE WHEN @reopened = 1 THEN 0 ELSE admin_project_state.missing_count END,
                close_reason = CASE WHEN @reopened = 1 THEN NULL ELSE admin_project_state.close_reason END,
                reopened_count = admin_project_state.reopened_count + @reopened,
                reopened_at_utc = CASE WHEN @reopened = 1 THEN @now ELSE admin_project_state.reopened_at_utc END,
                next_recheck_at_utc = CASE WHEN @reopened = 1 THEN @now ELSE admin_project_state.next_recheck_at_utc END,
                last_observed_at_utc = @now,
                last_error_code = NULL;
            """;
        command.Parameters.AddWithValue("@source", key.Source.Value);
        command.Parameters.AddWithValue("@project", key.ProjectId);
        command.Parameters.AddWithValue("@now", now.ToString("O"));
        command.Parameters.AddWithValue("@status", (object?)summary.ProjectStatus ?? DBNull.Value);
        command.Parameters.AddWithValue("@proposals", summary.ProposalCount);
        command.Parameters.AddWithValue("@reopened", reopened ? 1 : 0);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ResetLifecycleWorkAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SourceProjectId key,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE admin_work_items
            SET status = 'pending',
                lane = 1,
                due_at_utc = @now,
                interval_minutes = 2,
                attempt_count = 0,
                lease_token = NULL,
                lease_until_utc = NULL,
                last_error_code = NULL,
                last_error_at_utc = NULL,
                completed_at_utc = NULL
            WHERE source_id = @source
              AND site_project_id = @project
              AND kind = 'lifecycle'
              AND status = 'failed';
            """;
        command.Parameters.AddWithValue("@now", now.ToString("O"));
        command.Parameters.AddWithValue("@source", key.Source.Value);
        command.Parameters.AddWithValue("@project", key.ProjectId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task UpsertEnrichmentWorkAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SourceProjectId key,
        DateTimeOffset now,
        bool resetAttempts,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO admin_work_items
                (source_id, site_project_id, kind, status, lane, due_at_utc,
                 interval_minutes, attempt_count, created_at_utc)
            VALUES
                (@source, @project, 'enrichment', 'pending', 1, @now, 2, 0, @now)
            ON CONFLICT(source_id, site_project_id, kind) DO UPDATE SET
                status = 'pending',
                lane = 1,
                due_at_utc = @now,
                interval_minutes = 2,
                attempt_count = CASE WHEN @reset = 1 THEN 0 ELSE admin_work_items.attempt_count END,
                lease_token = NULL,
                lease_until_utc = NULL,
                last_error_code = NULL,
                last_error_at_utc = NULL,
                completed_at_utc = NULL;
            """;
        command.Parameters.AddWithValue("@source", key.Source.Value);
        command.Parameters.AddWithValue("@project", key.ProjectId);
        command.Parameters.AddWithValue("@now", now.ToString("O"));
        command.Parameters.AddWithValue("@reset", resetAttempts ? 1 : 0);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task MarkProjectEnrichmentFailedAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SourceProjectId key,
        DomainError error,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE projects
            SET enrichment_status = 'Failed',
                enrichment_error = @detail,
                enrichment_error_at = @at
            WHERE source_id = @source AND site_project_id = @project;
            """;
        command.Parameters.AddWithValue("@source", key.Source.Value);
        command.Parameters.AddWithValue("@project", key.ProjectId);
        command.Parameters.AddWithValue("@detail", error.PersistenceDetail());
        command.Parameters.AddWithValue("@at", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task UpsertOwnerAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        Owner owner,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO owners
                (owner_id, source_id, name, profile_url, avatar_url, rating,
                 completed_projects_count, hiring_rate_percent, registered_at,
                 open_projects_count, in_progress_projects_count,
                 ongoing_communications_count, last_seen_at)
            VALUES
                (@ownerId, @source, @name, @profile, @avatar, @rating,
                 @completed, @hiringRate, @registeredAt, @openProjects,
                 @inProgress, @communications, @lastSeen)
            ON CONFLICT(source_id, owner_id) DO UPDATE SET
                last_seen_at = excluded.last_seen_at,
                rating = excluded.rating,
                completed_projects_count = excluded.completed_projects_count,
                hiring_rate_percent = excluded.hiring_rate_percent,
                registered_at = excluded.registered_at,
                open_projects_count = excluded.open_projects_count,
                in_progress_projects_count = excluded.in_progress_projects_count,
                ongoing_communications_count = excluded.ongoing_communications_count;
            """;
        command.Parameters.AddWithValue("@ownerId", InternalId(owner.Source, owner.OwnerId));
        command.Parameters.AddWithValue("@source", owner.Source.Value);
        command.Parameters.AddWithValue("@name", owner.Name);
        command.Parameters.AddWithValue("@profile", (object?)owner.ProfileUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("@avatar", (object?)owner.AvatarUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("@rating", (object?)owner.Rating ?? DBNull.Value);
        command.Parameters.AddWithValue("@completed", (object?)owner.CompletedProjectsCount ?? DBNull.Value);
        command.Parameters.AddWithValue("@hiringRate", (object?)owner.HiringRatePercent ?? DBNull.Value);
        command.Parameters.AddWithValue("@registeredAt", (object?)owner.RegisteredAt ?? DBNull.Value);
        command.Parameters.AddWithValue("@openProjects", (object?)owner.OpenProjectsCount ?? DBNull.Value);
        command.Parameters.AddWithValue("@inProgress", (object?)owner.InProgressProjectsCount ?? DBNull.Value);
        command.Parameters.AddWithValue("@communications", (object?)owner.OngoingCommunicationsCount ?? DBNull.Value);
        command.Parameters.AddWithValue("@lastSeen", now.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task UpsertDetailsProjectAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ProjectDetails details,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var internalId = InternalId(details.Source, details.ProjectId);
        var internalOwnerId = details.Owner.OwnerId > 0
            ? InternalId(details.Owner.Source, details.Owner.OwnerId)
            : (long?)null;
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO projects
                (project_id, source_id, site_project_id, title, url, client_name,
                 publish_time_number, publish_time_text, proposal_count, proposal_count_text,
                 description, budget, project_type, renewal_period, delivery_days, project_status,
                 executor_name, owner_id, enrichment_status, discovered_at, enriched_at)
            VALUES
                (@projectId, @source, @siteProjectId, @title, @url, @clientName,
                 @publishNumber, @publishText, @proposalCount, @proposalText,
                 @description, @budget, @projectType, @renewalPeriod, @deliveryDays, @status,
                 @executor, @ownerId, @enrichmentStatus, @discovered, @enriched)
            ON CONFLICT(source_id, site_project_id) DO UPDATE SET
                title = excluded.title,
                url = excluded.url,
                client_name = excluded.client_name,
                publish_time_number = CASE WHEN excluded.publish_time_number = 0 THEN projects.publish_time_number ELSE excluded.publish_time_number END,
                publish_time_text = CASE WHEN excluded.publish_time_text = '' THEN projects.publish_time_text ELSE excluded.publish_time_text END,
                proposal_count = CASE WHEN excluded.proposal_count = 0 THEN projects.proposal_count ELSE excluded.proposal_count END,
                proposal_count_text = CASE WHEN excluded.proposal_count_text = '' THEN projects.proposal_count_text ELSE excluded.proposal_count_text END,
                description = excluded.description,
                budget = excluded.budget,
                project_type = excluded.project_type,
                renewal_period = excluded.renewal_period,
                delivery_days = excluded.delivery_days,
                project_status = COALESCE(excluded.project_status, projects.project_status),
                executor_name = excluded.executor_name,
                owner_id = excluded.owner_id,
                enrichment_status = excluded.enrichment_status,
                enrichment_error = NULL,
                enrichment_error_at = NULL,
                enriched_at = excluded.enriched_at;
            """;
        command.Parameters.AddWithValue("@projectId", internalId);
        command.Parameters.AddWithValue("@source", details.Source.Value);
        command.Parameters.AddWithValue("@siteProjectId", details.ProjectId);
        command.Parameters.AddWithValue("@title", details.Title);
        command.Parameters.AddWithValue("@url", details.Url);
        command.Parameters.AddWithValue("@clientName", details.Owner.Name);
        command.Parameters.AddWithValue("@publishNumber", details.PublishTimeNumber);
        command.Parameters.AddWithValue("@publishText", details.PublishTimeText);
        command.Parameters.AddWithValue("@proposalCount", details.ProposalCount);
        command.Parameters.AddWithValue("@proposalText", details.ProposalCountText);
        command.Parameters.AddWithValue("@description", details.Description);
        command.Parameters.AddWithValue("@budget", (object?)details.Budget ?? DBNull.Value);
        command.Parameters.AddWithValue("@projectType", (object?)details.ProjectType ?? DBNull.Value);
        command.Parameters.AddWithValue("@renewalPeriod", (object?)details.RenewalPeriod ?? DBNull.Value);
        command.Parameters.AddWithValue("@deliveryDays", (object?)details.DeliveryDays ?? DBNull.Value);
        command.Parameters.AddWithValue("@status", (object?)details.ProjectStatus ?? DBNull.Value);
        command.Parameters.AddWithValue("@executor", (object?)details.ExecutorName ?? DBNull.Value);
        command.Parameters.AddWithValue("@ownerId", (object?)internalOwnerId ?? DBNull.Value);
        command.Parameters.AddWithValue("@enrichmentStatus", details.EnrichmentStatus.ToString());
        command.Parameters.AddWithValue("@discovered", details.DiscoveredAt == default ? now.ToString("O") : details.DiscoveredAt.ToString("O"));
        command.Parameters.AddWithValue("@enriched", (object?)details.EnrichedAt?.ToString("O") ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task RefreshProjectFtsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long projectId,
        CancellationToken cancellationToken)
    {
        using var fts = connection.CreateCommand();
        fts.Transaction = transaction;
        fts.CommandText = """
            DELETE FROM projects_fts WHERE project_id = @projectId;
            INSERT INTO projects_fts (project_id, title, description, skills)
            SELECT project_id, title, COALESCE(description, ''),
                   COALESCE((SELECT group_concat(name, ' ') FROM project_skills WHERE project_id = @projectId), '')
            FROM projects WHERE project_id = @projectId;
            """;
        fts.Parameters.AddWithValue("@projectId", projectId);
        await fts.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RecordTelemetryEventAsync(
        SourceId source,
        string eventType,
        string severity,
        string payloadJson,
        CancellationToken cancellationToken = default)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO telemetry_events (source_id, event_type, occurred_at, severity, payload_json)
            VALUES (@source, @eventType, @occurredAt, @severity, @payload);
            """;
        command.Parameters.AddWithValue("@source", source.Value);
        command.Parameters.AddWithValue("@eventType", eventType);
        command.Parameters.AddWithValue("@occurredAt", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@severity", severity);
        command.Parameters.AddWithValue("@payload", payloadJson);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ReplaceBiddersAndObservationsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SourceProjectId key,
        ProjectDetails details,
        DateTimeOffset observedAtUtc,
        CancellationToken cancellationToken)
    {
        using (var del = connection.CreateCommand())
        {
            del.Transaction = transaction;
            del.CommandText = "DELETE FROM project_bidders WHERE source_id = @source AND site_project_id = @project;";
            del.Parameters.AddWithValue("@source", key.Source.Value);
            del.Parameters.AddWithValue("@project", key.ProjectId);
            await del.ExecuteNonQueryAsync(cancellationToken);
        }

        var observedIso = observedAtUtc.ToString("O");
        foreach (var bidder in details.Bidders)
        {
            using (var upsertBidder = connection.CreateCommand())
            {
                upsertBidder.Transaction = transaction;
                upsertBidder.CommandText = """
                    INSERT INTO project_bidders
                        (source_id, site_project_id, performer_key, display_name, bid_amount, delivered_days, state, bid_text, seen_at)
                    VALUES
                        (@source, @project, @key, @name, @amount, @days, @state, @text, @seen)
                    ON CONFLICT(source_id, site_project_id, performer_key) DO UPDATE SET
                        display_name = excluded.display_name,
                        bid_amount = excluded.bid_amount,
                        delivered_days = excluded.delivered_days,
                        state = excluded.state,
                        bid_text = excluded.bid_text,
                        seen_at = excluded.seen_at;
                    """;
                upsertBidder.Parameters.AddWithValue("@source", key.Source.Value);
                upsertBidder.Parameters.AddWithValue("@project", key.ProjectId);
                upsertBidder.Parameters.AddWithValue("@key", bidder.PerformerKey);
                upsertBidder.Parameters.AddWithValue("@name", (object?)bidder.DisplayName ?? DBNull.Value);
                upsertBidder.Parameters.AddWithValue("@amount", (object?)bidder.BidAmount ?? DBNull.Value);
                upsertBidder.Parameters.AddWithValue("@days", (object?)bidder.DeliveredDays ?? DBNull.Value);
                upsertBidder.Parameters.AddWithValue("@state", (object?)bidder.State ?? DBNull.Value);
                upsertBidder.Parameters.AddWithValue("@text", (object?)bidder.BidText ?? DBNull.Value);
                upsertBidder.Parameters.AddWithValue("@seen", observedIso);
                await upsertBidder.ExecuteNonQueryAsync(cancellationToken);
            }

            using (var insertBid = connection.CreateCommand())
            {
                insertBid.Transaction = transaction;
                insertBid.CommandText = """
                    INSERT OR IGNORE INTO project_bids
                        (source_id, site_project_id, bidder_key, bid_amount_text, bid_days, observed_at, payload_json)
                    VALUES
                        (@source, @project, @key, @amountText, @days, @observed, @payload);
                    """;
                insertBid.Parameters.AddWithValue("@source", key.Source.Value);
                insertBid.Parameters.AddWithValue("@project", key.ProjectId);
                insertBid.Parameters.AddWithValue("@key", bidder.PerformerKey);
                insertBid.Parameters.AddWithValue("@amountText", bidder.BidAmount.HasValue ? bidder.BidAmount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : DBNull.Value);
                insertBid.Parameters.AddWithValue("@days", (object?)bidder.DeliveredDays ?? DBNull.Value);
                insertBid.Parameters.AddWithValue("@observed", observedIso);
                insertBid.Parameters.AddWithValue("@payload", System.Text.Json.JsonSerializer.Serialize(new
                {
                    amount = bidder.BidAmount,
                    days = bidder.DeliveredDays,
                    state = bidder.State
                }));
                await insertBid.ExecuteNonQueryAsync(cancellationToken);
            }

            if (bidder.IsResolvedIdentity)
            {
                using var upsertPerformer = connection.CreateCommand();
                upsertPerformer.Transaction = transaction;
                upsertPerformer.CommandText = """
                    INSERT INTO performers (source_id, performer_key, display_name, last_seen_at)
                    VALUES (@source, @key, @name, @seen)
                    ON CONFLICT(source_id, performer_key) DO UPDATE SET
                        display_name = COALESCE(excluded.display_name, performers.display_name),
                        last_seen_at = excluded.last_seen_at;
                    """;
                upsertPerformer.Parameters.AddWithValue("@source", key.Source.Value);
                upsertPerformer.Parameters.AddWithValue("@key", bidder.PerformerKey);
                upsertPerformer.Parameters.AddWithValue("@name", (object?)bidder.DisplayName ?? DBNull.Value);
                upsertPerformer.Parameters.AddWithValue("@seen", observedIso);
                await upsertPerformer.ExecuteNonQueryAsync(cancellationToken);
            }
        }
    }

    private async Task ReplaceSkillsAndAssetsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SourceProjectId key,
        ProjectDetails details,
        CancellationToken cancellationToken)
    {
        var internalId = InternalId(key.Source, key.ProjectId);
        using var delete = connection.CreateCommand();
        delete.Transaction = transaction;
        delete.CommandText = """
            DELETE FROM project_skills WHERE project_id = @projectId;
            DELETE FROM assets WHERE project_id = @projectId;
            """;
        delete.Parameters.AddWithValue("@projectId", internalId);
        await delete.ExecuteNonQueryAsync(cancellationToken);

        foreach (var skill in details.Skills)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO project_skills (project_id, name, url) VALUES (@projectId, @name, @url);";
            command.Parameters.AddWithValue("@projectId", internalId);
            command.Parameters.AddWithValue("@name", skill.Name);
            command.Parameters.AddWithValue("@url", (object?)skill.Url ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var asset in details.Attachments)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO assets
                    (project_id, file_name, url, raw_url, local_path, size_bytes,
                     extension, requires_auth, size_text)
                VALUES
                    (@projectId, @fileName, @url, @rawUrl, @localPath, @size,
                     @extension, @requiresAuth, @sizeText);
                """;
            command.Parameters.AddWithValue("@projectId", internalId);
            command.Parameters.AddWithValue("@fileName", asset.FileName);
            command.Parameters.AddWithValue("@url", (object?)asset.Url ?? DBNull.Value);
            command.Parameters.AddWithValue("@rawUrl", (object?)asset.RawUrl ?? DBNull.Value);
            command.Parameters.AddWithValue("@localPath", (object?)asset.LocalPath ?? DBNull.Value);
            command.Parameters.AddWithValue("@size", (object?)asset.SizeBytes ?? DBNull.Value);
            command.Parameters.AddWithValue("@extension", (object?)asset.Extension ?? DBNull.Value);
            command.Parameters.AddWithValue("@requiresAuth", asset.RequiresAuth ? 1 : 0);
            command.Parameters.AddWithValue("@sizeText", (object?)asset.SizeText ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task UpdateStateAfterCommitAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        WorkLease lease,
        ProjectDetails details,
        LifecycleDecision decision,
        bool enrichmentFailed,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE admin_project_state
            SET current_status = CASE WHEN @failed = 1 THEN current_status ELSE @status END,
                current_proposal_count = CASE WHEN @failed = 1 THEN current_proposal_count ELSE @proposals END,
                tracking_state = CASE WHEN @failed = 1 THEN tracking_state ELSE @trackingState END,
                close_reason = CASE WHEN @failed = 1 THEN close_reason ELSE @closeReason END,
                lane = CASE WHEN @failed = 1 THEN lane ELSE @lane END,
                scheduled_interval_min = CASE WHEN @failed = 1 THEN scheduled_interval_min ELSE @interval END,
                unchanged_streak = CASE WHEN @failed = 1 THEN unchanged_streak ELSE @unchanged END,
                missing_count = CASE WHEN @failed = 1 THEN missing_count ELSE 0 END,
                next_recheck_at_utc = CASE WHEN @failed = 1 THEN NULL ELSE @next END,
                last_observed_at_utc = @observed,
                last_error_code = @error
            WHERE source_id = @source AND site_project_id = @project;
            """;
        command.Parameters.AddWithValue("@status", (object?)details.ProjectStatus ?? DBNull.Value);
        command.Parameters.AddWithValue("@proposals", details.ProposalCount);
        command.Parameters.AddWithValue("@trackingState", decision.State.ToString());
        command.Parameters.AddWithValue("@closeReason", (object?)decision.CloseReason ?? DBNull.Value);
        command.Parameters.AddWithValue("@lane", decision.Lane);
        command.Parameters.AddWithValue("@interval", decision.IntervalMinutes);
        command.Parameters.AddWithValue("@unchanged", decision.UnchangedStreak);
        command.Parameters.AddWithValue("@failed", enrichmentFailed ? 1 : 0);
        command.Parameters.AddWithValue("@next", enrichmentFailed ? DBNull.Value : (object?)decision.NextCheckAtUtc?.ToString("O") ?? DBNull.Value);
        command.Parameters.AddWithValue("@observed", lease.ObservedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("@error", enrichmentFailed ? IngestionErrors.DetailsIncomplete().Code : DBNull.Value);
        command.Parameters.AddWithValue("@source", lease.Source.Value);
        command.Parameters.AddWithValue("@project", lease.ProjectId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task InsertSnapshotAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SourceProjectId key,
        string? status,
        int proposalCount,
        string? budget,
        string descriptionHash,
        string contentHash,
        EnrichmentStatus enrichmentStatus,
        string authMode,
        string fencingToken,
        DateTimeOffset observedAtUtc,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR IGNORE INTO project_snapshots
                (source_id, site_project_id, project_id, observed_at_utc, status,
                 proposal_count, budget_raw, description_hash, content_hash,
                 enrichment_status, auth_mode, fencing_token)
            SELECT
                @source, @siteProjectId, @projectId, @observed, @status,
                @proposals, @budget, @descriptionHash, @contentHash,
                @enrichmentStatus, @authMode, @token
            WHERE @contentHash IS NOT COALESCE((
                SELECT content_hash
                FROM project_snapshots
                WHERE source_id = @source AND site_project_id = @siteProjectId
                ORDER BY snapshot_id DESC
                LIMIT 1
            ), '');
            """;
        command.Parameters.AddWithValue("@source", key.Source.Value);
        command.Parameters.AddWithValue("@siteProjectId", key.ProjectId);
        command.Parameters.AddWithValue("@projectId", InternalId(key.Source, key.ProjectId));
        command.Parameters.AddWithValue("@observed", observedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("@status", (object?)status ?? DBNull.Value);
        command.Parameters.AddWithValue("@proposals", proposalCount);
        command.Parameters.AddWithValue("@budget", (object?)budget ?? DBNull.Value);
        command.Parameters.AddWithValue("@descriptionHash", descriptionHash);
        command.Parameters.AddWithValue("@contentHash", contentHash);
        command.Parameters.AddWithValue("@enrichmentStatus", enrichmentStatus.ToString());
        command.Parameters.AddWithValue("@authMode", authMode);
        command.Parameters.AddWithValue("@token", fencingToken);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task InsertLifecycleEventAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SourceProjectId key,
        string eventType,
        string? previousStatus,
        string? newStatus,
        string? previousState,
        string? newState,
        string evidenceToken,
        DateTimeOffset observedAtUtc,
        string? errorCode,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO lifecycle_events
                (source_id, site_project_id, project_id, event_type, previous_status,
                 new_status, previous_state, new_state, evidence_token,
                 observed_at_utc, error_code)
            VALUES
                (@source, @siteProjectId, @projectId, @eventType, @previousStatus,
                 @newStatus, @previousState, @newState, @token, @observed, @error);
            """;
        command.Parameters.AddWithValue("@source", key.Source.Value);
        command.Parameters.AddWithValue("@siteProjectId", key.ProjectId);
        command.Parameters.AddWithValue("@projectId", InternalId(key.Source, key.ProjectId));
        command.Parameters.AddWithValue("@eventType", eventType);
        command.Parameters.AddWithValue("@previousStatus", (object?)previousStatus ?? DBNull.Value);
        command.Parameters.AddWithValue("@newStatus", (object?)newStatus ?? DBNull.Value);
        command.Parameters.AddWithValue("@previousState", (object?)previousState ?? DBNull.Value);
        command.Parameters.AddWithValue("@newState", (object?)newState ?? DBNull.Value);
        command.Parameters.AddWithValue("@token", evidenceToken);
        command.Parameters.AddWithValue("@observed", observedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("@error", (object?)errorCode ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<bool> GuardLeaseAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        WorkLease lease,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE admin_work_items SET lease_until_utc = @leaseUntil
            WHERE id = @id AND lease_token = @token AND status = 'processing';
            """;
        command.Parameters.AddWithValue("@leaseUntil", now.Add(WorkLeaseDuration).ToString("O"));
        command.Parameters.AddWithValue("@id", lease.WorkItemId);
        command.Parameters.AddWithValue("@token", lease.FencingToken);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private long InternalId(SourceId source, long siteProjectId) =>
        _registry.ToInternalId(new SourceProjectId(source, siteProjectId));

    private static void AddSummaryParameters(SqliteCommand command, ProjectSummary summary, long internalId, DateTimeOffset now)
    {
        command.Parameters.AddWithValue("@projectId", internalId);
        command.Parameters.AddWithValue("@source", summary.Source.Value);
        command.Parameters.AddWithValue("@siteProjectId", summary.ProjectId);
        command.Parameters.AddWithValue("@title", summary.Title);
        command.Parameters.AddWithValue("@url", summary.Url);
        command.Parameters.AddWithValue("@clientName", summary.ClientName);
        command.Parameters.AddWithValue("@clientMeta", (object?)summary.ClientMeta ?? DBNull.Value);
        command.Parameters.AddWithValue("@publishNumber", summary.PublishTimeNumber);
        command.Parameters.AddWithValue("@publishText", summary.PublishTimeText);
        command.Parameters.AddWithValue("@proposalCount", summary.ProposalCount);
        command.Parameters.AddWithValue("@proposalText", summary.ProposalCountText);
        command.Parameters.AddWithValue("@description", summary.Description);
        command.Parameters.AddWithValue("@budget", (object?)summary.Budget ?? DBNull.Value);
        command.Parameters.AddWithValue("@deliveryDays", (object?)summary.DeliveryDays ?? DBNull.Value);
        command.Parameters.AddWithValue("@status", (object?)summary.ProjectStatus ?? DBNull.Value);
        command.Parameters.AddWithValue("@unread", summary.IsUnread ? 1 : 0);
        command.Parameters.AddWithValue("@enrichmentStatus", summary.EnrichmentStatus.ToString());
        command.Parameters.AddWithValue("@discovered", now.ToString("O"));
    }

    private static string SummaryHash(ProjectSummary summary) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(summary.Description))).ToLowerInvariant();

    private static string SnapshotHash(ProjectSummary summary) =>
        HashParts(
            summary.Title,
            summary.Url,
            summary.ClientName,
            summary.ClientMeta,
            summary.Description,
            summary.ProjectStatus,
            summary.ProposalCount.ToString(CultureInfo.InvariantCulture),
            summary.ProposalCountText,
            summary.Budget,
            summary.DeliveryDays?.ToString(CultureInfo.InvariantCulture),
            summary.SkillsText,
            summary.PublishTimeNumber.ToString(CultureInfo.InvariantCulture),
            summary.PublishTimeText);

    private static string SnapshotHash(ProjectDetails details) =>
        HashParts(
            details.Title,
            details.Url,
            details.Description,
            details.ProjectStatus,
            details.ProposalCount.ToString(CultureInfo.InvariantCulture),
            details.ProposalCountText,
            details.Budget,
            details.ProjectType,
            details.RenewalPeriod,
            details.DeliveryDays?.ToString(CultureInfo.InvariantCulture),
            details.ExecutorName,
            details.Owner.OwnerId.ToString(CultureInfo.InvariantCulture),
            details.Owner.Name,
            details.Owner.ProfileUrl,
            details.Owner.Rating?.ToString(CultureInfo.InvariantCulture),
            details.Owner.CompletedProjectsCount?.ToString(CultureInfo.InvariantCulture),
            details.Owner.HiringRatePercent?.ToString(CultureInfo.InvariantCulture),
            details.Owner.RegisteredAt,
            details.Owner.OpenProjectsCount?.ToString(CultureInfo.InvariantCulture),
            details.Owner.InProgressProjectsCount?.ToString(CultureInfo.InvariantCulture),
            details.Owner.OngoingCommunicationsCount?.ToString(CultureInfo.InvariantCulture),
            string.Join('\n', details.Skills.Select(skill => $"{skill.Name}\u001f{skill.Url}")),
            string.Join('\n', details.Attachments.Select(asset =>
                $"{asset.FileName}\u001f{asset.Url}\u001f{asset.RawUrl}\u001f{asset.SizeBytes}\u001f{asset.RequiresAuth}")));

    private static string HashParts(params string?[] parts)
    {
        var builder = new StringBuilder();
        foreach (var part in parts)
        {
            var value = part ?? string.Empty;
            builder.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value).Append('|');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    private static TimeSpan ComputeBackoff(int attempt) =>
        TimeSpan.FromSeconds(Math.Min(3600, Math.Pow(2, Math.Max(0, attempt - 1)) * 5));

    private static bool IsRateLimit(string errorCode) =>
        errorCode is "HTTP-002" or "INGEST-RATE-002";

    private static DateTimeOffset ParseDate(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static JobRunSnapshot ReadRun(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.GetString(4),
        ParseDate(reader.GetString(5)),
        reader.IsDBNull(6) ? null : reader.GetString(6));
}
