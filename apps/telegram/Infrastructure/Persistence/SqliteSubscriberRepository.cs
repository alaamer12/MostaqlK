using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Infrastructure.Persistence;

/// <summary>Shared factory for the bot's own store (<c>telegram.sv1.db</c>).</summary>
public static class TelegramDatabase
{
    public static SqliteConnectionFactory CreateFactory(string dataRoot)
    {
        var path = Path.Combine(dataRoot, "telegram.sv1.db");
        Directory.CreateDirectory(dataRoot);
        return new SqliteConnectionFactory(
            FilePathBrand.From(PlainString.From(path)),
            schemaModules: [new TelegramBotSchemaModule()]);
    }
}

/// <summary>SQLite implementation of <see cref="ISubscriberRepository"/> over telegram.sv1.db.</summary>
public sealed class SqliteSubscriberRepository(SqliteConnectionFactory factory) : ISubscriberRepository
{
    public async Task<SubscriberSnapshot?> GetAsync(TelegramChatId chatId, CancellationToken cancellationToken)
    {
        var chatKey = chatId.Primitive.Value;
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.display_name, s.language_tag, s.state, s.onboarding_step, s.row_version
            FROM telegram_subscribers s WHERE s.chat_id = $chatId;
            """;
        command.Parameters.AddWithValue("$chatId", chatKey);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var sources = await ReadSourceSetAsync(connection, chatKey, cancellationToken);
        var categories = await ReadSetAsync(connection, "telegram_subscriber_categories", "category_slug", chatKey, cancellationToken);
        return new SubscriberSnapshot(
            chatId,
            reader.GetString(0),
            LanguageTagFromStorage(reader.GetString(1)),
            SubscriberStateCodec.ParseState(reader.GetString(2)),
            SubscriberStateCodec.ParseStep(reader.GetString(3)),
            sources,
            categories,
            reader.GetInt64(4));
    }

    public async Task SaveAsync(SubscriberSnapshot subscriber, CancellationToken cancellationToken)
    {
        var chatKey = subscriber.ChatId.Primitive.Value;
        using var connection = factory.CreateConnection();
        using var transaction = connection.BeginTransaction();

        using (var upsert = connection.CreateCommand())
        {
            upsert.Transaction = transaction;
            upsert.CommandText = """
                INSERT INTO telegram_subscribers
                    (chat_id, display_name, language_tag, state, onboarding_step, row_version, created_at_utc, updated_at_utc)
                VALUES ($chatId, $name, $lang, $state, $step, $version, $now, $now)
                ON CONFLICT(chat_id) DO UPDATE SET
                    display_name = $name, language_tag = $lang, state = $state,
                    onboarding_step = $step, row_version = row_version + 1, updated_at_utc = $now;
                """;
            upsert.Parameters.AddWithValue("$chatId", chatKey);
            upsert.Parameters.AddWithValue("$name", subscriber.DisplayName);
            upsert.Parameters.AddWithValue("$lang", subscriber.LanguageTag.ToString());
            upsert.Parameters.AddWithValue("$state", SubscriberStateCodec.ToStorage(subscriber.State));
            upsert.Parameters.AddWithValue("$step", SubscriberStateCodec.ToStorage(subscriber.OnboardingStep));
            upsert.Parameters.AddWithValue("$version", subscriber.RowVersion);
            upsert.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso());
            await upsert.ExecuteNonQueryAsync(cancellationToken);
        }

        await ReplaceSetAsync(connection, transaction, "telegram_subscriber_sources", "source_id",
            chatKey, subscriber.Sources.Select(s => s.ToString()).ToArray(), cancellationToken);
        await ReplaceSetAsync(connection, transaction, "telegram_subscriber_categories", "category_slug",
            chatKey, subscriber.Categories.ToArray(), cancellationToken);

        transaction.Commit();
    }

    public async Task<IReadOnlyList<SubscriberSnapshot>> ListActiveAsync(CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT chat_id FROM telegram_subscribers WHERE state = 'active';";
        var ids = new List<long>();
        using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                ids.Add(reader.GetInt64(0));
            }
        }

        var result = new List<SubscriberSnapshot>(ids.Count);
        foreach (var id in ids)
        {
            var snapshot = await GetAsync(TelegramChatId.From(PlainLong.From(id)), cancellationToken);
            if (snapshot is not null)
            {
                result.Add(snapshot);
            }
        }

        return result;
    }

    public async Task MarkBlockedAsync(TelegramChatId chatId, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE telegram_subscribers SET state = 'blocked', updated_at_utc = $now
            WHERE chat_id = $chatId AND state <> 'blocked';
            """;
        command.Parameters.AddWithValue("$chatId", chatId.Primitive.Value);
        command.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Stored language_tag → brand; corrupt rows degrade to the product default.</summary>
    internal static LanguageTag LanguageTagFromStorage(string value) =>
        TelegramLanguages.ParseSupported(value) ?? TelegramLanguages.NewSubscriberDefault;

    /// <summary>Shared by <see cref="SqliteBotStores"/> — single-origin source_id set parsing.</summary>
    internal static async Task<HashSet<SourceId>> ReadSourceSetAsync(
        SqliteConnection connection, long chatId, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT source_id FROM telegram_subscriber_sources WHERE chat_id = $chatId;";
        command.Parameters.AddWithValue("$chatId", chatId);
        var set = new HashSet<SourceId>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (SourceId.TryFrom(PlainString.From(reader.GetString(0)), out var id))
            {
                set.Add(id);
            }
        }

        return set;
    }

    private static async Task<HashSet<string>> ReadSetAsync(
        SqliteConnection connection, string table, string column, long chatId, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {column} FROM {table} WHERE chat_id = $chatId;";
        command.Parameters.AddWithValue("$chatId", chatId);
        var set = new HashSet<string>(StringComparer.Ordinal);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            set.Add(reader.GetString(0));
        }

        return set;
    }

    private static async Task ReplaceSetAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string table,
        string column,
        long chatId,
        IReadOnlyCollection<string> values,
        CancellationToken cancellationToken)
    {
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = $"DELETE FROM {table} WHERE chat_id = $chatId;";
            delete.Parameters.AddWithValue("$chatId", chatId);
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var value in values)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = $"INSERT INTO {table} (chat_id, {column}) VALUES ($chatId, $value);";
            insert.Parameters.AddWithValue("$chatId", chatId);
            insert.Parameters.AddWithValue("$value", value);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}
