using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Persistence;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;

namespace MostaqlK.Admin.Analytics;

internal interface IAnalyticsOutboxStore
{
    internal Task<bool> HasPendingAsync(CancellationToken cancellationToken = default);

    internal Task<AnalyticsChangeBatch> ReadPendingAsync(int limit, CancellationToken cancellationToken = default);

    internal Task<IReadOnlyList<AnalyticsSourceCheckpoint>> ReadCheckpointsAsync(CancellationToken cancellationToken = default);

    internal Task CompleteBatchAsync(AnalyticsChangeBatch batch, CancellationToken cancellationToken = default);

    internal Task MarkAllProcessedAsync(CancellationToken cancellationToken = default);

    internal Task ResetAsync(CancellationToken cancellationToken = default);
}

internal sealed record AnalyticsOutboxEvent(
    long Sequence,
    string SourceId,
    string EventType,
    string AggregateKey,
    string PayloadJson);

internal sealed record AnalyticsChangeBatch(IReadOnlyList<AnalyticsOutboxEvent> Events)
{
    public long MaxSequence => Events.Count == 0 ? 0 : Events[^1].Sequence;
}

internal sealed record AnalyticsSourceCheckpoint(
    string SourceId,
    long LastSequence,
    long SourceSequence,
    DateTimeOffset? SourceWatermarkUtc,
    DateTimeOffset UpdatedAtUtc);

internal sealed class SqliteAnalyticsOutboxStore(SqliteConnectionFactory connectionFactory) : IAnalyticsOutboxStore
{
    public async Task<bool> HasPendingAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM ingestion_outbox WHERE processed_at IS NULL LIMIT 1);";
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)) == 1;
    }

    public async Task<AnalyticsChangeBatch> ReadPendingAsync(int limit, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 5_000)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT sequence, source_id, event_type, aggregate_key, payload_json
            FROM ingestion_outbox
            WHERE processed_at IS NULL
            ORDER BY sequence
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        var events = new List<AnalyticsOutboxEvent>(Math.Min(limit, 128));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            events.Add(new AnalyticsOutboxEvent(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4)));
        }

        return new AnalyticsChangeBatch(events);
    }

    public async Task<IReadOnlyList<AnalyticsSourceCheckpoint>> ReadCheckpointsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT source_id, last_sequence, source_sequence, source_watermark_utc, updated_at_utc
            FROM projection_watermarks
            ORDER BY source_id;
            """;
        var checkpoints = new List<AnalyticsSourceCheckpoint>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            checkpoints.Add(new AnalyticsSourceCheckpoint(
                reader.GetString(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.IsDBNull(3) ? null : ParseTimestamp(reader.GetString(3)),
                ParseTimestamp(reader.GetString(4))));
        }

        return checkpoints;
    }

    public async Task CompleteBatchAsync(AnalyticsChangeBatch batch, CancellationToken cancellationToken = default)
    {
        if (batch.Events.Count == 0)
        {
            return;
        }

        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        using var connection = connectionFactory.CreateConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        var sequenceParameters = new List<string>(batch.Events.Count);
        for (var index = 0; index < batch.Events.Count; index++)
        {
            var name = $"$sequence{index}";
            sequenceParameters.Add(name);
            command.Parameters.AddWithValue(name, batch.Events[index].Sequence);
        }

        command.CommandText = $"""
            UPDATE ingestion_outbox
            SET processed_at = $processedAt,
                attempts = attempts + 1,
                last_error_code = NULL
            WHERE sequence IN ({string.Join(',', sequenceParameters)});
            """;
        command.Parameters.AddWithValue("$processedAt", CanonicalTimestamp.NowUtcIso());
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        foreach (var sourceGroup in batch.Events.GroupBy(item => item.SourceId, StringComparer.Ordinal))
        {
            command.Parameters.Clear();
            command.CommandText = """
                UPDATE projection_watermarks
                SET last_sequence = MAX(last_sequence, $sequence),
                    updated_at_utc = $updatedAt
                WHERE source_id = $source;
                """;
            command.Parameters.AddWithValue("$sequence", sourceGroup.Max(item => item.Sequence));
            command.Parameters.AddWithValue("$updatedAt", CanonicalTimestamp.NowUtcIso());
            command.Parameters.AddWithValue("$source", sourceGroup.Key);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkAllProcessedAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        using var connection = connectionFactory.CreateConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE ingestion_outbox
            SET processed_at = COALESCE(processed_at, $processedAt),
                attempts = attempts + CASE WHEN processed_at IS NULL THEN 1 ELSE 0 END,
                last_error_code = NULL;
            UPDATE projection_watermarks
            SET last_sequence = source_sequence,
                updated_at_utc = $processedAt;
            """;
        command.Parameters.AddWithValue("$processedAt", CanonicalTimestamp.NowUtcIso());
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        using var connection = connectionFactory.CreateConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE ingestion_outbox SET processed_at = NULL WHERE processed_at IS NOT NULL;
            UPDATE projection_watermarks SET last_sequence = 0, updated_at_utc = $updatedAt;
            """;
        command.Parameters.AddWithValue("$updatedAt", CanonicalTimestamp.NowUtcIso());
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureSchemaAsync(CancellationToken cancellationToken)
    {
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'ingestion_outbox';";
        if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null)
        {
            return;
        }

        await AdminDatabaseMigrator.InstallAsync(connectionFactory, cancellationToken).ConfigureAwait(false);
    }

    private static DateTimeOffset ParseTimestamp(string value) =>
        CanonicalTimestamp.TryParseUtc(value, out DateTimeOffset parsed)
            ? parsed
            : throw new FormatException($"Invalid outbox timestamp '{value}'.");
}
