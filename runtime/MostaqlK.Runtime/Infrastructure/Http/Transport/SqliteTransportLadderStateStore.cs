using Dapper;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Transport;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http.Transport;

/// <summary>
/// SQLite-backed <see cref="ITransportLadderStateStore"/> over
/// <c>source_transport_state</c> (owned by <see cref="Database.Schema.TransportStateSchemaModule"/>).
/// Dumb-store law: integer counters with CHECK bounds, UTC ISO-8601 "O" timestamps via
/// <see cref="CanonicalTimestamp"/>, zero <c>datetime('now')</c>. Rows for unknown sources stay
/// inert — reads never join or validate against the sources registry.
/// Store failures degrade to "no persisted state" (hysteresis loss is tolerable and logged)
/// rather than failing the transport attempt itself.
/// </summary>
public sealed class SqliteTransportLadderStateStore : ITransportLadderStateStore
{
    /// <summary>Consecutive block signals required before <c>Auto</c> persists <c>active_tier='cffi'</c>.</summary>
    public const int DefaultEscalationThreshold = 2;

    /// <summary>Base cooldown after an escalation before the single <c>Requests</c> probe is emitted.</summary>
    public static readonly TimeSpan ProbeCooldown = TimeSpan.FromMinutes(30);

    /// <summary>Maximum exponential cooldown cap across repeated escalations.</summary>
    public static readonly TimeSpan MaxProbeCooldown = TimeSpan.FromHours(4);

    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly EscalationThreshold _escalationThreshold;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    /// <summary>Creates the store bound to <paramref name="connectionFactory"/>.</summary>
    public SqliteTransportLadderStateStore(SqliteConnectionFactory connectionFactory, int escalationThreshold = DefaultEscalationThreshold)
        : this(
            connectionFactory,
            EscalationThreshold.TryFrom(PlainInt.From(escalationThreshold), out var threshold)
                ? threshold
                : EscalationThreshold.From(PlainInt.From(DefaultEscalationThreshold)))
    {
    }

