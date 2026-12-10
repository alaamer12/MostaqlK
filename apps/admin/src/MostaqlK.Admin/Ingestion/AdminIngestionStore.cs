using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Admin.Contracts;
using MostaqlK.Core;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Ingestion;

public sealed class AdminIngestionStore
{
    public const int MaxAttempts = 5;
    public static readonly TimeSpan WorkLeaseDuration = TimeSpan.FromMinutes(2);
    public const int MaxDiscoveryRows = 500;
    public const int MaxLifecycleBatch = 100;

    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly SourceRegistry _registry;
    private readonly IProjectRepository _projects;
    private readonly IOwnerRepository _owners;
    private readonly IPerformerRepository _performers;
    private readonly IProjectBidderRepository _bidders;
    private readonly IFeatureFlagEvaluator _featureFlags;
    private readonly FieldDriftLogger? _driftLogger;

    [ActivatorUtilitiesConstructor]
    public AdminIngestionStore(
        SqliteConnectionFactory connectionFactory,
        SourceRegistry registry,
        IProjectRepository projects,
        IOwnerRepository owners,
        IPerformerRepository performers,
        IProjectBidderRepository bidders,
        IFeatureFlagEvaluator featureFlags,
        FieldDriftLogger? driftLogger = null)
    {
        _connectionFactory = connectionFactory;
        _registry = registry;
        _projects = projects;
        _owners = owners;
        _performers = performers;
        _bidders = bidders;
        _featureFlags = featureFlags;
        _driftLogger = driftLogger;
        IngestionSchema.Ensure(connectionFactory);
        InitializeSources(registry.All.Select(descriptor => descriptor.Id));
    }

