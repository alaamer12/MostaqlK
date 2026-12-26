using Dapper;
using Microsoft.Data.Sqlite;
using MostaqlK.Core.Transport;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.TestSupport;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring 2 — real SQLite: <c>source_transport_state</c> schema parity (FK check), hysteresis
/// escalation/probe/de-escalation persistence across store instances, and inert rows for
/// source ids the registry no longer knows.
/// </summary>
public sealed class TransportStateStoreTests
{
    private static readonly SourceId Source = SourceId.Mostaql;
    private static readonly UtcInstant T0 = UtcInstant.From(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    private static TestDatabase CreateDatabase() => TestDatabase.Create(
        [new CoreSchemaModule(), new TransportStateSchemaModule()]);

    [Fact]
    public async Task Schema_creates_table_and_foreign_key_check_is_clean()
    {
        using var db = CreateDatabase();
        using var connection = db.Factory.CreateConnection();

        var violations = (await connection.QueryAsync<string>(
            "PRAGMA foreign_key_check;")).ToArray();
        Assert.Empty(violations);

        var table = await connection.QuerySingleOrDefaultAsync<string>(
            "SELECT name FROM sqlite_master WHERE type='table' AND name='source_transport_state';");
        Assert.Equal("source_transport_state", table);
    }

    [Fact]
    public async Task Block_signals_escalate_to_cffi_after_threshold_and_schedule_probe()
    {
        using var db = CreateDatabase();
        var store = new SqliteTransportLadderStateStore(db.Factory, escalationThreshold: 2);

        await store.RecordOutcomeAsync(Source, null, TransportSignalKind.TlsOrWafBlocked,
            PlainBool.False, T0, CancellationToken.None);
        var mid = await store.GetAsync(Source, CancellationToken.None);
        Assert.Equal(EffectiveTransportTier.Requests, mid!.ActiveTier); // 1 block < threshold 2

        await store.RecordOutcomeAsync(Source, null, TransportSignalKind.TlsOrWafBlocked,
            PlainBool.False, T0, CancellationToken.None);
        var escalated = await store.GetAsync(Source, CancellationToken.None);

        Assert.Equal(EffectiveTransportTier.Cffi, escalated!.ActiveTier);
        Assert.NotNull(escalated.NextProbeAtUtc);
        Assert.True(escalated.NextProbeAtUtc.Value.Value > T0.Value.AddMinutes(29));
    }

    [Fact]
    public async Task State_survives_store_recreation()
    {
        using var db = CreateDatabase();
        var first = new SqliteTransportLadderStateStore(db.Factory, escalationThreshold: 1);
        await first.RecordOutcomeAsync(Source, EffectiveTransportTier.Cffi,
            TransportSignalKind.Clean, PlainBool.False, T0, CancellationToken.None);

        var second = new SqliteTransportLadderStateStore(db.Factory);
        var state = await second.GetAsync(Source, CancellationToken.None);

        Assert.Equal(EffectiveTransportTier.Cffi, state!.ActiveTier);
    }

    [Fact]
    public async Task Clean_probe_win_deescalates_back_to_requests()
    {
        using var db = CreateDatabase();
        var store = new SqliteTransportLadderStateStore(db.Factory);
        await store.RecordOutcomeAsync(Source, EffectiveTransportTier.Cffi,
            TransportSignalKind.Clean, PlainBool.False, T0, CancellationToken.None);

        await store.RecordOutcomeAsync(Source, EffectiveTransportTier.Requests,
            TransportSignalKind.Clean, PlainBool.True, T0, CancellationToken.None);
        var state = await store.GetAsync(Source, CancellationToken.None);

        Assert.Equal(EffectiveTransportTier.Requests, state!.ActiveTier);
        Assert.Null(state.NextProbeAtUtc);
    }

    [Fact]
    public async Task Requests_win_without_probe_flag_keeps_cffi()
    {
        using var db = CreateDatabase();
        var store = new SqliteTransportLadderStateStore(db.Factory);
        await store.RecordOutcomeAsync(Source, EffectiveTransportTier.Cffi,
            TransportSignalKind.Clean, PlainBool.False, T0, CancellationToken.None);

        // A Requests win that was NOT the scheduled probe must not silently de-escalate.
        await store.RecordOutcomeAsync(Source, EffectiveTransportTier.Requests,
            TransportSignalKind.Clean, PlainBool.False, T0, CancellationToken.None);
        var state = await store.GetAsync(Source, CancellationToken.None);

        Assert.Equal(EffectiveTransportTier.Cffi, state!.ActiveTier);
    }

    [Fact]
    public async Task Reset_returns_row_to_requests_with_zeroed_counters()
    {
        using var db = CreateDatabase();
        var store = new SqliteTransportLadderStateStore(db.Factory, escalationThreshold: 1);
        await store.RecordOutcomeAsync(Source, null, TransportSignalKind.TlsOrWafBlocked,
            PlainBool.False, T0, CancellationToken.None);
        Assert.NotNull(await store.GetAsync(Source, CancellationToken.None));

        await store.ResetAsync(Source, T0, CancellationToken.None);

        Assert.Null(await store.GetAsync(Source, CancellationToken.None));
    }

    [Fact]
    public async Task Unknown_source_row_is_inert_and_listed_only_when_parseable()
    {
        using var db = CreateDatabase();
        var store = new SqliteTransportLadderStateStore(db.Factory);

        // A row for a source id that can never parse must be skipped by ListAsync, never crash.
        using (var connection = db.Factory.CreateConnection())
        {
            await connection.ExecuteAsync(
                """
                INSERT INTO source_transport_state
                    (source_id, active_tier, consecutive_blocks, escalation_count,
                     escalated_at_utc, next_probe_at_utc, last_signal_kind, updated_at_utc)
                VALUES ('NOT A VALID ID!!', 'cffi', 0, 0, NULL, NULL, NULL, '2026-01-01T00:00:00.0000000+00:00');
                """);
        }

        var entries = await store.ListAsync(CancellationToken.None);
        Assert.DoesNotContain(entries, entry => entry.Source.ToString().Contains("NOT A VALID"));
    }
}
