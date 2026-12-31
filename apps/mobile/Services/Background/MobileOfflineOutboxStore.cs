using System.Globalization;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Background;

/// <summary>
/// One durable outbound mutation queued by <see cref="MobileOfflineOutboxStore"/> for idempotent replay.
/// Never stores raw secrets or credentials.
/// </summary>
public sealed record MobileOutboxEntry(
    PlainLong Id,
    NonEmptyString IdempotencyKey,
    NonEmptyString OperationKind,
    PlainString PayloadJson,
    NonNegativeInt AttemptCount,
    UtcInstant NextRetryAtUtc,
    UtcInstant CreatedAtUtc);

/// <summary>
/// Additive SQLite store for Mobile offline resilience (<c>ADR-0024</c> §3.6, §4.3):
/// <list type="bullet">
/// <item><c>mobile_offline_outbox</c>: durable idempotent mutation queue (<c>bookmark</c>, <c>mark_read</c>, <c>prefs_sync</c>, <c>revoke_push_token</c>).</item>
/// <item><c>mobile_seen_push_events</c>: rolling 500-row deduplication ledger for at-least-once FCM/APNs push deliveries.</item>
/// </list>
/// Every write routes strictly through <see cref="SqliteWriteBarrier"/> (<c>BEGIN IMMEDIATE</c>).
/// </summary>
public sealed class MobileOfflineOutboxStore
{
    /// <summary>Rolling row ceiling retained in <c>mobile_seen_push_events</c>.</summary>
    public const int MaxSeenPushEvents = 500;

    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly SqliteWriteBarrier _writeBarrier;
    private readonly TimeProvider _clock;
    private int _schemaInitialized;

    /// <summary>Creates a new <see cref="MobileOfflineOutboxStore"/> backed by <paramref name="connectionFactory"/>.</summary>
    public MobileOfflineOutboxStore(
        SqliteConnectionFactory connectionFactory,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
        _clock = clock ?? TimeProvider.System;
        _writeBarrier = connectionFactory.GetWriteBarrier(timeProvider: _clock);
    }