    public AdminIngestionStore(
        SqliteConnectionFactory connectionFactory,
        SourceRegistry registry,
        FieldDriftLogger? driftLogger = null)
        : this(
            connectionFactory,
            registry,
            new ProjectRepository(connectionFactory, registry),
            new OwnerRepository(connectionFactory, registry),
            new PerformerRepository(connectionFactory),
            new ProjectBidderRepository(connectionFactory),
            new FeatureFlagEvaluator(FeatureSurface.AdminWeb),
            driftLogger)
    {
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
            command.Parameters.AddWithValue("@source", source.ToString());
            command.Parameters.AddWithValue("@now", CanonicalTimestamp.NowUtcIso());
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
        command.Parameters.AddWithValue("@leaseUntil", CanonicalTimestamp.FormatUtc(now.Add(WorkLeaseDuration)));
        command.Parameters.AddWithValue("@next", CanonicalTimestamp.FormatUtc(now.Add(TimeSpan.FromMinutes(1))));
        command.Parameters.AddWithValue("@force", force ? 1 : 0);
        command.Parameters.AddWithValue("@source", source.ToString());
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(now));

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
        command.Parameters.AddWithValue("@next", CanonicalTimestamp.FormatUtc(now.Add(TimeSpan.FromMinutes(1))));
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(now));
        command.Parameters.AddWithValue("@succeeded", error is null ? 1 : 0);
        command.Parameters.AddWithValue("@errorCode", (object?)error?.Code ?? DBNull.Value);
        command.Parameters.AddWithValue("@source", lease.Source.ToString());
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
        command.Parameters.AddWithValue("@source", source.ToString());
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
        command.Parameters.AddWithValue("@source", source.ToString());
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
        command.Parameters.AddWithValue("@coldUntil", (object?)CanonicalTimestamp.FormatUtcOrNull(coldFrozenUntilUtc) ?? DBNull.Value);
        command.Parameters.AddWithValue("@source", source.ToString());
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
        var driftLineages = new List<FieldLineage>();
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
            fence.Parameters.AddWithValue("@source", source.ToString());
            fence.Parameters.AddWithValue("@token", discoveryFencingToken);
            fence.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(now));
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

            var drift = await InsertSnapshotAsync(
                connection,
                transaction,
                key,
                summary.ProjectStatus,
                summary.ProposalCount,
                summary.Budget,
                projectType: null,
                renewalPeriod: null,
                extractionPath: ExtractionPath.Structural,
                SummaryHash(summary),
                SnapshotHash(summary),
                summary.EnrichmentStatus,
                authMode,
                discoveryFencingToken ?? "discovery",
                now,
                cancellationToken);
            if (drift is not null)
            {
                driftLineages.Add(drift);
            }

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
            fence.Parameters.AddWithValue("@source", source.ToString());
            fence.Parameters.AddWithValue("@token", discoveryFencingToken);
            fence.Parameters.AddWithValue("@now", CanonicalTimestamp.NowUtcIso());
            if (await fence.ExecuteScalarAsync(cancellationToken) is null)
            {
                return new DiscoveryBatchOutcome(0, 0, 0, Fenced: true);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        foreach (var drift in driftLineages)
        {
            _driftLogger?.TryRecord(drift);
        }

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
        command.Parameters.AddWithValue("@source", source.ToString());
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(nowUtc));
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
        command.Parameters.AddWithValue("@leaseUntil", CanonicalTimestamp.FormatUtc(now.Add(WorkLeaseDuration)));
        command.Parameters.AddWithValue("@source", source.ToString());
        command.Parameters.AddWithValue("@lane", lane);
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(now));

        WorkLease? claimed;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            claimed = new WorkLease(
                reader.GetInt64(0),
                SourceId.From(PlainString.From(reader.GetString(1))),
                reader.GetInt64(2),
                CanonicalEnum.TryParseOrDefault(reader.GetString(3), IngestionWorkKind.Enrichment),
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
        stateCommand.Parameters.AddWithValue("@source", claimed.Source.ToString());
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
            TrackingState = CanonicalEnum.TryParseOrDefault(stateReader.GetString(4), TrackingState.Active),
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
        command.Parameters.AddWithValue("@source", source.ToString());
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(nowUtc));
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
        command.Parameters.AddWithValue("@source", source.ToString());
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(nowUtc));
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
        select.Parameters.AddWithValue("@source", source.ToString());
        select.Parameters.AddWithValue("@lane", lane);
        select.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(now));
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
            insert.Parameters.AddWithValue("@source", source.ToString());
            insert.Parameters.AddWithValue("@project", row.ProjectId);
            insert.Parameters.AddWithValue("@lane", lane);
            insert.Parameters.AddWithValue("@due", row.DueAt);
            insert.Parameters.AddWithValue("@interval", row.Interval);
            insert.Parameters.AddWithValue("@created", CanonicalTimestamp.FormatUtc(now));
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
        var writeContext = new DbWriteContext(connection, transaction);
        if (enrichmentFailed)
        {
            await MarkProjectEnrichmentFailedAsync(writeContext, key, IngestionErrors.DetailsIncomplete(), terminal: true, cancellationToken);
        }
        else
        {
            if (details.Owner.OwnerId > 0)
            {
                details.Owner.Source = lease.Source;
                await UpsertOwnerAsync(writeContext, details.Owner, now, cancellationToken);
            }

            await UpsertDetailsProjectAsync(writeContext, details, cancellationToken);
            if (details.Bidders.Count > 0)
            {
                await ReplaceBiddersAndObservationsAsync(writeContext, key, details, lease.ObservedAtUtc, cancellationToken);
            }
        }

        ExtractionPath extractionPath = details.FieldProvenance.TryGetValue(FieldKey.Budget.ToString(), out var budgetProvenance)
            && !Presence.IsBlank(budgetProvenance.Source)
            ? ExtractionPathExtensions.ParseOrUnknown(PlainString.From(budgetProvenance.Source))
            : ExtractionPath.Structural;

        var drift = await InsertSnapshotAsync(
            connection,
            transaction,
            key,
            details.ProjectStatus,
            details.ProposalCount,
            details.Budget,
            details.ProjectType,
            details.RenewalPeriod,
            extractionPath,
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
        complete.Parameters.AddWithValue("@errorAt", enrichmentFailed ? CanonicalTimestamp.FormatUtc(now) : DBNull.Value);
        complete.Parameters.AddWithValue("@completed", CanonicalTimestamp.FormatUtc(now));
        complete.Parameters.AddWithValue("@id", lease.WorkItemId);
        complete.Parameters.AddWithValue("@token", lease.FencingToken);
        var completedRows = await complete.ExecuteNonQueryAsync(cancellationToken);
        if (completedRows != 1)
        {
            return new CommitOutcome(Fenced: true, EnrichmentFailed: false);
        }

        await transaction.CommitAsync(cancellationToken);
        if (drift is not null)
        {
            _driftLogger?.TryRecord(drift);
        }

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
        state.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(now));
        state.Parameters.AddWithValue("@markDeleted", missing && missingCount >= 2 ? 1 : 0);
        state.Parameters.AddWithValue("@source", lease.Source.ToString());
        state.Parameters.AddWithValue("@project", lease.ProjectId);
        await state.ExecuteNonQueryAsync(cancellationToken);

        // Same diagnosable-half rule as the desktop backlog path: the projects row carries the
        // bounded failure detail on every attempt, and flips to Failed only when terminal —
        // a later successful UpsertDetailsProjectAsync clears both columns again.
        await MarkProjectEnrichmentFailedAsync(
            new DbWriteContext(connection, transaction),
            key,
            error,
            terminal,
            cancellationToken);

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
        work.Parameters.AddWithValue("@due", CanonicalTimestamp.FormatUtc(now.Add(delay)));
        work.Parameters.AddWithValue("@error", error.Code);
        work.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(now));
        work.Parameters.AddWithValue("@completed", terminal ? CanonicalTimestamp.FormatUtc(now) : DBNull.Value);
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
        command.Parameters.AddWithValue("@leaseUntil", CanonicalTimestamp.FormatUtc(DateTimeOffset.UtcNow.Add(WorkLeaseDuration)));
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
        command.Parameters.AddWithValue("@leaseUntil", CanonicalTimestamp.FormatUtc(now.Add(WorkLeaseDuration)));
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
        state.Parameters.AddWithValue("@source", lease.Source.ToString());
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
        work.Parameters.AddWithValue("@due", CanonicalTimestamp.FormatUtc(now.Add(retryDelay)));
        work.Parameters.AddWithValue("@error", error.Code);
        work.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(now));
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
                SourceId.From(PlainString.From(reader.GetString(0))),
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
        insert.Parameters.AddWithValue("@created", CanonicalTimestamp.FormatUtc(now));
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
        insert.Parameters.AddWithValue("@created", CanonicalTimestamp.FormatUtc(now));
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
        update.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(now));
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
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.NowUtcIso());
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
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.NowUtcIso());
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
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.NowUtcIso());
        command.Parameters.AddWithValue("@cutoff", CanonicalTimestamp.FormatUtc(DateTimeOffset.UtcNow.Subtract(TimeSpan.FromMinutes(10))));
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
                command.Parameters.AddWithValue("@source", sourceGroup.Key.ToString());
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
        command.Parameters.AddWithValue("@source", key.Source.ToString());
        command.Parameters.AddWithValue("@project", key.ProjectId);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull
            ? null
            : CanonicalEnum.TryParseOrDefault(value.ToString(), TrackingState.Active);
    }

    private async Task UpsertSummaryAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ProjectSummary summary,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (summary.DiscoveredAt == default)
        {
            summary.DiscoveredAt = now;
        }

        var result = await _projects.InsertSummaryAsync(
            summary,
            ProjectSummaryWritePolicy.UpsertMutableFields,
            new DbWriteContext(connection, transaction),
            cancellationToken);
        EnsureOk(result);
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
        command.Parameters.AddWithValue("@source", key.Source.ToString());
        command.Parameters.AddWithValue("@project", key.ProjectId);
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(now));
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
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(now));
        command.Parameters.AddWithValue("@source", key.Source.ToString());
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
        command.Parameters.AddWithValue("@source", key.Source.ToString());
        command.Parameters.AddWithValue("@project", key.ProjectId);
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(now));
        command.Parameters.AddWithValue("@reset", resetAttempts ? 1 : 0);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task MarkProjectEnrichmentFailedAsync(
        DbWriteContext writeContext,
        SourceProjectId key,
        DomainError error,
        bool terminal,
        CancellationToken cancellationToken)
    {
        var result = await _projects.MarkEnrichmentFailedAsync(
            key,
            error,
            terminal,
            writeContext,
            cancellationToken);
        EnsureOk(result);
    }

    private async Task UpsertOwnerAsync(
        DbWriteContext writeContext,
        Owner owner,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var result = await _owners.UpsertAsync(owner, writeContext, now, cancellationToken);
        EnsureOk(result);
    }

    private async Task UpsertDetailsProjectAsync(
        DbWriteContext writeContext,
        ProjectDetails details,
        CancellationToken cancellationToken)
    {
        var result = await _projects.UpsertDetailsAsync(
            details,
            ProjectDetailsWritePolicy.PreserveExistingStatus,
            writeContext,
            cancellationToken);
        EnsureOk(result);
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
        command.Parameters.AddWithValue("@source", source.ToString());
        command.Parameters.AddWithValue("@eventType", eventType);
        command.Parameters.AddWithValue("@occurredAt", CanonicalTimestamp.NowUtcIso());
        command.Parameters.AddWithValue("@severity", severity);
        command.Parameters.AddWithValue("@payload", payloadJson);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task ReplaceBiddersAndObservationsAsync(
        DbWriteContext writeContext,
        SourceProjectId key,
        ProjectDetails details,
        DateTimeOffset observedAtUtc,
        CancellationToken cancellationToken)
    {
        var biddersResult = await _bidders.ReplaceForProjectAsync(
            key.Source,
            key.ProjectId,
            details.Bidders,
            observedAtUtc,
            writeContext,
            cancellationToken);
        EnsureOk(biddersResult);

        var observedIso = CanonicalTimestamp.FormatUtc(observedAtUtc);
        var recordBidHistory = _featureFlags.IsEnabled(FeatureFlags.CoreBidHistory).Value;
        foreach (var bidder in details.Bidders)
        {
            if (recordBidHistory)
            {
                using var insertObservation = writeContext.Connection.CreateCommand();
                insertObservation.Transaction = writeContext.Transaction;
                insertObservation.CommandText = """
                    INSERT OR IGNORE INTO project_bid_observations
                        (source_id, site_project_id, performer_key, display_name, bid_amount,
                         bid_amount_text, delivered_days, state, observed_at_utc, payload_json)
                    VALUES
                        (@source, @project, @key, @name, @amount, @amountText, @days, @state, @observed, @payload);
                    """;
                insertObservation.Parameters.AddWithValue("@source", key.Source.ToString());
                insertObservation.Parameters.AddWithValue("@project", key.ProjectId);
                insertObservation.Parameters.AddWithValue("@key", bidder.PerformerKey);
                insertObservation.Parameters.AddWithValue("@name", (object?)bidder.DisplayName ?? DBNull.Value);
                insertObservation.Parameters.AddWithValue("@amount", (object?)bidder.BidAmount ?? DBNull.Value);
                insertObservation.Parameters.AddWithValue("@amountText", bidder.BidAmount.HasValue
                    ? bidder.BidAmount.Value.ToString(CultureInfo.InvariantCulture)
                    : DBNull.Value);
                insertObservation.Parameters.AddWithValue("@days", (object?)bidder.DeliveredDays ?? DBNull.Value);
                insertObservation.Parameters.AddWithValue("@state", (object?)bidder.State ?? DBNull.Value);
                insertObservation.Parameters.AddWithValue("@observed", observedIso);
                insertObservation.Parameters.AddWithValue("@payload", JsonSerializer.Serialize(new
                {
                    amount = bidder.BidAmount,
                    days = bidder.DeliveredDays,
                    state = bidder.State
                }));
                await insertObservation.ExecuteNonQueryAsync(cancellationToken);
            }

            if (bidder.IsResolvedIdentity)
            {
                var performerResult = await _performers.UpsertAsync(
                    new Performer
                    {
                        Source = key.Source,
                        PerformerKey = bidder.PerformerKey,
                        DisplayName = bidder.DisplayName ?? string.Empty,
                        LastSeenAt = observedAtUtc,
                    },
                    PerformerUpsertPolicy.PreferIncomingDisplayName,
                    writeContext,
                    cancellationToken);
                EnsureOk(performerResult);
            }
        }
    }

    private static void EnsureOk<T>(Result<T> result)
    {
        if (result.IsError)
        {
            throw new InvalidOperationException(result.Error.InternalMessage);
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
        command.Parameters.AddWithValue("@next", enrichmentFailed ? DBNull.Value : (object?)CanonicalTimestamp.FormatUtcOrNull(decision.NextCheckAtUtc) ?? DBNull.Value);
        command.Parameters.AddWithValue("@observed", CanonicalTimestamp.FormatUtc(lease.ObservedAtUtc));
        command.Parameters.AddWithValue("@error", enrichmentFailed ? IngestionErrors.DetailsIncomplete().Code : DBNull.Value);
        command.Parameters.AddWithValue("@source", lease.Source.ToString());
        command.Parameters.AddWithValue("@project", lease.ProjectId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<FieldLineage?> InsertSnapshotAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        SourceProjectId key,
        string? status,
        int proposalCount,
        string? budget,
        string? projectType,
        string? renewalPeriod,
        ExtractionPath extractionPath,
        string descriptionHash,
        string contentHash,
        EnrichmentStatus enrichmentStatus,
        string authMode,
        string fencingToken,
        DateTimeOffset observedAtUtc,
        CancellationToken cancellationToken)
    {
        ISourceDescriptor descriptor = _registry.Get(key.Source);
        MoneyShape expectedShape = CanonicalEnum.TryParseOrDefault(
            descriptor.ExpectedBudgetShape,
            MoneyShape.Range,
            ignoreCase: true);
        NormalizedField<CanonicalMoney> normalized = descriptor.Normalizer.NormalizeBudget(
            key.Source,
            key.ProjectId,
            budget,
            expectedShape,
            descriptor.Currency,
            extractionPath,
            descriptor.PrimaryLanguage,
            projectType,
            renewalPeriod);
        FieldLineage lineage = normalized.Lineage;
        string budgetShape = CanonicalLineageMapping.ToBudgetShapeCode(normalized.Value.Shape);
        string? budgetCurrencyIso = normalized.Value.Currency?.ToString();
        string budgetBillingUnit = CanonicalLineageMapping.ToBillingUnitCode(normalized.Value.Unit);
        string budgetQualityStatus = CanonicalLineageMapping.ToQualityStatusCode(lineage.QualityStatus);
        string? failureCode = lineage.TypedFailureCode?.ToString();
        string? driftNotesJson = lineage.RequiresDriftLog
            ? JsonSerializer.Serialize(new[] { lineage.Note ?? failureCode ?? "drift" })
            : null;

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR IGNORE INTO project_snapshots
                (source_id, site_project_id, project_id, observed_at_utc, status,
                 proposal_count, budget_raw, project_type, renewal_period,
                 budget_shape, budget_currency_iso, budget_billing_unit, budget_quality_status,
                 drift_notes_json, description_hash, content_hash,
                 enrichment_status, auth_mode, fencing_token)
            SELECT
                @source, @siteProjectId, @projectId, @observed, @status,
                @proposals, @budget, @projectType, @renewalPeriod,
                @budgetShape, @budgetCurrencyIso, @budgetBillingUnit, @budgetQualityStatus,
                @driftNotesJson, @descriptionHash, @contentHash,
                @enrichmentStatus, @authMode, @token
            WHERE @contentHash IS NOT COALESCE((
                SELECT content_hash
                FROM project_snapshots
                WHERE source_id = @source AND site_project_id = @siteProjectId
                ORDER BY snapshot_id DESC
                LIMIT 1
            ), '');
            """;
        command.Parameters.AddWithValue("@source", key.Source.ToString());
        command.Parameters.AddWithValue("@siteProjectId", key.ProjectId);
        command.Parameters.AddWithValue("@projectId", InternalId(key.Source, key.ProjectId));
        command.Parameters.AddWithValue("@observed", CanonicalTimestamp.FormatUtc(observedAtUtc));
        command.Parameters.AddWithValue("@status", (object?)status ?? DBNull.Value);
        command.Parameters.AddWithValue("@proposals", proposalCount);
        command.Parameters.AddWithValue("@budget", (object?)budget ?? DBNull.Value);
        command.Parameters.AddWithValue("@projectType", (object?)projectType ?? DBNull.Value);
        command.Parameters.AddWithValue("@renewalPeriod", (object?)renewalPeriod ?? DBNull.Value);
        command.Parameters.AddWithValue("@budgetShape", budgetShape);
        command.Parameters.AddWithValue("@budgetCurrencyIso", (object?)budgetCurrencyIso ?? DBNull.Value);
        command.Parameters.AddWithValue("@budgetBillingUnit", budgetBillingUnit);
        command.Parameters.AddWithValue("@budgetQualityStatus", budgetQualityStatus);
        command.Parameters.AddWithValue("@driftNotesJson", (object?)driftNotesJson ?? DBNull.Value);
        command.Parameters.AddWithValue("@descriptionHash", descriptionHash);
        command.Parameters.AddWithValue("@contentHash", contentHash);
        command.Parameters.AddWithValue("@enrichmentStatus", enrichmentStatus.ToString());
        command.Parameters.AddWithValue("@authMode", authMode);
        command.Parameters.AddWithValue("@token", fencingToken);
        int insertedRows = await command.ExecuteNonQueryAsync(cancellationToken);

        if (insertedRows > 0 && lineage.RequiresDriftLog)
        {
            using var driftCommand = connection.CreateCommand();
            driftCommand.Transaction = transaction;
            driftCommand.CommandText = """
                INSERT INTO field_drift_events
                    (source_id, site_project_id, field_key, expected_shape, observed_shape,
                     extraction_path, quality_status, failure_code, note, raw_snippet, observed_at_utc)
                VALUES
                    (@source, @siteProjectId, @fieldKey, @expectedShape, @observedShape,
                     @extractionPath, @qualityStatus, @failureCode, @note, @rawSnippet, @observedAtUtc);
                """;
            driftCommand.Parameters.AddWithValue("@source", lineage.Source.ToString());
            driftCommand.Parameters.AddWithValue("@siteProjectId", lineage.SiteProjectId);
            driftCommand.Parameters.AddWithValue("@fieldKey", lineage.TypedFieldKey?.ToString() ?? lineage.FieldKey);
            driftCommand.Parameters.AddWithValue("@expectedShape", lineage.ExpectedShape);
            driftCommand.Parameters.AddWithValue("@observedShape", lineage.ObservedShape);
            driftCommand.Parameters.AddWithValue("@extractionPath", lineage.ExtractionPathKind.ToWire().Value);
            driftCommand.Parameters.AddWithValue("@qualityStatus", budgetQualityStatus);
            driftCommand.Parameters.AddWithValue("@failureCode", (object?)failureCode ?? DBNull.Value);
            driftCommand.Parameters.AddWithValue("@note", (object?)lineage.Note ?? DBNull.Value);
            driftCommand.Parameters.AddWithValue("@rawSnippet", (object?)lineage.RawSnippet ?? DBNull.Value);
            driftCommand.Parameters.AddWithValue("@observedAtUtc", CanonicalTimestamp.FormatUtc(lineage.ObservedAtUtc));
            await driftCommand.ExecuteNonQueryAsync(cancellationToken);
            return lineage;
        }

        return null;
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
        command.Parameters.AddWithValue("@source", key.Source.ToString());
        command.Parameters.AddWithValue("@siteProjectId", key.ProjectId);
        command.Parameters.AddWithValue("@projectId", InternalId(key.Source, key.ProjectId));
        command.Parameters.AddWithValue("@eventType", eventType);
        command.Parameters.AddWithValue("@previousStatus", (object?)previousStatus ?? DBNull.Value);
        command.Parameters.AddWithValue("@newStatus", (object?)newStatus ?? DBNull.Value);
        command.Parameters.AddWithValue("@previousState", (object?)previousState ?? DBNull.Value);
        command.Parameters.AddWithValue("@newState", (object?)newState ?? DBNull.Value);
        command.Parameters.AddWithValue("@token", evidenceToken);
        command.Parameters.AddWithValue("@observed", CanonicalTimestamp.FormatUtc(observedAtUtc));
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
        command.Parameters.AddWithValue("@leaseUntil", CanonicalTimestamp.FormatUtc(now.Add(WorkLeaseDuration)));
        command.Parameters.AddWithValue("@id", lease.WorkItemId);
        command.Parameters.AddWithValue("@token", lease.FencingToken);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private long InternalId(SourceId source, long siteProjectId) =>
        _registry.ToInternalId(new SourceProjectId(source, siteProjectId));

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
        CanonicalTimestamp.ParseUtcOrDefault(value, DateTimeOffset.UnixEpoch);

    private static JobRunSnapshot ReadRun(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.GetString(4),
        ParseDate(reader.GetString(5)),
        reader.IsDBNull(6) ? null : reader.GetString(6));
}
