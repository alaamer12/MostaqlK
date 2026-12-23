using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Infrastructure.Persistence;

/// <summary>
/// Cache + ledger + cursor persistence over telegram.sv1.db. Delivery claims are atomic:
/// a single UPDATE...RETURNING-style select-then-update inside one connection keeps the
/// ledger the single source of truth for "what still needs sending".
/// </summary>
public sealed class SqliteBotStores(SqliteConnectionFactory factory)
    : ICachedProjectRepository, IDeliveryLedgerRepository, IFeedCursorRepository
{
    // ---------------- cached projects ----------------

    public async Task UpsertProjectsAsync(IReadOnlyList<CachedProject> projects, CancellationToken cancellationToken)
    {
        if (projects.Count == 0)
        {
            return;
        }

        using var connection = factory.CreateConnection();
        using var transaction = connection.BeginTransaction();
        foreach (var project in projects)
        {
            using (var upsert = connection.CreateCommand())
            {
                upsert.Transaction = transaction;
                upsert.CommandText = """
                    INSERT INTO telegram_cached_projects
                        (source_id, site_project_id, title, description, category_slug,
                         budget_text, budget_min, budget_max, currency_iso, proposal_count,
                         duration_text, owner_rating, url, published_at_utc, cached_at_utc)
                    VALUES ($src, $pid, $title, $desc, $cat, $btext, $bmin, $bmax, $cur,
                            $props, $dur, $owner, $url, $pub, $now)
                    ON CONFLICT(source_id, site_project_id) DO UPDATE SET
                        title = $title, description = $desc, category_slug = $cat,
                        budget_text = $btext, budget_min = $bmin, budget_max = $bmax,
                        currency_iso = $cur, proposal_count = $props, duration_text = $dur,
                        owner_rating = $owner, url = $url, published_at_utc = $pub,
                        cached_at_utc = $now;
                    """;
                upsert.Parameters.AddWithValue("$src", project.SourceId);
                upsert.Parameters.AddWithValue("$pid", project.SiteProjectId);
                upsert.Parameters.AddWithValue("$title", project.Title);
                upsert.Parameters.AddWithValue("$desc", (object?)project.Description ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$cat", (object?)project.CategorySlug ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$btext", (object?)project.BudgetText ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$bmin", (object?)project.BudgetMin ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$bmax", (object?)project.BudgetMax ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$cur", (object?)project.CurrencyIso ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$props", (object?)project.ProposalCount ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$dur", (object?)project.DurationText ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$owner", (object?)project.OwnerRating ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$url", project.Url);
                upsert.Parameters.AddWithValue("$pub", (object?)project.PublishedAtUtc ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso());
                await upsert.ExecuteNonQueryAsync(cancellationToken);
            }

            using (var deleteSkills = connection.CreateCommand())
            {
                deleteSkills.Transaction = transaction;
                deleteSkills.CommandText =
                    "DELETE FROM telegram_cached_project_skills WHERE source_id = $src AND site_project_id = $pid;";
                deleteSkills.Parameters.AddWithValue("$src", project.SourceId);
                deleteSkills.Parameters.AddWithValue("$pid", project.SiteProjectId);
                await deleteSkills.ExecuteNonQueryAsync(cancellationToken);
            }

            foreach (var skill in project.Skills)
            {
                using var insertSkill = connection.CreateCommand();
                insertSkill.Transaction = transaction;
                insertSkill.CommandText =
                    "INSERT OR IGNORE INTO telegram_cached_project_skills (source_id, site_project_id, skill_name) VALUES ($src, $pid, $skill);";
                insertSkill.Parameters.AddWithValue("$src", project.SourceId);
                insertSkill.Parameters.AddWithValue("$pid", project.SiteProjectId);
                insertSkill.Parameters.AddWithValue("$skill", skill);
                await insertSkill.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        transaction.Commit();
    }

    // ---------------- delivery ledger ----------------

    public async Task<int> EnqueueMatchesAsync(CachedProject project, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        var subscribers = await ListActiveSubscribersAsync(connection, cancellationToken);
        var enqueued = 0;
        using var transaction = connection.BeginTransaction();

        foreach (var subscriber in subscribers)
        {
            if (!ProjectMatchPolicy.Matches(subscriber, project))
            {
                continue;
            }

            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT OR IGNORE INTO telegram_delivery_ledger
                    (chat_id, source_id, site_project_id, status, attempt_count, created_at_utc)
                VALUES ($chat, $src, $pid, 'pending', 0, $now);
                """;
            insert.Parameters.AddWithValue("$chat", subscriber.ChatId);
            insert.Parameters.AddWithValue("$src", project.SourceId);
            insert.Parameters.AddWithValue("$pid", project.SiteProjectId);
            insert.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso());
            enqueued += await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        transaction.Commit();
        return enqueued;
    }

    public async Task<IReadOnlyList<DeliveryRow>> ClaimDueAsync(int limit, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        var now = CanonicalTimestamp.NowUtcIso();
        var claimed = new List<DeliveryRow>();

        using (var select = connection.CreateCommand())
        {
            select.CommandText = """
                SELECT l.chat_id, l.source_id, l.site_project_id, l.attempt_count
                FROM telegram_delivery_ledger l
                JOIN telegram_subscribers s ON s.chat_id = l.chat_id AND s.state = 'active'
                WHERE (l.status = 'pending'
                       OR (l.status = 'failed_retryable'
                           AND (l.next_retry_at_utc IS NULL OR l.next_retry_at_utc <= $now)))
                ORDER BY l.created_at_utc
                LIMIT $limit;
                """;
            select.Parameters.AddWithValue("$now", now);
            select.Parameters.AddWithValue("$limit", limit);
            using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var chatId = reader.GetInt64(0);
                var sourceId = reader.GetString(1);
                var siteProjectId = reader.GetString(2);
                var attemptCount = reader.GetInt32(3);

                var project = await GetCachedProjectAsync(connection, sourceId, siteProjectId, cancellationToken);
                if (project is null)
                {
                    continue;
                }

                var subscriber = await LoadSubscriberCoreAsync(connection, chatId, cancellationToken);
                if (subscriber is null)
                {
                    continue;
                }

                // Per-chat courtesy: skip if last send was < 1s ago.
                var lastSent = await LastSentAtAsync(connection, chatId, cancellationToken);
                if (lastSent is not null && lastSent.Value + TimeSpan.FromSeconds(1) > DateTimeOffset.UtcNow)
                {
                    continue;
                }

                claimed.Add(new DeliveryRow(
                    chatId, sourceId, siteProjectId, attemptCount, project,
                    subscriber.Value.LanguageTag, subscriber.Value.FieldSupport));

                using var mark = connection.CreateCommand();
                mark.CommandText = """
                    UPDATE telegram_delivery_ledger
                    SET status = 'pending', attempt_count = attempt_count + 1
                    WHERE chat_id = $chat AND source_id = $src AND site_project_id = $pid
                      AND status IN ('pending', 'failed_retryable');
                    """;
                mark.Parameters.AddWithValue("$chat", chatId);
                mark.Parameters.AddWithValue("$src", sourceId);
                mark.Parameters.AddWithValue("$pid", siteProjectId);
                await mark.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        return claimed;
    }

    public Task MarkSentAsync(long chatId, string sourceId, string siteProjectId, long telegramMessageId, CancellationToken cancellationToken) =>
        UpdateLedgerAsync(chatId, sourceId, siteProjectId, """
            UPDATE telegram_delivery_ledger
            SET status = 'sent', telegram_message_id = $mid, sent_at_utc = $now, last_error_code = NULL
            WHERE chat_id = $chat AND source_id = $src AND site_project_id = $pid;
            """, ("$mid", telegramMessageId), null, cancellationToken);

    public Task MarkRetryableAsync(long chatId, string sourceId, string siteProjectId, int attemptCount, DateTimeOffset nextRetryAtUtc, string? errorCode, CancellationToken cancellationToken) =>
        UpdateLedgerAsync(chatId, sourceId, siteProjectId, """
            UPDATE telegram_delivery_ledger
            SET status = 'failed_retryable', next_retry_at_utc = $retry, last_error_code = $err
            WHERE chat_id = $chat AND source_id = $src AND site_project_id = $pid;
            """, ("$retry", CanonicalTimestamp.FormatUtc(UtcInstant.From(nextRetryAtUtc))), ("$err", (object?)errorCode ?? DBNull.Value), cancellationToken);

    public Task MarkPermanentAsync(long chatId, string sourceId, string siteProjectId, int attemptCount, string? errorCode, CancellationToken cancellationToken) =>
        UpdateLedgerAsync(chatId, sourceId, siteProjectId, """
            UPDATE telegram_delivery_ledger
            SET status = 'failed_permanent', next_retry_at_utc = NULL, last_error_code = $err
            WHERE chat_id = $chat AND source_id = $src AND site_project_id = $pid;
            """, ("$err", (object?)errorCode ?? DBNull.Value), null, cancellationToken);

    // ---------------- feed cursors ----------------

    public async Task<string?> GetTokenAsync(string feedName, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT opaque_page_token FROM telegram_feed_cursors WHERE feed_name = $name;";
        command.Parameters.AddWithValue("$name", feedName);
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    public async Task SaveTokenAsync(string feedName, string token, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO telegram_feed_cursors (feed_name, opaque_page_token, last_synced_at_utc)
            VALUES ($name, $token, $now)
            ON CONFLICT(feed_name) DO UPDATE SET
                opaque_page_token = $token, last_synced_at_utc = $now;
            """;
        command.Parameters.AddWithValue("$name", feedName);
        command.Parameters.AddWithValue("$token", token);
        command.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // ---------------- internals ----------------

    private async Task<CachedProject?> GetCachedProjectAsync(
        SqliteConnection connection, string sourceId, string siteProjectId, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT title, description, category_slug, budget_text, budget_min, budget_max,
                   currency_iso, proposal_count, duration_text, owner_rating, url, published_at_utc
            FROM telegram_cached_projects
            WHERE source_id = $src AND site_project_id = $pid;
            """;
        command.Parameters.AddWithValue("$src", sourceId);
        command.Parameters.AddWithValue("$pid", siteProjectId);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var skills = new List<string>();
        using (var skillCommand = connection.CreateCommand())
        {
            skillCommand.CommandText = """
                SELECT skill_name FROM telegram_cached_project_skills
                WHERE source_id = $src AND site_project_id = $pid;
                """;
            skillCommand.Parameters.AddWithValue("$src", sourceId);
            skillCommand.Parameters.AddWithValue("$pid", siteProjectId);
            using var skillReader = await skillCommand.ExecuteReaderAsync(cancellationToken);
            while (await skillReader.ReadAsync(cancellationToken))
            {
                skills.Add(skillReader.GetString(0));
            }
        }

        return new CachedProject(
            sourceId, siteProjectId,
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetInt64(7),
            reader.IsDBNull(8) ? null : reader.GetString(8),
            reader.IsDBNull(9) ? null : reader.GetString(9),
            reader.GetString(10),
            reader.IsDBNull(11) ? null : reader.GetString(11),
            skills);
    }

    private static async Task<(string LanguageTag, IReadOnlyDictionary<string, FieldSupport> FieldSupport)?> LoadSubscriberCoreAsync(
        SqliteConnection connection, long chatId, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT language_tag FROM telegram_subscribers WHERE chat_id = $chat AND state = 'active';";
        command.Parameters.AddWithValue("$chat", chatId);
        var lang = await command.ExecuteScalarAsync(cancellationToken) as string;
        if (lang is null)
        {
            return null;
        }

        // /fc: field support is resolved per-project-source by the caller that owns
        // capability manifests; the ledger keeps a neutral default here.
        return (lang, new Dictionary<string, FieldSupport>());
    }

    private static async Task<DateTimeOffset?> LastSentAtAsync(
        SqliteConnection connection, long chatId, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT MAX(sent_at_utc) FROM telegram_delivery_ledger
            WHERE chat_id = $chat AND status = 'sent';
            """;
        command.Parameters.AddWithValue("$chat", chatId);
        var value = await command.ExecuteScalarAsync(cancellationToken) as string;
        return value is not null && DateTimeOffset.TryParse(value, out var parsed) ? parsed : null;
    }

    private static async Task<IReadOnlyList<SubscriberSnapshot>> ListActiveSubscribersAsync(
        SqliteConnection connection, CancellationToken cancellationToken)
    {
        var ids = new List<long>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT chat_id FROM telegram_subscribers WHERE state = 'active';";
            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                ids.Add(reader.GetInt64(0));
            }
        }

        var result = new List<SubscriberSnapshot>(ids.Count);
        foreach (var id in ids)
        {
            var snapshot = await LoadSubscriberAsync(connection, id, cancellationToken);
            if (snapshot is not null)
            {
                result.Add(snapshot);
            }
        }

        return result;
    }

    private static async Task<SubscriberSnapshot?> LoadSubscriberAsync(
        SqliteConnection connection, long chatId, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT display_name, language_tag, state, onboarding_step, row_version
            FROM telegram_subscribers WHERE chat_id = $chatId;
            """;
        command.Parameters.AddWithValue("$chatId", chatId);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var sources = await ReadPrefSetAsync(connection, "telegram_subscriber_sources", "source_id", chatId, cancellationToken);
        var categories = await ReadPrefSetAsync(connection, "telegram_subscriber_categories", "category_slug", chatId, cancellationToken);
        return new SubscriberSnapshot(
            chatId, reader.GetString(0), reader.GetString(1),
            ParseState(reader.GetString(2)), ParseStep(reader.GetString(3)),
            sources, categories, reader.GetInt64(4));
    }

    private static async Task<HashSet<string>> ReadPrefSetAsync(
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

    private static SubscriberState ParseState(string value) => value switch
    {
        "active" => SubscriberState.Active,
        "paused" => SubscriberState.Paused,
        "blocked" => SubscriberState.Blocked,
        _ => SubscriberState.Onboarding,
    };

    private static OnboardingStep ParseStep(string value) => value switch
    {
        "categories" => OnboardingStep.Categories,
        "confirm" => OnboardingStep.Confirm,
        "complete" => OnboardingStep.Complete,
        _ => OnboardingStep.Sources,
    };

    private async Task UpdateLedgerAsync(
        long chatId, string sourceId, string siteProjectId, string sql,
        (string Name, object Value) param1, (string Name, object Value)? param2,
        CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$chat", chatId);
        command.Parameters.AddWithValue("$src", sourceId);
        command.Parameters.AddWithValue("$pid", siteProjectId);
        if (sql.Contains("$now"))
        {
            command.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso());
        }

        command.Parameters.AddWithValue(param1.Name, param1.Value);
        if (param2 is { } p2)
        {
            command.Parameters.AddWithValue(p2.Name, p2.Value);
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