    /// <summary>Ensures additive outbox and push-deduplication tables exist idempotently.</summary>
    public async Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _schemaInitialized) == 1)
        {
            return;
        }

        await _writeBarrier.ExecuteImmediateAsync(static async (context, ct) =>
        {
            using var cmd = context.Connection.CreateCommand();
            cmd.Transaction = context.Transaction;
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS mobile_offline_outbox (
                    id                INTEGER PRIMARY KEY AUTOINCREMENT,
                    idempotency_key   TEXT    NOT NULL UNIQUE,
                    operation_kind    TEXT    NOT NULL,
                    payload_json      TEXT    NOT NULL,
                    status            TEXT    NOT NULL DEFAULT 'pending' CHECK (status IN ('pending', 'in_flight', 'dead_letter')),
                    attempt_count     INTEGER NOT NULL DEFAULT 0 CHECK (attempt_count >= 0),
                    next_retry_at_utc TEXT    NOT NULL,
                    created_at_utc    TEXT    NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_mobile_offline_outbox_due
                    ON mobile_offline_outbox (status, next_retry_at_utc);
                CREATE TABLE IF NOT EXISTS mobile_seen_push_events (
                    event_id        TEXT PRIMARY KEY,
                    received_at_utc TEXT NOT NULL
                );
                """;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return 0;
        }, cancellationToken).ConfigureAwait(false);

        Interlocked.Exchange(ref _schemaInitialized, 1);
    }

    /// <summary>
    /// Enqueues an idempotent offline mutation. Duplicate <paramref name="idempotencyKey"/> values
    /// are ignored safely without error.
    /// </summary>
    public async Task<PlainBool> EnqueueAsync(
        NonEmptyString idempotencyKey,
        NonEmptyString operationKind,
        PlainString payloadJson,
        CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var nowIso = UtcInstant.From(_clock.GetUtcNow()).ToIsoString();

        var inserted = await _writeBarrier.ExecuteImmediateAsync(async (context, ct) =>
        {
            using var cmd = context.Connection.CreateCommand();
            cmd.Transaction = context.Transaction;
            cmd.CommandText = """
                INSERT OR IGNORE INTO mobile_offline_outbox
                    (idempotency_key, operation_kind, payload_json, status, attempt_count, next_retry_at_utc, created_at_utc)
                VALUES
                    (@key, @kind, @payload, 'pending', 0, @now, @now);
                """;
            cmd.Parameters.AddWithValue("@key", idempotencyKey.Value);
            cmd.Parameters.AddWithValue("@kind", operationKind.Value);
            cmd.Parameters.AddWithValue("@payload", payloadJson.Value ?? "{}");
            cmd.Parameters.AddWithValue("@now", nowIso);
            return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        return PlainBool.From(inserted > 0);
    }

    /// <summary>Returns due pending outbox mutations ordered oldest-first.</summary>
    public async Task<IReadOnlyList<MobileOutboxEntry>> GetDueAsync(
        PositiveInt? limit = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var boundedLimit = Math.Clamp(limit?.Value ?? 25, 1, 200);
        var nowIso = UtcInstant.From(_clock.GetUtcNow()).ToIsoString();

        using var connection = _connectionFactory.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, idempotency_key, operation_kind, payload_json, attempt_count, next_retry_at_utc, created_at_utc
            FROM mobile_offline_outbox
            WHERE status = 'pending' AND next_retry_at_utc <= @now
            ORDER BY id ASC
            LIMIT @limit;
            """;
        cmd.Parameters.AddWithValue("@now", nowIso);
        cmd.Parameters.AddWithValue("@limit", boundedLimit);

        var results = new List<MobileOutboxEntry>();
        using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var nextRetry = UtcTimestamp.TryParse(PlainString.From(reader.GetString(5)), out var parsedNext)
                ? parsedNext.Primitive
                : UtcInstant.From(_clock.GetUtcNow());
            var created = UtcTimestamp.TryParse(PlainString.From(reader.GetString(6)), out var parsedCreated)
                ? parsedCreated.Primitive
                : UtcInstant.From(_clock.GetUtcNow());
            results.Add(new MobileOutboxEntry(
                PlainLong.From(reader.GetInt64(0)),
                NonEmptyString.From(PlainString.From(reader.GetString(1))),
                NonEmptyString.From(PlainString.From(reader.GetString(2))),
                PlainString.From(reader.GetString(3)),
                NonNegativeInt.From(PlainInt.From(reader.GetInt32(4))),
                nextRetry,
                created));
        }

        return results;
    }

    /// <summary>Deletes a successfully replayed outbox entry.</summary>
    public async Task MarkCompletedAsync(PlainLong id, CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        await _writeBarrier.ExecuteImmediateAsync(async (context, ct) =>
        {
            using var cmd = context.Connection.CreateCommand();
            cmd.Transaction = context.Transaction;
            cmd.CommandText = "DELETE FROM mobile_offline_outbox WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", id.Value);
            return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Schedules a retry or moves an entry to <c>dead_letter</c>.</summary>
    public async Task MarkRetryAsync(
        PlainLong id,
        UtcInstant nextRetryAtUtc,
        PlainBool deadLetter,
        CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var nextIso = nextRetryAtUtc.ToIsoString();

        await _writeBarrier.ExecuteImmediateAsync(async (context, ct) =>
        {
            using var cmd = context.Connection.CreateCommand();
            cmd.Transaction = context.Transaction;
            cmd.CommandText = """
                UPDATE mobile_offline_outbox
                SET attempt_count = attempt_count + 1,
                    status = @status,
                    next_retry_at_utc = @next
                WHERE id = @id;
                """;
            cmd.Parameters.AddWithValue("@status", deadLetter.Value ? "dead_letter" : "pending");
            cmd.Parameters.AddWithValue("@next", nextIso);
            cmd.Parameters.AddWithValue("@id", id.Value);
            return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Atomically records <paramref name="eventId"/> inside the rolling <see cref="MaxSeenPushEvents"/>
    /// deduplication table. Returns <see cref="PlainBool.True"/> if the event is new (caller should notify),
    /// or <see cref="PlainBool.False"/> if it was already processed (caller must suppress duplicate alert).
    /// </summary>
    public async Task<PlainBool> TryRecordPushEventAsync(
        PushEventId eventId,
        CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var nowIso = UtcInstant.From(_clock.GetUtcNow()).ToIsoString();

        var inserted = await _writeBarrier.ExecuteImmediateAsync(async (context, ct) =>
        {
            using var insertCmd = context.Connection.CreateCommand();
            insertCmd.Transaction = context.Transaction;
            insertCmd.CommandText = """
                INSERT OR IGNORE INTO mobile_seen_push_events (event_id, received_at_utc)
                VALUES (@eventId, @now);
                """;
            insertCmd.Parameters.AddWithValue("@eventId", eventId.ToString());
            insertCmd.Parameters.AddWithValue("@now", nowIso);
            var rows = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            if (rows > 0)
            {
                using var pruneCmd = context.Connection.CreateCommand();
                pruneCmd.Transaction = context.Transaction;
                pruneCmd.CommandText = """
                    DELETE FROM mobile_seen_push_events
                    WHERE event_id NOT IN (
                        SELECT event_id
                        FROM mobile_seen_push_events
                        ORDER BY received_at_utc DESC, rowid DESC
                        LIMIT @cap
                    );
                    """;
                pruneCmd.Parameters.AddWithValue("@cap", MaxSeenPushEvents);
                await pruneCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            return rows;
        }, cancellationToken).ConfigureAwait(false);

        return PlainBool.From(inserted > 0);
    }
}
