using Microsoft.Data.Sqlite;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Infrastructure.Persistence;

/// <summary>
/// Shared factory for the bot's own store (<c>telegram[.canary].sv1.db</c> —
/// the channel suffix comes from <see cref="ChannelIdentity"/>, so stable and
/// canary bots never share subscriber state under one data root).
/// </summary>
public static class TelegramDatabase
{
    public static SqliteConnectionFactory CreateFactory(string dataRoot)
    {
        var channel = ChannelIdentity.IsCanary ? ".canary" : string.Empty;
        var path = Path.Combine(dataRoot, $"telegram{channel}.sv1.db");
        Directory.CreateDirectory(dataRoot);
        return new SqliteConnectionFactory(
            FilePathBrand.From(PlainString.From(path)),
            schemaModules: [new TelegramBotSchemaModule()]);
    }
}

/// <summary>SQLite implementation of <see cref="ISubscriberRepository"/> over telegram.sv1.db.</summary>
public sealed class SqliteSubscriberRepository(
    SqliteConnectionFactory factory,
    TimeProvider? timeProvider = null) : ISubscriberRepository
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public async Task<SubscriberSnapshot?> GetAsync(TelegramChatId chatId, CancellationToken cancellationToken)
    {
        var chatKey = chatId.Primitive.Value;
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.display_name, s.language_tag, s.state, s.onboarding_step, s.row_version, s.pending_input
            FROM telegram_subscribers s WHERE s.chat_id = $chatId;
            """;
        command.Parameters.AddWithValue("$chatId", chatKey);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var sources = await ReadSourceSetAsync(connection, chatKey, cancellationToken);
        var categories = await ReadCategorySetAsync(connection, chatKey, cancellationToken);
        var displayName = NonEmptyString.TryFrom(PlainString.From(reader.GetString(0)), out var dn)
            ? dn
            : NonEmptyString.From(PlainString.From("user"));
        var rowVersion = PositiveLong.From(PlainLong.From(Math.Max(1L, reader.GetInt64(4))));

        return new SubscriberSnapshot(
            chatId,
            displayName,
            LanguageTagFromStorage(reader.GetString(1)),
            SubscriberStateCodec.ParseState(reader.GetString(2)),
            SubscriberStateCodec.ParseStep(reader.GetString(3)),
            sources,
            categories,
            SubscriberStateCodec.ParsePendingInput(
                await reader.IsDBNullAsync(5, cancellationToken) ? null : reader.GetString(5)),
            rowVersion);
    }

    public async Task SaveAsync(SubscriberSnapshot subscriber, CancellationToken cancellationToken)
    {
        var chatKey = subscriber.ChatId.Primitive.Value;
        await factory.GetWriteBarrier(timeProvider: _time).ExecuteImmediateAsync(async (ctx, ct) =>
        {
            var connection = ctx.Connection;
            var transaction = ctx.Transaction!;

            using (var upsert = connection.CreateCommand())
            {
                upsert.Transaction = transaction;
                upsert.CommandText = """
                    INSERT INTO telegram_subscribers
                        (chat_id, display_name, language_tag, state, onboarding_step, pending_input, row_version, created_at_utc, updated_at_utc)
                    VALUES ($chatId, $name, $lang, $state, $step, $pending, $version, $now, $now)
                    ON CONFLICT(chat_id) DO UPDATE SET
                        display_name = $name, language_tag = $lang, state = $state,
                        onboarding_step = $step, pending_input = $pending,
                        row_version = row_version + 1, updated_at_utc = $now;
                    """;
                upsert.Parameters.AddWithValue("$chatId", chatKey);
                upsert.Parameters.AddWithValue("$name", StorageText.Sanitize(subscriber.DisplayName.Value) ?? "user");
                upsert.Parameters.AddWithValue("$lang", subscriber.LanguageTag.ToString());
                upsert.Parameters.AddWithValue("$state", SubscriberStateCodec.ToStorage(subscriber.State));
                upsert.Parameters.AddWithValue("$step", SubscriberStateCodec.ToStorage(subscriber.OnboardingStep));
                upsert.Parameters.AddWithValue("$pending",
                    (object?)SubscriberStateCodec.ToStorage(subscriber.PendingInput) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$version", subscriber.RowVersion.Value);
                upsert.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso(_time));
                await upsert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await ReplaceSetAsync(connection, transaction,
                "DELETE FROM telegram_subscriber_sources WHERE chat_id = $chatId;",
                "INSERT INTO telegram_subscriber_sources (chat_id, source_id) VALUES ($chatId, $value);",
                chatKey, subscriber.Sources.Select(s => s.ToString()).ToArray(), ct).ConfigureAwait(false);
            await ReplaceSetAsync(connection, transaction,
                "DELETE FROM telegram_subscriber_categories WHERE chat_id = $chatId;",
                "INSERT INTO telegram_subscriber_categories (chat_id, category_slug) VALUES ($chatId, $value);",
                chatKey, subscriber.Categories.Select(c => c.Value).ToArray(), ct).ConfigureAwait(false);

            return true;
        }, cancellationToken).ConfigureAwait(false);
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
        command.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso(_time));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal static LanguageTag LanguageTagFromStorage(string value) =>
        TelegramLanguages.ParseSupported(PlainString.From(value)) ?? TelegramLanguages.NewSubscriberDefault;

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

    private static async Task<HashSet<NonEmptyString>> ReadCategorySetAsync(
        SqliteConnection connection, long chatId, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT category_slug FROM telegram_subscriber_categories WHERE chat_id = $chatId;";
        command.Parameters.AddWithValue("$chatId", chatId);
        var set = new HashSet<NonEmptyString>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (NonEmptyString.TryFrom(PlainString.From(reader.GetString(0)), out var category))
            {
                set.Add(category);
            }
        }

        return set;
    }

    private static async Task ReplaceSetAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string deleteSql,
        string insertSql,
        long chatId,
        IReadOnlyCollection<string> values,
        CancellationToken cancellationToken)
    {
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = deleteSql;
            delete.Parameters.AddWithValue("$chatId", chatId);
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var value in values)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = insertSql;
            insert.Parameters.AddWithValue("$chatId", chatId);
            insert.Parameters.AddWithValue("$value", StorageText.Sanitize(value) ?? value);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}
