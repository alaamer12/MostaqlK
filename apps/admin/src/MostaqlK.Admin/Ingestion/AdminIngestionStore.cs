using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.FeatureFlags;
using MostaqlK.Core;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Runtime.Features.Flags;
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
    private readonly SqliteWriteBarrier _writeBarrier;
    private readonly SourceRegistry _registry;
    private readonly IProjectRepository _projects;
    private readonly IOwnerRepository _owners;
    private readonly IPerformerRepository _performers;
    private readonly IProjectBidderRepository _bidders;
    private readonly IAnalyticsFeatureFacade _analytics;
    private readonly FieldDriftLogger? _driftLogger;
    private readonly MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator? _medallion;

    [ActivatorUtilitiesConstructor]
    public AdminIngestionStore(
        SqliteConnectionFactory connectionFactory,
        SourceRegistry registry,
        IProjectRepository projects,
        IOwnerRepository owners,
        IPerformerRepository performers,
        IProjectBidderRepository bidders,
        IFeatureFlagEvaluator featureFlags,
        FieldDriftLogger? driftLogger = null,
        MostaqlK.Infrastructure.Database.Medallion.BronzeSilverCoordinator? medallionCoordinator = null)
    {
        _connectionFactory = connectionFactory;
        _writeBarrier = connectionFactory.GetWriteBarrier();
        _registry = registry;
        _projects = projects;
        _owners = owners;
        _performers = performers;
        _bidders = bidders;
        _analytics = new AnalyticsFeatureFacade(featureFlags);
        _driftLogger = driftLogger;
        _medallion = medallionCoordinator;
        IngestionSchema.Ensure(connectionFactory);
        InitializeSources(registry.All.Select(descriptor => descriptor.Id));
    }

    public AdminIngestionStore(
        SqliteConnectionFactory connectionFactory,
        SourceRegistry registry,
        FieldDriftLogger? driftLogger = null,
        IFeatureFlagEvaluator? featureFlags = null)
        : this(
            connectionFactory,
            registry,
            new ProjectRepository(connectionFactory, registry),
            new OwnerRepository(connectionFactory, registry),
            new PerformerRepository(connectionFactory),
            new ProjectBidderRepository(connectionFactory),
            featureFlags ?? new RuntimeFeatureFlagEvaluator(FeatureSurface.AdminWeb, AdminFlags.Catalog),
            driftLogger)
    {
    }

    public void InitializeSources(IEnumerable<SourceId> sources)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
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
            command.Parameters.AddWithValue("@rpm", _registry.Get(source).DefaultRequestsPerMinute.Primitive.Value);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public async Task<DiscoveryLease?> ReserveDiscoveryAsync(
        SourceId source,
        PlainBool force,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var token = FencingToken.From(PlainString.From(Guid.NewGuid().ToString("N")));
        return await _writeBarrier.ExecuteImmediateAsync(async (writeContext, ct) =>
        {
            using var command = writeContext.Connection.CreateCommand();
            command.Transaction = writeContext.Transaction;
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
            command.Parameters.AddWithValue("@token", token.Primitive.Value);
            command.Parameters.AddWithValue("@leaseUntil", CanonicalTimestamp.FormatUtc(UtcInstant.From(now.Add(WorkLeaseDuration))));
            command.Parameters.AddWithValue("@next", CanonicalTimestamp.FormatUtc(UtcInstant.From(now.Add(TimeSpan.FromMinutes(1)))));
            command.Parameters.AddWithValue("@force", force.Value ? 1 : 0);
            command.Parameters.AddWithValue("@source", source.ToString());
            command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));

            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return (DiscoveryLease?)null;
            }

            return new DiscoveryLease(
                source,
                token,
                UtcTimestamp.From(UtcInstant.From(now)),
                UtcTimestamp.From(UtcInstant.From(now.Add(WorkLeaseDuration))));
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task ReleaseDiscoveryAsync(
        DiscoveryLease lease,
        DomainError? error,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        await _writeBarrier.ExecuteImmediateAsync(async (writeContext, ct) =>
        {
            using var command = writeContext.Connection.CreateCommand();
            command.Transaction = writeContext.Transaction;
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
            command.Parameters.AddWithValue("@next", CanonicalTimestamp.FormatUtc(UtcInstant.From(now.Add(TimeSpan.FromMinutes(1)))));
            command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
            command.Parameters.AddWithValue("@succeeded", error is null ? 1 : 0);
            command.Parameters.AddWithValue("@errorCode", (object?)error?.Code.Value ?? DBNull.Value);
            command.Parameters.AddWithValue("@source", lease.Source.ToString());
            command.Parameters.AddWithValue("@token", lease.FencingToken.Primitive.Value);
            return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Prunes expired operational rows through the single-writer SQLite barrier so 90-day+ runs
    /// stay bounded: 14 days for <c>telemetry_events</c> and processed <c>ingestion_outbox</c>,
    /// 30 days for finished <c>job_runs</c> and completed <c>admin_work_items</c> of settled projects.
    /// </summary>
    public async Task<NonNegativeInt> PruneRetentionAsync(
        TimeProvider? clock = null,
        CancellationToken cancellationToken = default)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var telemetryCutoff = CanonicalTimestamp.FormatUtc(UtcInstant.From(now.AddDays(-14)));
        var outboxCutoff = CanonicalTimestamp.FormatUtc(UtcInstant.From(now.AddDays(-14)));
        var jobRunsCutoff = CanonicalTimestamp.FormatUtc(UtcInstant.From(now.AddDays(-30)));
        var workItemsCutoff = CanonicalTimestamp.FormatUtc(UtcInstant.From(now.AddDays(-30)));

        var deleted = await _writeBarrier.ExecuteImmediateAsync(async (writeContext, ct) =>
        {
            var total = 0;

            using (var cmd = writeContext.Connection.CreateCommand())
            {
                cmd.Transaction = writeContext.Transaction;
                cmd.CommandText = "DELETE FROM telemetry_events WHERE occurred_at < @cutoff;";
                cmd.Parameters.AddWithValue("@cutoff", telemetryCutoff);
                total += await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (var cmd = writeContext.Connection.CreateCommand())
            {
                cmd.Transaction = writeContext.Transaction;
                cmd.CommandText = "DELETE FROM job_runs WHERE finished_at_utc IS NOT NULL AND finished_at_utc < @cutoff;";
                cmd.Parameters.AddWithValue("@cutoff", jobRunsCutoff);
                total += await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (var cmd = writeContext.Connection.CreateCommand())
            {
                cmd.Transaction = writeContext.Transaction;
                cmd.CommandText = "DELETE FROM ingestion_outbox WHERE processed_at IS NOT NULL AND processed_at < @cutoff;";
                cmd.Parameters.AddWithValue("@cutoff", outboxCutoff);
                total += await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            using (var cmd = writeContext.Connection.CreateCommand())
            {
                cmd.Transaction = writeContext.Transaction;
                cmd.CommandText = """
                    DELETE FROM admin_work_items
                    WHERE status = 'completed'
                      AND completed_at_utc IS NOT NULL
                      AND completed_at_utc < @cutoff
                      AND EXISTS (
                          SELECT 1 FROM admin_project_state p
                          WHERE p.source_id = admin_work_items.source_id
                            AND p.site_project_id = admin_work_items.site_project_id
                            AND p.tracking_state = 'Settled'
                      );
                    """;
                cmd.Parameters.AddWithValue("@cutoff", workItemsCutoff);
                total += await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            return total;
        }, cancellationToken).ConfigureAwait(false);

        return NonNegativeInt.From(PlainInt.From(deleted));
    }

    public async Task UpdateSourceAuthModeAsync(
        SourceId source,
        AuthMode authMode,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE admin_source_state SET auth_mode = @mode WHERE source_id = @source;";
        command.Parameters.AddWithValue("@mode", authMode.ToWire().Value);
        command.Parameters.AddWithValue("@source", source.ToString());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateSourceErrorAsync(
        SourceId source,
        FailureCode? errorCode,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE admin_source_state SET last_error_code = @error WHERE source_id = @source;";
        command.Parameters.AddWithValue("@error", (object?)errorCode?.Primitive.Value ?? DBNull.Value);
        command.Parameters.AddWithValue("@source", source.ToString());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateSourcePolicyAsync(
        SourceId source,
        NonNegativeDouble effectiveRpm,
        UtcTimestamp? coldFrozenUntilUtc,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE admin_source_state
            SET effective_rpm = @rpm, cold_frozen_until_utc = @coldUntil
            WHERE source_id = @source;
            """;
        command.Parameters.AddWithValue("@rpm", effectiveRpm.Value);
        command.Parameters.AddWithValue("@coldUntil", (object?)CanonicalTimestamp.FormatUtcOrNull(coldFrozenUntilUtc?.Primitive) ?? DBNull.Value);
        command.Parameters.AddWithValue("@source", source.ToString());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<DiscoveryBatchOutcome> SaveDiscoveryBatchAsync(
        SourceId source,
        IReadOnlyList<ProjectSummary> summaries,
        IReadOnlySet<SourceProjectId> newProjectIds,
        AuthMode authMode,
        CancellationToken cancellationToken,
        FencingToken? discoveryFencingToken = null)
    {
        var now = DateTimeOffset.UtcNow;
        var seen = 0;
        var reopened = 0;
        var driftLineages = new List<FieldLineage>();
        var outcome = await _writeBarrier.ExecuteImmediateAsync(async (writeContext, ct) =>
        {
            var connection = writeContext.Connection;
            var transaction = writeContext.Transaction;
            if (discoveryFencingToken is { } fenceToken)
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
                fence.Parameters.AddWithValue("@token", fenceToken.Primitive.Value);
                fence.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
                if (await fence.ExecuteScalarAsync(ct) is null)
                {
                    await transaction.RollbackAsync(ct).ConfigureAwait(false);
                    return new DiscoveryBatchOutcome(NonNegativeInt.Zero, NonNegativeInt.Zero, NonNegativeInt.Zero, Fenced: PlainBool.True);
                }
            }

            foreach (var summary in summaries.Take(MaxDiscoveryRows))
            {
                if (summary.Source != source || summary.ProjectId.Primitive.Value <= 0)
                {
                    continue;
                }

                seen++;
                var key = new SourceProjectId(source, summary.ProjectId);
                var previousState = await ReadTrackingStateAsync(connection, transaction, key, ct);
                var isNew = previousState is null;
                var isReopened = previousState is not null && previousState != TrackingState.Active;

                await UpsertSummaryAsync(connection, transaction, summary, now, ct);
                await UpsertListingStateAsync(
                    connection,
                    transaction,
                    key,
                    summary,
                    now,
                    isReopened,
                    ct);
                if (isReopened)
                {
                    await ResetLifecycleWorkAsync(connection, transaction, key, now, ct);
                }

                var drift = await InsertSnapshotAsync(
                    connection,
                    transaction,
                    key,
                    summary.ProjectStatus?.Primitive.Value,
                    summary.ProposalCount.Primitive.Value,
                    summary.Budget?.Primitive.Value,
                    projectType: null,
                    renewalPeriod: null,
                    normalizedBudget: NormalizeBudget(
                        key,
                        summary.Budget?.Primitive.Value,
                        projectType: null,
                        renewalPeriod: null,
                        ExtractionPath.Structural),
                    SummaryHash(summary),
                    SnapshotHash(summary),
                    summary.EnrichmentStatus,
                    authMode,
                    discoveryFencingToken?.Primitive.Value ?? "discovery",
                    now,
                    ct);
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
                        ct);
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
                        summary.ProjectStatus?.Primitive.Value,
                        summary.ProjectStatus?.Primitive.Value,
                        "discovery",
                        now,
                        null,
                        ct);
                }
            }

            if (discoveryFencingToken is { } postFenceToken)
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
                fence.Parameters.AddWithValue("@token", postFenceToken.Primitive.Value);
                fence.Parameters.AddWithValue("@now", CanonicalTimestamp.NowUtcIso());
                if (await fence.ExecuteScalarAsync(ct) is null)
                {
                    await transaction.RollbackAsync(ct).ConfigureAwait(false);
                    return new DiscoveryBatchOutcome(NonNegativeInt.Zero, NonNegativeInt.Zero, NonNegativeInt.Zero, Fenced: PlainBool.True);
                }
            }

            return new DiscoveryBatchOutcome(
                NonNegativeInt.From(PlainInt.From(seen)),
                NonNegativeInt.From(PlainInt.From(newProjectIds.Count)),
                NonNegativeInt.From(PlainInt.From(reopened)));
        }, cancellationToken).ConfigureAwait(false);

        if (!outcome.Fenced.Value)
        {
            foreach (var drift in driftLineages)
            {
                _driftLogger?.TryRecord(drift);
            }
        }

        return outcome;
    }

    /// <summary>
    /// Peeks all sources that currently have due work items, grouped by their due <see cref="WorkLane"/>
    /// set without acquiring any durable lease (Mercator/Heritrix + Oban Pro Lease-or-Yield).
    /// </summary>
    public async Task<IReadOnlyList<(SourceId Source, IReadOnlySet<WorkLane> Lanes)>> PeekDueSourcesByLaneAsync(
        UtcTimestamp nowUtc,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DISTINCT w.source_id, w.lane
            FROM admin_work_items w
            WHERE w.due_at_utc <= @now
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
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(nowUtc.Primitive));
        var map = new Dictionary<SourceId, HashSet<WorkLane>>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!SourceId.TryFrom(PlainString.From(reader.GetString(0)), out var source))
            {
                continue;
            }

            if (!map.TryGetValue(source, out var lanes))
            {
                lanes = [];
                map[source] = lanes;
            }

            lanes.Add(WorkLaneExtensions.FromLaneNumber(PositiveInt.From(PlainInt.From(reader.GetInt32(1)))));
        }

        return map.Select(pair => (pair.Key, (IReadOnlySet<WorkLane>)pair.Value)).ToArray();
    }

    /// <summary>
    /// Returns the earliest <c>due_at_utc</c> across pending/retryable or expired-lease work items
    /// for deterministic timed wakeup (eliminating indefinite semaphore sleep).
    /// </summary>
    public async Task<UtcInstant?> GetNextDueWorkAtUtcAsync(CancellationToken cancellationToken)
    {
        var nowIso = CanonicalTimestamp.NowUtcIso();
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT MIN(w.due_at_utc)
            FROM admin_work_items w
            WHERE w.status IN ('pending', 'retryable')
               OR (w.status = 'processing' AND w.lease_until_utc <= @now);
            """;
        command.Parameters.AddWithValue("@now", nowIso);
        var scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (scalar is null or DBNull || scalar is not string raw || string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return CanonicalTimestamp.ParseUtcOrDefault(PlainString.From(raw), UtcInstant.From(DateTimeOffset.UnixEpoch));
    }

    public async Task<IReadOnlySet<WorkLane>> GetDueWorkLanesAsync(
        SourceId source,
        UtcTimestamp nowUtc,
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
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(nowUtc.Primitive));
        var lanes = new HashSet<WorkLane>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            lanes.Add(WorkLaneExtensions.FromLaneNumber(PositiveInt.From(PlainInt.From(reader.GetInt32(0)))));
        }

        return lanes;
    }

    public async Task<WorkLease?> ClaimNextAsync(
        SourceId source,
        WorkLane lane,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var token = FencingToken.From(PlainString.From(Guid.NewGuid().ToString("N")));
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
                    w.priority DESC,
                    ((julianday(@now) - julianday(w.due_at_utc)) * 1440.0)
                        / MAX(1.0, w.interval_minutes) DESC,
                    w.due_at_utc ASC,
                    w.id ASC
                LIMIT 1
            )
            RETURNING id, source_id, site_project_id, kind, lane, attempt_count, lease_token;
            """;
        command.Parameters.AddWithValue("@token", token.Primitive.Value);
        command.Parameters.AddWithValue("@leaseUntil", CanonicalTimestamp.FormatUtc(UtcInstant.From(now.Add(WorkLeaseDuration))));
        command.Parameters.AddWithValue("@source", source.ToString());
        command.Parameters.AddWithValue("@lane", lane.ToLaneNumber().Value);
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));

        WorkLease? claimed;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            var nowTs = UtcTimestamp.From(UtcInstant.From(now));
            claimed = new WorkLease(
                WorkItemId.From(PlainLong.From(reader.GetInt64(0))),
                SourceId.From(PlainString.From(reader.GetString(1))),
                SiteProjectId.From(PlainLong.From(reader.GetInt64(2))),
                CanonicalEnum.TryParseOrDefault(PlainString.From(reader.GetString(3)), IngestionWorkKind.Enrichment),
                WorkLaneExtensions.FromLaneNumber(PositiveInt.From(PlainInt.From(reader.GetInt32(4)))),
                NonNegativeInt.From(PlainInt.From(Math.Max(0, reader.GetInt32(5)))),
                FencingToken.From(PlainString.From(reader.GetString(6))),
                nowTs,
                nowTs,
                null,
                null,
                ProposalCount.From(PlainInt.From(0)),
                TrackingState.Active,
                NonNegativeInt.Zero,
                NonNegativeInt.Zero);
        }

        using var stateCommand = connection.CreateCommand();
        stateCommand.CommandText = """
            SELECT first_observed_at_utc, reopened_at_utc, current_status,
                   current_proposal_count, tracking_state, unchanged_streak, missing_count
            FROM admin_project_state
            WHERE source_id = @source AND site_project_id = @project;
            """;
        stateCommand.Parameters.AddWithValue("@source", claimed.Source.ToString());
        stateCommand.Parameters.AddWithValue("@project", claimed.ProjectId.Primitive.Value);
        await using var stateReader = await stateCommand.ExecuteReaderAsync(cancellationToken);
        if (!await stateReader.ReadAsync(cancellationToken))
        {
            return claimed;
        }

        var reopenedIsNull = await stateReader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false);
        var statusIsNull = await stateReader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false);
        return claimed with
        {
            FirstObservedAtUtc = UtcTimestamp.From(UtcInstant.From(ParseDate(stateReader.GetString(0)))),
            ReopenedAtUtc = reopenedIsNull ? null : UtcTimestamp.From(UtcInstant.From(ParseDate(stateReader.GetString(1)))),
            CurrentStatus = statusIsNull
                ? null
                : (NonEmptyString.TryFrom(PlainString.From(stateReader.GetString(2)), out var status) ? status : null),
            CurrentProposalCount = ProposalCount.From(PlainInt.From(Math.Max(0, stateReader.GetInt32(3)))),
            TrackingState = CanonicalEnum.TryParseOrDefault(PlainString.From(stateReader.GetString(4)), TrackingState.Active),
            UnchangedStreak = NonNegativeInt.From(PlainInt.From(Math.Max(0, stateReader.GetInt32(5)))),
            MissingCount = NonNegativeInt.From(PlainInt.From(Math.Max(0, stateReader.GetInt32(6)))),
        };
    }

    public async Task<NonNegativeInt> GetDueLifecycleCountAsync(
        SourceId source,
        UtcTimestamp nowUtc,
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
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(nowUtc.Primitive));
        return NonNegativeInt.From(PlainInt.From(Math.Max(0, Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture))));
    }

    public async Task<IReadOnlySet<WorkLane>> GetDueLifecycleLanesAsync(
        SourceId source,
        UtcTimestamp nowUtc,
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
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(nowUtc.Primitive));
        var lanes = new HashSet<WorkLane>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            lanes.Add(WorkLaneExtensions.FromLaneNumber(PositiveInt.From(PlainInt.From(reader.GetInt32(0)))));
        }

        return lanes;
    }

    public async Task<NonNegativeInt> EnqueueDueLifecycleBatchAsync(
        SourceId source,
        WorkLane lane,
        PositiveInt limit,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var count = await _writeBarrier.ExecuteImmediateAsync(async (writeContext, ct) =>
        {
            var connection = writeContext.Connection;
            var transaction = writeContext.Transaction;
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
            select.Parameters.AddWithValue("@lane", lane.ToLaneNumber().Value);
            select.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
            select.Parameters.AddWithValue("@limit", Math.Clamp(limit.Value, 1, MaxLifecycleBatch));

            var rows = new List<(long ProjectId, string DueAt, double Interval)>();
            await using (var reader = await select.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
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
                insert.Parameters.AddWithValue("@lane", lane.ToLaneNumber().Value);
                insert.Parameters.AddWithValue("@due", row.DueAt);
                insert.Parameters.AddWithValue("@interval", row.Interval);
                insert.Parameters.AddWithValue("@created", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
                await insert.ExecuteNonQueryAsync(ct);
            }

            return rows.Count;
        }, cancellationToken).ConfigureAwait(false);

        return NonNegativeInt.From(PlainInt.From(count));
    }

    public async Task<CommitOutcome> CommitAsync(
        WorkLease lease,
        ProjectDetails details,
        LifecycleDecision decision,
        AuthMode authMode,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        FieldLineage? drift = null;
        var outcome = await _writeBarrier.ExecuteImmediateAsync(async (writeContext, ct) =>
        {
            var connection = writeContext.Connection;
            var transaction = writeContext.Transaction;
            if (!await GuardLeaseAsync(connection, transaction, lease, now, ct))
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return new CommitOutcome(Fenced: PlainBool.True, EnrichmentFailed: PlainBool.False);
            }

            var key = new SourceProjectId(lease.Source, lease.ProjectId);
            var enrichmentFailed = details.EnrichmentStatus != EnrichmentStatus.Enriched;
            ExtractionPath extractionPath = details.FieldProvenance.TryGetValue(FieldKey.Budget, out var budgetProvenance)
                ? budgetProvenance.Source
                : ExtractionPath.Structural;
            var normalizedBudget = ResolveNormalizedBudget(
                key,
                details,
                extractionPath,
                UtcTimestamp.From(UtcInstant.From(now)));
            if (enrichmentFailed)
            {
                await MarkProjectEnrichmentFailedAsync(writeContext, key, IngestionErrors.DetailsIncomplete(), terminal: true, ct);
            }
            else
            {
                if (details.Owner.OwnerId.Primitive.Value > 0)
                {
                    details.Owner.Source = lease.Source;
                    await UpsertOwnerAsync(writeContext, details.Owner, now, ct);
                }

                // Medallion Bronze upsert inside the same lease-guarded transaction
                // (ADR-0023): Silver projection follows in UpsertDetailsProjectAsync.
                // bronze_synced_at_utc is owned strictly by projectors/coordinators
                // and is never stamped here.
                if (_medallion is not null
                    && _medallion.TryGetBinding(details.Source, out var binding))
                {
                    var bronzeResult = await binding.Store.UpsertDetailsAsync(details, writeContext, ct).ConfigureAwait(false);
                    EnsureOk(bronzeResult);
                }

                await UpsertDetailsProjectAsync(writeContext, details, ct);
                await AppendToEnrichedFeedAsync(
                    writeContext,
                    key,
                    CanonicalTimestamp.FormatUtc(UtcInstant.From(now)),
                    normalizedBudget,
                    ct);
                if (details.Bidders.Count > 0)
                {
                    await ReplaceBiddersAndObservationsAsync(writeContext, key, details, lease.ObservedAtUtc.Primitive.Value, ct);
                }
            }

            drift = await InsertSnapshotAsync(
                connection,
                transaction,
                key,
                details.ProjectStatus?.Primitive.Value,
                details.ProposalCount.Primitive.Value,
                details.Budget?.Primitive.Value,
                details.ProjectType?.Primitive.Value,
                details.RenewalPeriod?.Primitive.Value,
                normalizedBudget,
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(details.Description.Value))).ToLowerInvariant(),
                SnapshotHash(details),
                details.EnrichmentStatus,
                authMode,
                lease.FencingToken.Primitive.Value,
                lease.ObservedAtUtc.Primitive.Value,
                ct);

            await UpdateStateAfterCommitAsync(
                connection,
                transaction,
                lease,
                details,
                decision,
                enrichmentFailed,
                ct);
            await InsertLifecycleEventAsync(
                connection,
                transaction,
                key,
                lease.Kind == IngestionWorkKind.Enrichment
                    ? enrichmentFailed ? "enrichment_failed" : "enriched"
                    : "rechecked",
                lease.CurrentStatus?.Value,
                enrichmentFailed ? lease.CurrentStatus?.Value : details.ProjectStatus?.Primitive.Value,
                lease.TrackingState.ToString(),
                enrichmentFailed ? lease.TrackingState.ToString() : decision.State.ToString(),
                lease.FencingToken.Primitive.Value,
                lease.ObservedAtUtc.Primitive.Value,
                enrichmentFailed ? IngestionErrors.DetailsIncomplete().Code.Value : null,
                ct);

            using var complete = connection.CreateCommand();
            complete.Transaction = transaction;
            complete.CommandText = """
                UPDATE admin_work_items
                SET status = @status,
                    lease_token = NULL,
                    lease_until_utc = NULL,
                    last_error_code = @error,
                    last_error_at_utc = @errorAt,
                    completed_at_utc = @completed,
                    priority = 0
                WHERE id = @id AND lease_token = @token AND status = 'processing';
                """;
            complete.Parameters.AddWithValue("@status", enrichmentFailed ? "failed" : "completed");
            complete.Parameters.AddWithValue("@error", enrichmentFailed ? IngestionErrors.DetailsIncomplete().Code.Value : DBNull.Value);
            complete.Parameters.AddWithValue("@errorAt", enrichmentFailed ? CanonicalTimestamp.FormatUtc(UtcInstant.From(now)) : DBNull.Value);
            complete.Parameters.AddWithValue("@completed", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
            complete.Parameters.AddWithValue("@id", lease.WorkItemId.Primitive.Value);
            complete.Parameters.AddWithValue("@token", lease.FencingToken.Primitive.Value);
            var completedRows = await complete.ExecuteNonQueryAsync(ct);
            if (completedRows != 1)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return new CommitOutcome(Fenced: PlainBool.True, EnrichmentFailed: PlainBool.False);
            }

            return new CommitOutcome(Fenced: PlainBool.False, PlainBool.From(enrichmentFailed));
        }, cancellationToken).ConfigureAwait(false);

        if (!outcome.Fenced.Value && drift is not null)
        {
            _driftLogger?.TryRecord(drift);
        }

        return outcome;
    }

    public async Task<PlainBool> MarkFailureAsync(
        WorkLease lease,
        DomainError error,
        PlainBool terminal,
        PlainBool missing,
        TimeSpan? retryDelay,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var updated = await _writeBarrier.ExecuteImmediateAsync(async (writeContext, ct) =>
        {
            var connection = writeContext.Connection;
            var transaction = writeContext.Transaction;
            if (!await GuardLeaseAsync(connection, transaction, lease, now, ct))
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return false;
            }

            var missingCount = lease.MissingCount.Value + (missing.Value ? 1 : 0);
            var isTerminal = terminal.Value || lease.Attempt.Value >= MaxAttempts || (missing.Value && missingCount >= 2);
            var delay = retryDelay
                ?? (IsRateLimit(error.Code.Value) ? TimeSpan.FromMinutes(10) : ComputeBackoff(lease.Attempt.Value));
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
            state.Parameters.AddWithValue("@error", error.Code.Value);
            state.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
            state.Parameters.AddWithValue("@markDeleted", missing.Value && missingCount >= 2 ? 1 : 0);
            state.Parameters.AddWithValue("@source", lease.Source.ToString());
            state.Parameters.AddWithValue("@project", lease.ProjectId.Primitive.Value);
            await state.ExecuteNonQueryAsync(ct);

            // Same diagnosable-half rule as the desktop backlog path: the projects row carries the
            // bounded failure detail on every attempt, and flips to Failed only when terminal —
            // a later successful UpsertDetailsProjectAsync clears both columns again.
            await MarkProjectEnrichmentFailedAsync(
                writeContext,
                key,
                error,
                isTerminal,
                ct);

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
                    completed_at_utc = @completed,
                    priority = CASE WHEN @terminal = 1 THEN 0 ELSE priority END
                WHERE id = @id AND lease_token = @token AND status = 'processing';
                """;
            work.Parameters.AddWithValue("@status", isTerminal ? "failed" : "retryable");
            work.Parameters.AddWithValue("@terminal", isTerminal ? 1 : 0);
            work.Parameters.AddWithValue("@due", CanonicalTimestamp.FormatUtc(UtcInstant.From(now.Add(delay))));
            work.Parameters.AddWithValue("@error", error.Code.Value);
            work.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
            work.Parameters.AddWithValue("@completed", isTerminal ? CanonicalTimestamp.FormatUtc(UtcInstant.From(now)) : DBNull.Value);
            work.Parameters.AddWithValue("@id", lease.WorkItemId.Primitive.Value);
            work.Parameters.AddWithValue("@token", lease.FencingToken.Primitive.Value);
            var rows = await work.ExecuteNonQueryAsync(ct);
            if (rows != 1)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return false;
            }

            await InsertLifecycleEventAsync(
                connection,
                transaction,
                key,
                missing.Value ? "missing" : "failed",
                lease.CurrentStatus?.Value,
                missing.Value && missingCount >= 2 ? "Deleted" : lease.CurrentStatus?.Value,
                lease.TrackingState.ToString(),
                missing.Value && missingCount >= 2 ? TrackingState.Settled.ToString() : lease.TrackingState.ToString(),
                lease.FencingToken.Primitive.Value,
                now,
                error.Code.Value,
                ct);

            return true;
        }, cancellationToken).ConfigureAwait(false);

        return PlainBool.From(updated);
    }

    public async Task<PlainBool> RenewWorkLeaseAsync(WorkLease lease, CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE admin_work_items SET lease_until_utc = @leaseUntil
            WHERE id = @id AND lease_token = @token AND status = 'processing';
            """;
        command.Parameters.AddWithValue("@leaseUntil", CanonicalTimestamp.FormatUtc(UtcInstant.From(DateTimeOffset.UtcNow.Add(WorkLeaseDuration))));
        command.Parameters.AddWithValue("@id", lease.WorkItemId.Primitive.Value);
        command.Parameters.AddWithValue("@token", lease.FencingToken.Primitive.Value);
        return PlainBool.From(await command.ExecuteNonQueryAsync(cancellationToken) == 1);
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
        command.Parameters.AddWithValue("@leaseUntil", CanonicalTimestamp.FormatUtc(UtcInstant.From(now.Add(WorkLeaseDuration))));
        command.Parameters.AddWithValue("@id", lease.WorkItemId.Primitive.Value);
        command.Parameters.AddWithValue("@token", lease.FencingToken.Primitive.Value);
        command.Parameters.AddWithValue("@expectedAttempt", lease.Attempt.Value);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return lease with
        {
            Attempt = NonNegativeInt.From(PlainInt.From(Math.Max(0, reader.GetInt32(0)))),
            ObservedAtUtc = UtcTimestamp.From(UtcInstant.From(now)),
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
        await _writeBarrier.ExecuteImmediateAsync(async (writeContext, ct) =>
        {
            var connection = writeContext.Connection;
            var transaction = writeContext.Transaction;
            if (!await GuardLeaseAsync(connection, transaction, lease, now, ct))
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return false;
            }

            using var state = connection.CreateCommand();
            state.Transaction = transaction;
            state.CommandText = """
                UPDATE admin_project_state
                SET last_error_code = @error
                WHERE source_id = @source AND site_project_id = @project;
                """;
            state.Parameters.AddWithValue("@error", error.Code.Value);
            state.Parameters.AddWithValue("@source", lease.Source.ToString());
            state.Parameters.AddWithValue("@project", lease.ProjectId.Primitive.Value);
            await state.ExecuteNonQueryAsync(ct);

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
            work.Parameters.AddWithValue("@due", CanonicalTimestamp.FormatUtc(UtcInstant.From(now.Add(retryDelay))));
            work.Parameters.AddWithValue("@error", error.Code.Value);
            work.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
            work.Parameters.AddWithValue("@id", lease.WorkItemId.Primitive.Value);
            work.Parameters.AddWithValue("@token", lease.FencingToken.Primitive.Value);
            var rows = await work.ExecuteNonQueryAsync(ct);
            if (rows != 1)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return false;
            }

            return true;
        }, cancellationToken).ConfigureAwait(false);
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
            var lastErrorIsNull = await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false);
            var lastSuccessIsNull = await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false);
            var lastAttemptIsNull = await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false);
            var completedAtIsNull = await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false);
            FailureCode? lastError = !lastErrorIsNull
                && FailureCode.TryFrom(PlainString.From(reader.GetString(3)), out var parsedCode)
                ? parsedCode
                : null;
            snapshots.Add(new SourceOperationalSnapshot(
                SourceId.From(PlainString.From(reader.GetString(0))),
                lastSuccessIsNull ? null : UtcTimestamp.From(UtcInstant.From(ParseDate(reader.GetString(1)))),
                lastAttemptIsNull ? null : UtcTimestamp.From(UtcInstant.From(ParseDate(reader.GetString(2)))),
                lastError,
                AuthModeExtensions.ParseOrDefault(PlainString.From(reader.GetString(4))),
                NonNegativeDouble.From(PlainDouble.From(Math.Max(0.0, reader.GetDouble(5)))),
                completedAtIsNull ? null : UtcTimestamp.From(UtcInstant.From(ParseDate(reader.GetString(6)))),
                NonNegativeInt.From(PlainInt.From(Math.Max(0, reader.GetInt32(7))))));
        }

        return snapshots;
    }

    public async Task<JobRunSnapshot?> GetRunAsync(OperationId logicalRunKey, CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT logical_run_key, kind, source_id, hangfire_job_id, status,
                   created_at_utc, error_code
            FROM job_runs WHERE logical_run_key = @key;
            """;
        command.Parameters.AddWithValue("@key", logicalRunKey.Primitive.Value);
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
        NonEmptyString kind,
        SourceId? source,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var sourceWire = source?.ToString();
        var (existing, createdKey) = await _writeBarrier.ExecuteImmediateAsync(async (writeContext, ct) =>
        {
            var connection = writeContext.Connection;
            var transaction = writeContext.Transaction;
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
            active.Parameters.AddWithValue("@kind", kind.Value);
            active.Parameters.AddWithValue("@source", (object?)sourceWire ?? DBNull.Value);
            await using (var reader = await active.ExecuteReaderAsync(ct))
            {
                if (await reader.ReadAsync(ct))
                {
                    return ((JobRunSnapshot?)ReadRun(reader), (OperationId?)null);
                }
            }

            var runKey = OperationId.From(PlainString.From(
                $"{kind.Value}:manual:{sourceWire ?? "all"}:{now.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}:{Guid.NewGuid():N}"));
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO job_runs
                    (logical_run_key, kind, source_id, status, created_at_utc)
                VALUES (@key, @kind, @source, 'queued', @created);
                """;
            insert.Parameters.AddWithValue("@key", runKey.Primitive.Value);
            insert.Parameters.AddWithValue("@kind", kind.Value);
            insert.Parameters.AddWithValue("@source", (object?)sourceWire ?? DBNull.Value);
            insert.Parameters.AddWithValue("@created", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
            await insert.ExecuteNonQueryAsync(ct);
            return ((JobRunSnapshot?)null, (OperationId?)runKey);
        }, cancellationToken).ConfigureAwait(false);

        if (existing is not null)
        {
            return existing;
        }

        return (await GetRunAsync(createdKey!.Value, cancellationToken))!;
    }

    public async Task<JobRunLease> StartRunAsync(
        NonEmptyString kind,
        OperationId logicalRunKey,
        SourceId? source,
        NonEmptyString? hangfireJobId,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var token = FencingToken.From(PlainString.From(Guid.NewGuid().ToString("N")));
        var sourceWire = source?.ToString();
        var jobIdWire = hangfireJobId?.Value;
        return await _writeBarrier.ExecuteImmediateAsync(async (writeContext, ct) =>
        {
            var connection = writeContext.Connection;
            var transaction = writeContext.Transaction;
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT OR IGNORE INTO job_runs
                    (logical_run_key, kind, source_id, hangfire_job_id, status, created_at_utc)
                VALUES (@key, @kind, @source, @jobId, 'queued', @created);
                """;
            insert.Parameters.AddWithValue("@key", logicalRunKey.Primitive.Value);
            insert.Parameters.AddWithValue("@kind", kind.Value);
            insert.Parameters.AddWithValue("@source", (object?)sourceWire ?? DBNull.Value);
            insert.Parameters.AddWithValue("@jobId", (object?)jobIdWire ?? DBNull.Value);
            insert.Parameters.AddWithValue("@created", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
            await insert.ExecuteNonQueryAsync(ct);

            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE job_runs
                SET status = 'running', fence_token = @token, started_at_utc = @now,
                    hangfire_job_id = COALESCE(hangfire_job_id, @jobId)
                WHERE logical_run_key = @key AND status = 'queued';
                """;
            update.Parameters.AddWithValue("@token", token.Primitive.Value);
            update.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
            update.Parameters.AddWithValue("@jobId", (object?)jobIdWire ?? DBNull.Value);
            update.Parameters.AddWithValue("@key", logicalRunKey.Primitive.Value);
            var updated = await update.ExecuteNonQueryAsync(ct);

            JobRunSnapshot snapshot;
            using (var select = connection.CreateCommand())
            {
                select.Transaction = transaction;
                select.CommandText = """
                    SELECT logical_run_key, kind, source_id, hangfire_job_id, status,
                           created_at_utc, error_code
                    FROM job_runs WHERE logical_run_key = @key;
                    """;
                select.Parameters.AddWithValue("@key", logicalRunKey.Primitive.Value);
                await using var reader = await select.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    throw new InvalidOperationException("The durable job run disappeared after start.");
                }

                snapshot = ReadRun(reader);
            }

            return new JobRunLease(
                snapshot.LogicalRunKey,
                updated == 1 ? token : null,
                CanExecute: PlainBool.From(updated == 1),
                snapshot.Status,
                snapshot.CreatedAtUtc);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task CompleteRunAsync(
        JobRunLease lease,
        JobRunStatus status,
        FailureCode? errorCode,
        NonNegativeInt itemsProcessed,
        CancellationToken cancellationToken)
    {
        if (lease.FencingToken is not { } fenceToken)
        {
            return;
        }

        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE job_runs
            SET status = @status, finished_at_utc = @now, error_code = @error,
                items_processed = @items
            WHERE logical_run_key = @key AND fence_token = @token AND status = 'running';
            """;
        command.Parameters.AddWithValue("@status", status.ToWire().Value);
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.NowUtcIso());
        command.Parameters.AddWithValue("@error", (object?)errorCode?.Primitive.Value ?? DBNull.Value);
        command.Parameters.AddWithValue("@items", itemsProcessed.Value);
        command.Parameters.AddWithValue("@key", lease.LogicalRunKey.Primitive.Value);
        command.Parameters.AddWithValue("@token", fenceToken.Primitive.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task BindHangfireJobAsync(
        OperationId logicalRunKey,
        NonEmptyString hangfireJobId,
        CancellationToken cancellationToken)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE job_runs SET hangfire_job_id = @jobId
            WHERE logical_run_key = @key AND (hangfire_job_id IS NULL OR hangfire_job_id = @jobId);
            """;
        command.Parameters.AddWithValue("@jobId", hangfireJobId.Value);
        command.Parameters.AddWithValue("@key", logicalRunKey.Primitive.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task MarkRunEnqueueFailedAsync(
        OperationId logicalRunKey,
        FailureCode errorCode,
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
        command.Parameters.AddWithValue("@error", errorCode.Primitive.Value);
        command.Parameters.AddWithValue("@key", logicalRunKey.Primitive.Value);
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
        command.Parameters.AddWithValue("@cutoff", CanonicalTimestamp.FormatUtc(UtcInstant.From(DateTimeOffset.UtcNow.Subtract(TimeSpan.FromMinutes(10)))));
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
                    command.Parameters.AddWithValue(name, chunk[index].ProjectId.Primitive.Value);
                }

#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
                command.CommandText = $"""
                    SELECT site_project_id FROM admin_work_items
                    WHERE source_id = @source
                      AND status IN ('pending', 'retryable', 'processing')
                      AND site_project_id IN ({string.Join(',', parameters)});
                    """;
#pragma warning restore S2077
                command.Parameters.AddWithValue("@source", sourceGroup.Key.ToString());
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    known.Add(new SourceProjectId(sourceGroup.Key, SiteProjectId.From(PlainLong.From(reader.GetInt64(0)))));
                }
            }
        }

        return known;
    }

    private SqliteConnection OpenConnection() => _connectionFactory.CreateConnection();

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
        command.Parameters.AddWithValue("@project", key.ProjectId.Primitive.Value);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull
            ? null
            : CanonicalEnum.TryParseOrDefault(PlainString.From(value.ToString()), TrackingState.Active);
    }

    /// <summary>
    /// Operator/instrument seam: queue (or re-queue) the enrichment work item for a known
    /// project so it is claimed ahead of its natural due order. Priority is intra-lane —
    /// the item still passes through lane scheduling, rate budgets, and lease fencing.
    /// An item held by a live lease is reported as <see cref="EnrichmentRequestOutcome.AlreadyRunning"/>
    /// and left untouched; an unknown project is rejected rather than silently discovered.
    /// </summary>
    public async Task<EnrichmentRequestOutcome> RequestEnrichmentAsync(
        SourceProjectId key,
        WorkPriority priority,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var nowTs = CanonicalTimestamp.FormatUtc(UtcInstant.From(now));
        return await _writeBarrier.ExecuteImmediateAsync(async (writeContext, ct) =>
        {
            var connection = writeContext.Connection;
            var transaction = writeContext.Transaction;

            using (var known = connection.CreateCommand())
            {
                known.Transaction = transaction;
                known.CommandText = """
                    SELECT 1 FROM admin_project_state
                    WHERE source_id = @source AND site_project_id = @project;
                    """;
                known.Parameters.AddWithValue("@source", key.Source.ToString());
                known.Parameters.AddWithValue("@project", key.ProjectId.Primitive.Value);
                if (await known.ExecuteScalarAsync(ct) is null)
                {
                    await transaction.RollbackAsync(ct).ConfigureAwait(false);
                    return EnrichmentRequestOutcome.ProjectUnknown;
                }
            }

            using (var inflight = connection.CreateCommand())
            {
                inflight.Transaction = transaction;
                inflight.CommandText = """
                    SELECT status, lease_until_utc FROM admin_work_items
                    WHERE source_id = @source AND site_project_id = @project AND kind = 'enrichment';
                    """;
                inflight.Parameters.AddWithValue("@source", key.Source.ToString());
                inflight.Parameters.AddWithValue("@project", key.ProjectId.Primitive.Value);
                await using var reader = await inflight.ExecuteReaderAsync(ct);
                if (await reader.ReadAsync(ct)
                    && string.Equals(reader.GetString(0), "processing", StringComparison.Ordinal)
                    && !await reader.IsDBNullAsync(1, ct)
                    && ParseDate(reader.GetString(1)) > now)
                {
                    await transaction.RollbackAsync(ct).ConfigureAwait(false);
                    return EnrichmentRequestOutcome.AlreadyRunning;
                }
            }

            using var upsert = connection.CreateCommand();
            upsert.Transaction = transaction;
            upsert.CommandText = """
                INSERT INTO admin_work_items
                    (source_id, site_project_id, kind, status, lane, due_at_utc,
                     interval_minutes, attempt_count, priority, created_at_utc)
                VALUES
                    (@source, @project, 'enrichment', 'pending', 1, @now, 2, 0, @priority, @now)
                ON CONFLICT(source_id, site_project_id, kind) DO UPDATE SET
                    status = 'pending',
                    lane = 1,
                    due_at_utc = @now,
                    interval_minutes = 2,
                    attempt_count = 0,
                    priority = MAX(COALESCE(admin_work_items.priority, 0), @priority),
                    lease_token = NULL,
                    lease_until_utc = NULL,
                    last_error_code = NULL,
                    last_error_at_utc = NULL,
                    completed_at_utc = NULL;
                """;
            upsert.Parameters.AddWithValue("@source", key.Source.ToString());
            upsert.Parameters.AddWithValue("@project", key.ProjectId.Primitive.Value);
            upsert.Parameters.AddWithValue("@now", nowTs);
            upsert.Parameters.AddWithValue("@priority", (int)priority);
            await upsert.ExecuteNonQueryAsync(ct);

            return EnrichmentRequestOutcome.Requested;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Bulk expedite for lanes that learn a whole batch at once (saved-query hits): raises
    /// <c>priority</c> on still-claimable enrichment items without re-queueing completed or
    /// in-flight work. Like <see cref="RequestEnrichmentAsync"/> this only re-orders the next
    /// claim inside the lane — lane scheduling, rate budgets, and lease fencing still apply.
    /// </summary>
    public async Task<NonNegativeInt> ExpeditePendingEnrichmentAsync(
        SourceId source,
        IReadOnlyCollection<SiteProjectId> projectIds,
        WorkPriority priority,
        CancellationToken cancellationToken)
    {
        if (projectIds.Count == 0)
        {
            return NonNegativeInt.Zero;
        }

        var expedited = await _writeBarrier.ExecuteImmediateAsync(async (writeContext, ct) =>
        {
            var connection = writeContext.Connection;
            var transaction = writeContext.Transaction;
            var count = 0;
            foreach (var projectId in projectIds)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    UPDATE admin_work_items
                    SET priority = MAX(COALESCE(priority, 0), @priority)
                    WHERE source_id = @source
                      AND site_project_id = @project
                      AND kind = 'enrichment'
                      AND status IN ('pending', 'retryable');
                    """;
                command.Parameters.AddWithValue("@source", source.ToString());
                command.Parameters.AddWithValue("@project", projectId.Primitive.Value);
                command.Parameters.AddWithValue("@priority", (int)priority);
                count += await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            return count;
        }, cancellationToken).ConfigureAwait(false);

        return NonNegativeInt.From(PlainInt.From(expedited));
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
            summary.DiscoveredAt = UtcTimestamp.From(UtcInstant.From(now));
        }

        var writeContext = new DbWriteContext(connection, transaction);
        if (_medallion is not null
            && _medallion.TryGetBinding(summary.Source, out var binding))
        {
            var bronzeResult = await binding.Store.UpsertSummaryAsync(summary, writeContext, cancellationToken).ConfigureAwait(false);
            EnsureOk(bronzeResult);
        }

        var result = await _projects.InsertSummaryAsync(
            summary,
            ProjectSummaryWritePolicy.UpsertMutableFields,
            writeContext,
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
        command.Parameters.AddWithValue("@project", key.ProjectId.Primitive.Value);
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
        command.Parameters.AddWithValue("@status", (object?)summary.ProjectStatus?.Primitive.Value ?? DBNull.Value);
        command.Parameters.AddWithValue("@proposals", summary.ProposalCount.Primitive.Value);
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
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
        command.Parameters.AddWithValue("@source", key.Source.ToString());
        command.Parameters.AddWithValue("@project", key.ProjectId.Primitive.Value);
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
        command.Parameters.AddWithValue("@project", key.ProjectId.Primitive.Value);
        command.Parameters.AddWithValue("@now", CanonicalTimestamp.FormatUtc(UtcInstant.From(now)));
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
            terminal ? FailureDisposition.Terminal : FailureDisposition.Retryable,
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
        var result = await _owners.UpsertAsync(owner, writeContext, UtcTimestamp.From(UtcInstant.From(now)), cancellationToken);
        EnsureOk(result);
    }

    private async Task UpsertDetailsProjectAsync(
        DbWriteContext writeContext,
        ProjectDetails details,
        CancellationToken cancellationToken)
    {
        var result = await _projects.UpsertDetailsAsync(
            details,
            writeContext,
            cancellationToken);
        EnsureOk(result);
    }

    /// <summary>
    /// Appends the project to the Platform API v1 immutable feed inside the same transaction as
    /// the enrichment commit. <c>INSERT OR IGNORE</c> keeps <c>seq</c> stable across re-enrichment;
    /// the feed table belongs to <c>admin.platform_api</c> and is never mutated here.
    /// </summary>
    private async Task AppendToEnrichedFeedAsync(
        DbWriteContext writeContext,
        SourceProjectId key,
        string enrichedAtUtc,
        NormalizedField<CanonicalMoney> normalizedBudget,
        CancellationToken cancellationToken)
    {
        if (!_registry.TryToInternalProjectId(key, out var internalId).Value)
        {
            return;
        }

        // budget_min/max are decimal-exact TEXT: the Platform API compares them via CAST and
        // emits them verbatim, so the wire keeps full decimal precision.
        string? budgetMin = normalizedBudget.Value.MinAmount?.Value.ToString(CultureInfo.InvariantCulture);
        string? budgetMax = normalizedBudget.Value.MaxAmount?.Value.ToString(CultureInfo.InvariantCulture);

        using var command = writeContext.Connection.CreateCommand();
        command.Transaction = writeContext.Transaction;
        command.CommandText = """
            INSERT OR IGNORE INTO api_enriched_feed
                (project_id, first_enriched_at_utc, budget_min, budget_max)
            VALUES ($projectId, $enrichedAt, $budgetMin, $budgetMax);
            """;
        command.Parameters.AddWithValue("$projectId", internalId.Primitive.Value);
        command.Parameters.AddWithValue("$enrichedAt", enrichedAtUtc);
        command.Parameters.AddWithValue("$budgetMin", (object?)budgetMin ?? DBNull.Value);
        command.Parameters.AddWithValue("$budgetMax", (object?)budgetMax ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Prefers structured Medallion Silver shape/bounds/currency (ADR-0023)
    /// when present; falls back to raw display-text parsing only for legacy
    /// rows whose <see cref="ProjectDetails.BudgetShape"/> is absent or
    /// <see cref="BudgetShapeKind.Unknown"/>.
    /// </summary>
    private NormalizedField<CanonicalMoney> ResolveNormalizedBudget(
        SourceProjectId key,
        ProjectDetails details,
        ExtractionPath extractionPath,
        UtcTimestamp observedAtUtc)
    {
        if (details.BudgetShape is not { } shape || shape == BudgetShapeKind.Unknown)
        {
            return NormalizeBudget(
                key,
                details.Budget?.Primitive.Value,
                details.ProjectType?.Primitive.Value,
                details.RenewalPeriod?.Primitive.Value,
                extractionPath);
        }

        MoneyShape moneyShape = shape switch
        {
            BudgetShapeKind.Exact => MoneyShape.Exact,
            BudgetShapeKind.Range => MoneyShape.Range,
            BudgetShapeKind.HourlyRange => MoneyShape.HourlyRange,
            BudgetShapeKind.Qualitative => MoneyShape.Qualitative,
            _ => MoneyShape.Unset,
        };
        BillingUnit billingUnit = shape switch
        {
            BudgetShapeKind.HourlyRange => BillingUnit.Hourly,
            BudgetShapeKind.Exact or BudgetShapeKind.Range => BillingUnit.Fixed,
            _ => BillingUnit.Unknown,
        };

        NonNegativeDecimal? min = shape.HasNumericBounds().Value ? details.BudgetMin : null;
        NonNegativeDecimal? max = shape.HasNumericBounds().Value ? details.BudgetMax : null;
        NonNegativeDecimal? mid = min is { } lo && max is { } hi
            && NonNegativeDecimal.TryFrom(PlainDecimal.From((lo.Value + hi.Value) / 2m), out var parsedMid)
                ? parsedMid
                : min ?? max;
        CurrencyIso? currency = shape.HasNumericBounds().Value ? details.BudgetCurrency : null;
        NonEmptyString? rawText = details.Budget?.Primitive;

        ISourceDescriptor descriptor = _registry.Get(key.Source);
        var observedShape = NonEmptyString.From(PlainString.From(shape.ToWire().Value));
        var expectedShape = NonEmptyString.From(PlainString.From(descriptor.ExpectedBudgetShape.Value));
        var lineage = new FieldLineage(
            key.Source,
            key.ProjectId,
            FieldKey.Budget,
            expectedShape,
            observedShape,
            extractionPath,
            VersionTag.From(PlainString.From("medallion-v1")),
            shape == BudgetShapeKind.Unset ? FieldQualityStatus.Absent : FieldQualityStatus.Valid,
            TypedFailureCode: null,
            Note: null,
            RawSnippet: rawText is null ? null : FieldLineage.SanitizeSnippet(rawText.Value),
            observedAtUtc);

        return new NormalizedField<CanonicalMoney>(
            new CanonicalMoney(moneyShape, min, max, mid, currency, billingUnit, rawText),
            lineage);
    }

    /// <summary>
    /// Single-origin budget normalization for a commit: the snapshot row and the Platform API
    /// feed both consume this one <see cref="CanonicalMoney"/> result — never normalize twice.
    /// </summary>
    private NormalizedField<CanonicalMoney> NormalizeBudget(
        SourceProjectId key,
        string? budgetText,
        string? projectType,
        string? renewalPeriod,
        ExtractionPath extractionPath)
    {
        ISourceDescriptor descriptor = _registry.Get(key.Source);
        MoneyShape expectedShape = CanonicalEnum.TryParseOrDefault(
            PlainString.From(descriptor.ExpectedBudgetShape.Value),
            MoneyShape.Range,
            ignoreCase: PlainBool.True);
        return descriptor.Normalizer.NormalizeBudget(
            key.Source,
            key.ProjectId,
            budgetText is null ? null : PlainString.From(budgetText),
            expectedShape,
            descriptor.Currency,
            extractionPath,
            descriptor.PrimaryLanguage,
            projectType is null ? null : PlainString.From(projectType),
            renewalPeriod is null ? null : PlainString.From(renewalPeriod));
    }

    public async Task RecordTelemetryEventAsync(
        SourceId source,
        NonEmptyString eventType,
        LowercaseString severity,
        PlainString payloadJson,
        CancellationToken cancellationToken = default)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO telemetry_events (source_id, event_type, occurred_at, severity, payload_json)
            VALUES (@source, @eventType, @occurredAt, @severity, @payload);
            """;
        command.Parameters.AddWithValue("@source", source.ToString());
        command.Parameters.AddWithValue("@eventType", eventType.Value);
        command.Parameters.AddWithValue("@occurredAt", CanonicalTimestamp.NowUtcIso());
        command.Parameters.AddWithValue("@severity", severity.Value);
        command.Parameters.AddWithValue("@payload", payloadJson.Value);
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
            UtcTimestamp.From(UtcInstant.From(observedAtUtc)),
            writeContext,
            cancellationToken);
        EnsureOk(biddersResult);

        var observedIso = CanonicalTimestamp.FormatUtc(UtcInstant.From(observedAtUtc));
        var recordBidHistory = _analytics.CanUseBidHistory.Value;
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
                insertObservation.Parameters.AddWithValue("@project", key.ProjectId.Primitive.Value);
                insertObservation.Parameters.AddWithValue("@key", bidder.PerformerKey.Primitive.Value);
                insertObservation.Parameters.AddWithValue("@name", (object?)bidder.DisplayName?.Value ?? DBNull.Value);
                insertObservation.Parameters.AddWithValue("@amount", (object?)bidder.BidAmount?.Value ?? DBNull.Value);
                insertObservation.Parameters.AddWithValue("@amountText", bidder.BidAmount.HasValue
                    ? bidder.BidAmount.Value.Value.ToString(CultureInfo.InvariantCulture)
                    : DBNull.Value);
                insertObservation.Parameters.AddWithValue("@days", (object?)bidder.DeliveredDays?.Primitive.Value ?? DBNull.Value);
                insertObservation.Parameters.AddWithValue("@state", (object?)bidder.State?.Value ?? DBNull.Value);
                insertObservation.Parameters.AddWithValue("@observed", observedIso);
                insertObservation.Parameters.AddWithValue("@payload", JsonSerializer.Serialize(new
                {
                    amount = bidder.BidAmount?.Value,
                    days = bidder.DeliveredDays?.Primitive.Value,
                    state = bidder.State?.Value
                }));
                await insertObservation.ExecuteNonQueryAsync(cancellationToken);
            }

            if (bidder.IsResolvedIdentity.Value)
            {
                var performerResult = await _performers.UpsertAsync(
                    new Performer
                    {
                        Source = key.Source,
                        PerformerKey = bidder.PerformerKey,
                        DisplayName = bidder.DisplayName is { } dn ? PlainString.From(dn.Value) : PlainString.Empty,
                        LastSeenAt = UtcTimestamp.From(UtcInstant.From(observedAtUtc)),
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
        if (result.IsError.Value)
        {
            throw new InvalidOperationException(result.Error.InternalMessage.Value);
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
        command.Parameters.AddWithValue("@status", (object?)details.ProjectStatus?.Primitive.Value ?? DBNull.Value);
        command.Parameters.AddWithValue("@proposals", details.ProposalCount.Primitive.Value);
        command.Parameters.AddWithValue("@trackingState", decision.State.ToString());
        command.Parameters.AddWithValue("@closeReason", (object?)decision.CloseReason?.Value ?? DBNull.Value);
        command.Parameters.AddWithValue("@lane", decision.Lane.ToLaneNumber().Value);
        command.Parameters.AddWithValue("@interval", decision.IntervalMinutes.Value);
        command.Parameters.AddWithValue("@unchanged", decision.UnchangedStreak.Value);
        command.Parameters.AddWithValue("@failed", enrichmentFailed ? 1 : 0);
        command.Parameters.AddWithValue("@next", enrichmentFailed ? DBNull.Value : (object?)CanonicalTimestamp.FormatUtcOrNull(decision.NextCheckAtUtc?.Primitive) ?? DBNull.Value);
        command.Parameters.AddWithValue("@observed", CanonicalTimestamp.FormatUtc(lease.ObservedAtUtc.Primitive));
        command.Parameters.AddWithValue("@error", enrichmentFailed ? IngestionErrors.DetailsIncomplete().Code.Value : DBNull.Value);
        command.Parameters.AddWithValue("@source", lease.Source.ToString());
        command.Parameters.AddWithValue("@project", lease.ProjectId.Primitive.Value);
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
        NormalizedField<CanonicalMoney> normalizedBudget,
        string descriptionHash,
        string contentHash,
        EnrichmentStatus enrichmentStatus,
        AuthMode authMode,
        string fencingToken,
        DateTimeOffset observedAtUtc,
        CancellationToken cancellationToken)
    {
        FieldLineage lineage = normalizedBudget.Lineage;
        LowercaseString budgetShape = CanonicalLineageMapping.ToBudgetShapeCode(normalizedBudget.Value.Shape);
        string? budgetCurrencyIso = normalizedBudget.Value.Currency?.ToString();
        LowercaseString budgetBillingUnit = CanonicalLineageMapping.ToBillingUnitCode(normalizedBudget.Value.Unit);
        LowercaseString budgetQualityStatus = CanonicalLineageMapping.ToQualityStatusCode(lineage.QualityStatus);
        string? failureCode = lineage.TypedFailureCode?.ToString();
        string? driftNotesJson = lineage.RequiresDriftLog.Value
            ? JsonSerializer.Serialize(new[] { lineage.Note?.Primitive.Value ?? failureCode ?? "drift" })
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
        command.Parameters.AddWithValue("@siteProjectId", key.ProjectId.Primitive.Value);
        command.Parameters.AddWithValue("@projectId", InternalId(key.Source, key.ProjectId));
        command.Parameters.AddWithValue("@observed", CanonicalTimestamp.FormatUtc(UtcInstant.From(observedAtUtc)));
        command.Parameters.AddWithValue("@status", (object?)status ?? DBNull.Value);
        command.Parameters.AddWithValue("@proposals", proposalCount);
        command.Parameters.AddWithValue("@budget", (object?)budget ?? DBNull.Value);
        command.Parameters.AddWithValue("@projectType", (object?)projectType ?? DBNull.Value);
        command.Parameters.AddWithValue("@renewalPeriod", (object?)renewalPeriod ?? DBNull.Value);
        command.Parameters.AddWithValue("@budgetShape", budgetShape.Value);
        command.Parameters.AddWithValue("@budgetCurrencyIso", (object?)budgetCurrencyIso ?? DBNull.Value);
        command.Parameters.AddWithValue("@budgetBillingUnit", budgetBillingUnit.Value);
        command.Parameters.AddWithValue("@budgetQualityStatus", budgetQualityStatus.Value);
        command.Parameters.AddWithValue("@driftNotesJson", (object?)driftNotesJson ?? DBNull.Value);
        command.Parameters.AddWithValue("@descriptionHash", descriptionHash);
        command.Parameters.AddWithValue("@contentHash", contentHash);
        command.Parameters.AddWithValue("@enrichmentStatus", enrichmentStatus.ToString());
        command.Parameters.AddWithValue("@authMode", authMode.ToWire().Value);
        command.Parameters.AddWithValue("@token", fencingToken);
        int insertedRows = await command.ExecuteNonQueryAsync(cancellationToken);

        if (insertedRows > 0 && lineage.RequiresDriftLog.Value)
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
            driftCommand.Parameters.AddWithValue("@siteProjectId", lineage.SiteProjectId.Primitive.Value);
            driftCommand.Parameters.AddWithValue("@fieldKey", lineage.FieldKey.ToString());
            driftCommand.Parameters.AddWithValue("@expectedShape", lineage.ExpectedShape.Value);
            driftCommand.Parameters.AddWithValue("@observedShape", lineage.ObservedShape.Value);
            driftCommand.Parameters.AddWithValue("@extractionPath", lineage.ExtractionPathKind.ToWire().Value);
            driftCommand.Parameters.AddWithValue("@qualityStatus", budgetQualityStatus.Value);
            driftCommand.Parameters.AddWithValue("@failureCode", (object?)failureCode ?? DBNull.Value);
            driftCommand.Parameters.AddWithValue("@note", (object?)lineage.Note?.Primitive.Value ?? DBNull.Value);
            driftCommand.Parameters.AddWithValue("@rawSnippet", (object?)lineage.RawSnippet?.Value ?? DBNull.Value);
            driftCommand.Parameters.AddWithValue("@observedAtUtc", CanonicalTimestamp.FormatUtc(lineage.ObservedAtUtc.Primitive));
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
        command.Parameters.AddWithValue("@siteProjectId", key.ProjectId.Primitive.Value);
        command.Parameters.AddWithValue("@projectId", InternalId(key.Source, key.ProjectId));
        command.Parameters.AddWithValue("@eventType", eventType);
        command.Parameters.AddWithValue("@previousStatus", (object?)previousStatus ?? DBNull.Value);
        command.Parameters.AddWithValue("@newStatus", (object?)newStatus ?? DBNull.Value);
        command.Parameters.AddWithValue("@previousState", (object?)previousState ?? DBNull.Value);
        command.Parameters.AddWithValue("@newState", (object?)newState ?? DBNull.Value);
        command.Parameters.AddWithValue("@token", evidenceToken);
        command.Parameters.AddWithValue("@observed", CanonicalTimestamp.FormatUtc(UtcInstant.From(observedAtUtc)));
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
        command.Parameters.AddWithValue("@leaseUntil", CanonicalTimestamp.FormatUtc(UtcInstant.From(now.Add(WorkLeaseDuration))));
        command.Parameters.AddWithValue("@id", lease.WorkItemId.Primitive.Value);
        command.Parameters.AddWithValue("@token", lease.FencingToken.Primitive.Value);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private long InternalId(SourceId source, SiteProjectId siteProjectId) =>
        _registry.ToInternalProjectId(new SourceProjectId(source, siteProjectId)).Primitive.Value;

    private static string SummaryHash(ProjectSummary summary) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(summary.Description.Value))).ToLowerInvariant();

    private static string SnapshotHash(ProjectSummary summary) =>
        HashParts(
            summary.Title.Primitive.Value,
            summary.Url.Primitive.Value,
            summary.ClientName.Value,
            summary.ClientMeta?.Primitive.Value,
            summary.Description.Value,
            summary.ProjectStatus?.Primitive.Value,
            summary.ProposalCount.Primitive.Value.ToString(CultureInfo.InvariantCulture),
            summary.ProposalCountText.Value,
            summary.Budget?.Primitive.Value,
            summary.DeliveryDays?.Primitive.Value.ToString(CultureInfo.InvariantCulture),
            summary.SkillsText.Value,
            summary.PublishTimeNumber.Value.ToString(CultureInfo.InvariantCulture),
            summary.PublishTimeText.Value);

    private static string SnapshotHash(ProjectDetails details) =>
        HashParts(
            details.Title.Primitive.Value,
            details.Url.Primitive.Value,
            details.Description.Value,
            details.ProjectStatus?.Primitive.Value,
            details.ProposalCount.Primitive.Value.ToString(CultureInfo.InvariantCulture),
            details.ProposalCountText.Value,
            details.Budget?.Primitive.Value,
            details.ProjectType?.Primitive.Value,
            details.RenewalPeriod?.Primitive.Value,
            details.DeliveryDays?.Primitive.Value.ToString(CultureInfo.InvariantCulture),
            details.ExecutorName?.Primitive.Value,
            details.Owner.OwnerId.Primitive.Value.ToString(CultureInfo.InvariantCulture),
            details.Owner.Name.Value,
            details.Owner.ProfileUrl?.ToString(),
            details.Owner.Rating?.Primitive.Value.ToString(CultureInfo.InvariantCulture),
            details.Owner.CompletedProjectsCount?.Value.ToString(CultureInfo.InvariantCulture),
            details.Owner.HiringRatePercent?.Value.ToString(CultureInfo.InvariantCulture),
            details.Owner.RegisteredAt?.Value,
            details.Owner.OpenProjectsCount?.Value.ToString(CultureInfo.InvariantCulture),
            details.Owner.InProgressProjectsCount?.Value.ToString(CultureInfo.InvariantCulture),
            details.Owner.OngoingCommunicationsCount?.Value.ToString(CultureInfo.InvariantCulture),
            string.Join('\n', details.Skills.Select(skill => $"{skill.Name.Primitive.Value}\u001f{skill.Url}")),
            string.Join('\n', details.Attachments.Select(asset =>
                $"{asset.FileName.Value}\u001f{asset.Url}\u001f{asset.RawUrl?.Value}\u001f{asset.SizeBytes?.Primitive.Value}\u001f{asset.RequiresAuth.Value}")));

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
        CanonicalTimestamp.ParseUtcOrDefault(PlainString.From(value), UtcInstant.From(DateTimeOffset.UnixEpoch)).Value;

    private static JobRunSnapshot ReadRun(SqliteDataReader reader) => new(
        OperationId.From(PlainString.From(reader.GetString(0))),
        NonEmptyString.From(PlainString.From(reader.GetString(1))),
        !reader.IsDBNull(2) && SourceId.TryFrom(PlainString.From(reader.GetString(2)), out var source) ? source : null,
        !reader.IsDBNull(3) && NonEmptyString.TryFrom(PlainString.From(reader.GetString(3)), out var jobId) ? jobId : null,
        JobRunStatusExtensions.ParseOrDefault(PlainString.From(reader.GetString(4))),
        UtcTimestamp.From(UtcInstant.From(ParseDate(reader.GetString(5)))),
        !reader.IsDBNull(6) && FailureCode.TryFrom(PlainString.From(reader.GetString(6)), out var errorCode) ? errorCode : null);
}
