using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Persistence;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Analytics;

internal interface IAnalyticsOutboxStore
{
    internal Task<PlainBool> HasPendingAsync(CancellationToken cancellationToken = default);

    internal Task<AnalyticsChangeBatch> ReadPendingAsync(PositiveInt limit, CancellationToken cancellationToken = default);

    internal Task<IReadOnlyList<AnalyticsSourceCheckpoint>> ReadCheckpointsAsync(CancellationToken cancellationToken = default);

    internal Task CompleteBatchAsync(AnalyticsChangeBatch batch, CancellationToken cancellationToken = default);

    internal Task MarkAllProcessedAsync(CancellationToken cancellationToken = default);

    internal Task ResetAsync(CancellationToken cancellationToken = default);
}

internal sealed record AnalyticsOutboxEvent(
    PositiveLong Sequence,
    SourceId SourceId,
    NonEmptyString EventType,
    EntityCompositeKey AggregateKey,
    NonEmptyString PayloadJson);

internal sealed record AnalyticsChangeBatch(IReadOnlyList<AnalyticsOutboxEvent> Events)
{
    public NonNegativeLong MaxSequence => Events.Count == 0 ? NonNegativeLong.Zero : Events[^1].Sequence;
}

internal sealed record AnalyticsSourceCheckpoint(
    SourceId SourceId,
    NonNegativeLong LastSequence,
    NonNegativeLong SourceSequence,
    UtcTimestamp? SourceWatermarkUtc,
    UtcTimestamp UpdatedAtUtc);

internal sealed class SqliteAnalyticsOutboxStore(SqliteConnectionFactory connectionFactory) : IAnalyticsOutboxStore
{
    public async Task<PlainBool> HasPendingAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM ingestion_outbox WHERE processed_at IS NULL LIMIT 1);";
        return PlainBool.From(Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 1);
    }

    public async Task<AnalyticsChangeBatch> ReadPendingAsync(PositiveInt limit, CancellationToken cancellationToken = default)
    {
        if (limit.Value > 5_000)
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
        command.Parameters.AddWithValue("$limit", limit.Value);
        var events = new List<AnalyticsOutboxEvent>(Math.Min(limit.Value, 128));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            events.Add(new AnalyticsOutboxEvent(
                PositiveLong.From(PlainLong.From(reader.GetInt64(0))),
                SourceId.From(PlainString.From(reader.GetString(1))),
                NonEmptyString.From(PlainString.From(reader.GetString(2))),
                EntityCompositeKey.From(PlainString.From(reader.GetString(3))),
                NonEmptyString.From(PlainString.From(reader.GetString(4)))));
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
                SourceId.From(PlainString.From(reader.GetString(0))),
                NonNegativeLong.From(PlainLong.From(reader.GetInt64(1))),
                NonNegativeLong.From(PlainLong.From(reader.GetInt64(2))),
                await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : ParseTimestamp(reader.GetString(3)),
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
        using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        var sequenceParameters = new List<string>(batch.Events.Count);
        for (var index = 0; index < batch.Events.Count; index++)
        {
            var name = $"$sequence{index}";
            sequenceParameters.Add(name);
            command.Parameters.AddWithValue(name, batch.Events[index].Sequence.Value);
        }

#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
        command.CommandText = $"""
            UPDATE ingestion_outbox
            SET processed_at = $processedAt,
                attempts = attempts + 1,
                last_error_code = NULL
            WHERE sequence IN ({string.Join(',', sequenceParameters)});
            """;
#pragma warning restore S2077
        command.Parameters.AddWithValue("$processedAt", CanonicalTimestamp.NowUtcIso());
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        foreach (var sourceGroup in batch.Events.GroupBy(item => item.SourceId))
        {
            command.Parameters.Clear();
            command.CommandText = """
                UPDATE projection_watermarks
                SET last_sequence = MAX(last_sequence, $sequence),
                    updated_at_utc = $updatedAt
                WHERE source_id = $source;
                """;
            command.Parameters.AddWithValue("$sequence", sourceGroup.Max(item => item.Sequence.Value));
            command.Parameters.AddWithValue("$updatedAt", CanonicalTimestamp.NowUtcIso());
            command.Parameters.AddWithValue("$source", sourceGroup.Key.ToString());
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkAllProcessedAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        using var connection = connectionFactory.CreateConnection();
        using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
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
        using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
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

    private static UtcTimestamp ParseTimestamp(string value) =>
        CanonicalTimestamp.TryParseUtc(value, out DateTimeOffset parsed)
            ? UtcTimestamp.From(UtcInstant.From(parsed))
            : throw new FormatException($"Invalid outbox timestamp '{value}'.");
}