    /// <summary>Creates the store bound to <paramref name="connectionFactory"/> with a typed <see cref="EscalationThreshold"/>.</summary>
    public SqliteTransportLadderStateStore(SqliteConnectionFactory connectionFactory, EscalationThreshold escalationThreshold)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _escalationThreshold = escalationThreshold;
    }

    /// <inheritdoc />
    public async Task<PersistedTransportLadderState?> GetAsync(SourceId source, CancellationToken cancellationToken)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            var row = await connection.QuerySingleOrDefaultAsync<StateRow>(new CommandDefinition(
                "SELECT active_tier, next_probe_at_utc FROM source_transport_state WHERE source_id = @source;",
                new { source = source.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (row is null)
            {
                return null;
            }

            var tier = EffectiveTransportTierExtensions.TryParse(PlainString.From(row.ActiveTier), out var parsed)
                ? parsed
                : EffectiveTransportTier.Requests;
            UtcInstant? probeAt = row.NextProbeAtUtc is { } raw && UtcInstant.TryParse(PlainString.From(raw), out var instant)
                ? instant
                : null;
            return new PersistedTransportLadderState(tier, probeAt);
        }
        catch (SqliteException ex)
        {
            LogStoreFault(nameof(GetAsync), ex);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task RecordOutcomeAsync(
        SourceId source,
        EffectiveTransportTier? winnerTier,
        TransportSignalKind signal,
        PlainBool probeSucceeded,
        UtcInstant now,
        CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            using SqliteTransaction? transaction = (SqliteTransaction?)await connection
                .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var writeContext = new DbWriteContext(connection, transaction);

            await RecordOutcomeCoreAsync(writeContext, source, winnerTier, signal, probeSucceeded, now, cancellationToken)
                .ConfigureAwait(false);

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (SqliteException ex)
        {
            LogStoreFault(nameof(RecordOutcomeAsync), ex);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>Writes one ladder outcome inside the caller's <see cref="DbWriteContext"/> transaction.</summary>
    public async Task RecordOutcomeAsync(
        DbWriteContext writeContext,
        SourceId source,
        EffectiveTransportTier? winnerTier,
        TransportSignalKind signal,
        PlainBool probeSucceeded,
        UtcInstant now,
        CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await RecordOutcomeCoreAsync(writeContext, source, winnerTier, signal, probeSucceeded, now, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            LogStoreFault(nameof(RecordOutcomeAsync), ex);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task RecordOutcomeCoreAsync(
        DbWriteContext writeContext,
        SourceId source,
        EffectiveTransportTier? winnerTier,
        TransportSignalKind signal,
        PlainBool probeSucceeded,
        UtcInstant now,
        CancellationToken cancellationToken)
    {
        var row = await writeContext.Connection.QuerySingleOrDefaultAsync<StateRow>(new CommandDefinition(
            """
            SELECT active_tier, consecutive_blocks, escalation_count, escalated_at_utc,
                   next_probe_at_utc, last_signal_kind, updated_at_utc
            FROM source_transport_state WHERE source_id = @source;
            """,
            new { source = source.ToString() }, writeContext.Transaction, cancellationToken: cancellationToken))
            .ConfigureAwait(false);

        var (activeTier, blocks, escalations, escalatedAt, nextProbe, lastSignal) =
            ApplyOutcome(row, winnerTier, signal, probeSucceeded, now);

        await writeContext.Connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO source_transport_state
                (source_id, active_tier, consecutive_blocks, escalation_count,
                 escalated_at_utc, next_probe_at_utc, last_signal_kind, updated_at_utc)
            VALUES (@source, @tier, @blocks, @escalations, @escalatedAt, @nextProbe, @lastSignal, @updatedAt)
            ON CONFLICT(source_id) DO UPDATE SET
                active_tier        = excluded.active_tier,
                consecutive_blocks = excluded.consecutive_blocks,
                escalation_count   = excluded.escalation_count,
                escalated_at_utc   = excluded.escalated_at_utc,
                next_probe_at_utc  = excluded.next_probe_at_utc,
                last_signal_kind   = excluded.last_signal_kind,
                updated_at_utc     = excluded.updated_at_utc;
            """,
            new
            {
                source = source.ToString(),
                tier = activeTier.ToWire().Value,
                blocks,
                escalations,
                escalatedAt = CanonicalTimestamp.FormatUtcOrNull(escalatedAt),
                nextProbe = CanonicalTimestamp.FormatUtcOrNull(nextProbe),
                lastSignal = lastSignal is { } kind ? kind.ToWire().Value : null,
                updatedAt = CanonicalTimestamp.FormatUtc(now),
            },
            writeContext.Transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ResetAsync(SourceId source, UtcInstant now, CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM source_transport_state WHERE source_id = @source;",
                new { source = source.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            LogStoreFault(nameof(ResetAsync), ex);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TransportStateEntry>> ListAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            var rows = await connection.QueryAsync<StateRow>(new CommandDefinition(
                """
                SELECT source_id, active_tier, consecutive_blocks, escalation_count,
                       escalated_at_utc, next_probe_at_utc, last_signal_kind, updated_at_utc
                FROM source_transport_state ORDER BY source_id;
                """, cancellationToken: cancellationToken)).ConfigureAwait(false);

            var entries = new List<TransportStateEntry>();
            foreach (var row in rows)
            {
                if (!SourceId.TryFrom(PlainString.From(row.SourceId), out var sourceId))
                {
                    continue; // inert row for a removed/renamed source — skip, never crash
                }

                entries.Add(new TransportStateEntry(
                    sourceId,
                    ParseTier(row.ActiveTier),
                    NonNegativeInt.From(PlainInt.From(Math.Max(0, row.ConsecutiveBlocks))),
                    NonNegativeInt.From(PlainInt.From(Math.Max(0, row.EscalationCount))),
                    ParseInstant(row.EscalatedAtUtc),
                    ParseInstant(row.NextProbeAtUtc),
                    row.LastSignalKind is { } signal && TransportSignalKindExtensions.TryParse(PlainString.From(signal), out var parsed)
                        ? parsed
                        : null,
                    ParseInstant(row.UpdatedAtUtc) ?? UtcInstant.From(DateTimeOffset.MinValue)));
            }

            return entries;
        }
        catch (SqliteException ex)
        {
            LogStoreFault(nameof(ListAsync), ex);
            return [];
        }
    }

    private (EffectiveTransportTier Tier, int Blocks, int Escalations, UtcInstant? EscalatedAt,
        UtcInstant? NextProbe, TransportSignalKind? LastSignal) ApplyOutcome(
        StateRow? row,
        EffectiveTransportTier? winnerTier,
        TransportSignalKind signal,
        PlainBool probeSucceeded,
        UtcInstant now)
    {
        var active = ParseTier(row?.ActiveTier);
        var blocks = row?.ConsecutiveBlocks ?? 0;
        var escalations = row?.EscalationCount ?? 0;
        var escalatedAt = ParseInstant(row?.EscalatedAtUtc);
        var nextProbe = ParseInstant(row?.NextProbeAtUtc);

        if (winnerTier == EffectiveTransportTier.Cffi)
        {
            // The expensive rung won: persist the escalation with a probe cooldown so the next
            // attempt starts at Cffi until the cooldown emits exactly one Requests probe.
            if (active != EffectiveTransportTier.Cffi)
            {
                escalations++;
                escalatedAt = now;
            }

            return (EffectiveTransportTier.Cffi, 0, escalations, escalatedAt,
                UtcInstant.From(now.Value.Add(ComputeCooldown(escalations))), signal);
        }

        if (winnerTier == EffectiveTransportTier.Requests)
        {
            if (probeSucceeded.Value || active == EffectiveTransportTier.Requests)
            {
                // Clean probe win (or steady-state Requests win): de-escalate / stay cheap.
                return (EffectiveTransportTier.Requests, 0, escalations, escalatedAt, null, signal);
            }

            // Requests won while persisted state said Cffi without a probe flag — keep Cffi.
            return (active, blocks, escalations, escalatedAt, nextProbe, signal);
        }

        // Exhausted/aborted outcome: TLS/WAF block signals accumulate toward the escalation
        // threshold; WafTokenRequired is handled by mint-and-retry, not tier escalation.
        var isBlock = signal is TransportSignalKind.TlsOrWafBlocked;
        if (isBlock)
        {
            blocks++;
            if (blocks >= _escalationThreshold.Primitive.Value && active != EffectiveTransportTier.Cffi)
            {
                var nextEscalations = escalations + 1;
                return (EffectiveTransportTier.Cffi, blocks, nextEscalations, now,
                    UtcInstant.From(now.Value.Add(ComputeCooldown(nextEscalations))), signal);
            }
        }
        else if (signal == TransportSignalKind.Clean)
        {
            blocks = 0;
        }

        return (active, blocks, escalations, escalatedAt, nextProbe, signal);
    }

    private static TimeSpan ComputeCooldown(int escalations)
    {
        var exponent = Math.Clamp(escalations - 1, 0, 4);
        var minutes = Math.Min(MaxProbeCooldown.TotalMinutes, ProbeCooldown.TotalMinutes * Math.Pow(2, exponent));
        return TimeSpan.FromMinutes(minutes);
    }

    private static EffectiveTransportTier ParseTier(string? wire) =>
        wire is not null && EffectiveTransportTierExtensions.TryParse(PlainString.From(wire), out var tier)
            ? tier
            : EffectiveTransportTier.Requests;

    private static UtcInstant? ParseInstant(string? raw) =>
        raw is not null && UtcInstant.TryParse(PlainString.From(raw), out var instant) ? instant : null;

    private static void LogStoreFault(string operation, Exception cause) =>
        InteractionLogger.Mark(PlainString.From("TransportStateStore.Fault"), PlainString.From("W"),
            new { Operation = operation, Reason = cause.Message });

    private sealed class StateRow
    {
        public string SourceId { get; set; } = string.Empty;
        public string ActiveTier { get; set; } = "requests";
        public int ConsecutiveBlocks { get; set; }
        public int EscalationCount { get; set; }
        public string? EscalatedAtUtc { get; set; }
        public string? NextProbeAtUtc { get; set; }
        public string? LastSignalKind { get; set; }
        public string? UpdatedAtUtc { get; set; }
    }
}
