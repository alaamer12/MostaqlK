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

    /// <summary>Cooldown after an escalation before the single <c>Requests</c> probe is emitted.</summary>
    public static readonly TimeSpan ProbeCooldown = TimeSpan.FromMinutes(30);

    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly int _escalationThreshold;

    /// <summary>Creates the store bound to <paramref name="connectionFactory"/>.</summary>
    public SqliteTransportLadderStateStore(SqliteConnectionFactory connectionFactory, int escalationThreshold = DefaultEscalationThreshold)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        _escalationThreshold = escalationThreshold is >= 1 and <= 10
            ? escalationThreshold
            : DefaultEscalationThreshold;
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
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            using SqliteTransaction? transaction = (SqliteTransaction?)await connection
                .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            var row = await connection.QuerySingleOrDefaultAsync<StateRow>(new CommandDefinition(
                """
                SELECT active_tier, consecutive_blocks, escalation_count, escalated_at_utc,
                       next_probe_at_utc, last_signal_kind, updated_at_utc
                FROM source_transport_state WHERE source_id = @source;
                """,
                new { source = source.ToString() }, transaction, cancellationToken: cancellationToken))
                .ConfigureAwait(false);

            var (activeTier, blocks, escalations, escalatedAt, nextProbe, lastSignal) =
                ApplyOutcome(row, winnerTier, signal, probeSucceeded, now);

            await connection.ExecuteAsync(new CommandDefinition(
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
                transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (SqliteException ex)
        {
            LogStoreFault(nameof(RecordOutcomeAsync), ex);
        }
    }

    /// <inheritdoc />
    public async Task ResetAsync(SourceId source, UtcInstant now, CancellationToken cancellationToken)
    {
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
                UtcInstant.From(now.Value.Add(ProbeCooldown)), signal);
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

        // Exhausted/aborted outcome: block signals accumulate toward the escalation threshold.
        var isBlock = signal is TransportSignalKind.TlsOrWafBlocked or TransportSignalKind.WafTokenRequired;
        if (isBlock)
        {
            blocks++;
            if (blocks >= _escalationThreshold && active != EffectiveTransportTier.Cffi)
            {
                return (EffectiveTransportTier.Cffi, blocks, escalations + 1, now,
                    UtcInstant.From(now.Value.Add(ProbeCooldown)), signal);
            }
        }
        else if (signal == TransportSignalKind.Clean)
        {
            blocks = 0;
        }

        return (active, blocks, escalations, escalatedAt, nextProbe, signal);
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
