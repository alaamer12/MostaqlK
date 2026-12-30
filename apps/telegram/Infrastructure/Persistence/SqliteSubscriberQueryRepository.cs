using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Infrastructure.Persistence;

/// <summary>
/// SQLite implementation of <see cref="ISubscriberQueryRepository"/> over
/// <c>telegram_subscriber_queries</c> (telegram.sv1.db schema v2).
/// </summary>
public sealed class SqliteSubscriberQueryRepository(
    SqliteConnectionFactory factory,
    ISubscriberRepository subscribers,
    TimeProvider? timeProvider = null) : ISubscriberQueryRepository
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    public async Task<IReadOnlyList<SavedQueryRef>> ListAsync(
        TelegramChatId chatId, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT query_id, source_id, query_text
            FROM telegram_subscriber_queries
            WHERE chat_id = $chatId
            ORDER BY created_at_utc, query_id;
            """;
        command.Parameters.AddWithValue("$chatId", chatId.Primitive.Value);
        var rows = new List<SavedQueryRef>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (SourceId.TryFrom(PlainString.From(reader.GetString(1)), out var sourceId))
            {
                rows.Add(new SavedQueryRef(reader.GetString(0), sourceId, reader.GetString(2)));
            }
        }

        return rows;
    }

    public async Task<IReadOnlyList<string>> ListDistinctQueryIdsAsync(CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT query_id FROM telegram_subscriber_queries ORDER BY query_id;";
        var ids = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    public async Task<IReadOnlyList<SubscriberSnapshot>> ListSubscribersAsync(
        string queryId, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        var chatIds = new List<long>();
        using (var select = connection.CreateCommand())
        {
            select.CommandText = """
                SELECT q.chat_id FROM telegram_subscriber_queries q
                JOIN telegram_subscribers s ON s.chat_id = q.chat_id AND s.state = 'active'
                WHERE q.query_id = $queryId;
                """;
            select.Parameters.AddWithValue("$queryId", queryId);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                chatIds.Add(reader.GetInt64(0));
            }
        }

        var result = new List<SubscriberSnapshot>(chatIds.Count);
        foreach (var chatId in chatIds)
        {
            var snapshot = await subscribers
                .GetAsync(TelegramChatId.From(PlainLong.From(chatId)), cancellationToken)
                .ConfigureAwait(false);
            if (snapshot is not null)
            {
                result.Add(snapshot);
            }
        }

        return result;
    }

    public async Task<bool> AddAsync(
        TelegramChatId chatId, SavedQueryRef query, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO telegram_subscriber_queries
                (chat_id, query_id, source_id, query_text, created_at_utc)
            VALUES ($chatId, $queryId, $sourceId, $queryText, $now);
            """;
        command.Parameters.AddWithValue("$chatId", chatId.Primitive.Value);
        command.Parameters.AddWithValue("$queryId", query.QueryId);
        command.Parameters.AddWithValue("$sourceId", query.SourceId.ToString());
        command.Parameters.AddWithValue("$queryText", StorageText.Sanitize(query.QueryText));
        command.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso(_time));
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<bool> RemoveAsync(
        TelegramChatId chatId, string queryId, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM telegram_subscriber_queries
            WHERE chat_id = $chatId AND query_id = $queryId;
            """;
        command.Parameters.AddWithValue("$chatId", chatId.Primitive.Value);
        command.Parameters.AddWithValue("$queryId", queryId);
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<int> RemoveAllForQueryAsync(string queryId, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM telegram_subscriber_queries WHERE query_id = $queryId;";
        command.Parameters.AddWithValue("$queryId", queryId);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> CountAsync(TelegramChatId chatId, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM telegram_subscriber_queries WHERE chat_id = $chatId;";
        command.Parameters.AddWithValue("$chatId", chatId.Primitive.Value);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is long count ? (int)count : 0;
    }
}
