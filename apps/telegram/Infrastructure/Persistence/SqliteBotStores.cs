using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Infrastructure.Persistence;

/// <summary>
/// Cache + ledger + cursor persistence over telegram.sv1.db. Delivery claims are lease-based:
/// claiming stamps <c>next_retry_at_utc</c> with <see cref="DeliverySchedulerPolicy.ClaimLease"/>
/// so an in-flight row cannot be re-claimed by the next dispatch cycle; outcome writers
/// (<c>MarkSent/Retryable/Permanent</c>) overwrite the lease with the real verdict.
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
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        foreach (var project in projects)
        {
            var sourceWire = project.SourceId.ToString();
            using (var upsert = connection.CreateCommand())
            {
                upsert.Transaction = transaction;
                upsert.CommandText = """
                    INSERT INTO telegram_cached_projects
                        (source_id, site_project_id, title, description, category_slug,
                         budget_text, budget_min, budget_max, currency_iso, proposal_count,
                         duration_text, owner_rating, url, published_at_utc, cached_at_utc,
                         url_pattern)
                    VALUES ($src, $pid, $title, $desc, $cat, $btext, $bmin, $bmax, $cur,
                            $props, $dur, $owner, $url, $pub, $now, $urlp)
                    ON CONFLICT(source_id, site_project_id) DO UPDATE SET
                        title = $title, description = $desc, category_slug = $cat,
                        budget_text = $btext, budget_min = $bmin, budget_max = $bmax,
                        currency_iso = $cur, proposal_count = $props, duration_text = $dur,
                        owner_rating = $owner, url = $url, published_at_utc = $pub,
                        cached_at_utc = $now, url_pattern = $urlp;
                    """;
                upsert.Parameters.AddWithValue("$src", sourceWire);
                upsert.Parameters.AddWithValue("$pid", StorageText.Sanitize(project.SiteProjectId));
                upsert.Parameters.AddWithValue("$title", StorageText.Sanitize(project.Title));
                upsert.Parameters.AddWithValue("$desc", (object?)StorageText.Sanitize(project.Description) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$cat", (object?)StorageText.Sanitize(project.CategorySlug) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$btext", (object?)StorageText.Sanitize(project.BudgetText) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$bmin", (object?)StorageText.Sanitize(project.BudgetMin) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$bmax", (object?)StorageText.Sanitize(project.BudgetMax) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$cur", (object?)StorageText.Sanitize(project.CurrencyIso) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$props", (object?)project.ProposalCount ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$dur", (object?)StorageText.Sanitize(project.DurationText) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$owner", (object?)StorageText.Sanitize(project.OwnerRating) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$url", project.Url.ToString());
                upsert.Parameters.AddWithValue("$pub", (object?)StorageText.Sanitize(project.PublishedAtUtc) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$urlp", (object?)StorageText.Sanitize(project.UrlPattern) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso());
                await upsert.ExecuteNonQueryAsync(cancellationToken);
            }

            using (var deleteSkills = connection.CreateCommand())
            {
                deleteSkills.Transaction = transaction;
                deleteSkills.CommandText =
                    "DELETE FROM telegram_cached_project_skills WHERE source_id = $src AND site_project_id = $pid;";
                deleteSkills.Parameters.AddWithValue("$src", sourceWire);
                deleteSkills.Parameters.AddWithValue("$pid", project.SiteProjectId);
                await deleteSkills.ExecuteNonQueryAsync(cancellationToken);
            }

            foreach (var skill in project.Skills)
            {
                if (string.IsNullOrEmpty(skill))
                {
                    continue;
                }

                using var insertSkill = connection.CreateCommand();
                insertSkill.Transaction = transaction;
                insertSkill.CommandText =
                    "INSERT OR IGNORE INTO telegram_cached_project_skills (source_id, site_project_id, skill_name) VALUES ($src, $pid, $skill);";
                insertSkill.Parameters.AddWithValue("$src", sourceWire);
                insertSkill.Parameters.AddWithValue("$pid", project.SiteProjectId);
                insertSkill.Parameters.AddWithValue("$skill", StorageText.Sanitize(skill));
                await insertSkill.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    // ---------------- delivery ledger ----------------

    public async Task<int> EnqueueMatchesAsync(CachedProject project, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        var subscribers = await ListActiveSubscribersAsync(connection, cancellationToken);
        var enqueued = 0;
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        foreach (var subscriber in subscribers)
        {
            if (!ProjectMatchPolicy.Matches(subscriber, project))
            {
                continue;
            }

            enqueued += await EnqueueLedgerRowAsync(
                connection, transaction, subscriber.ChatId.Primitive.Value, project, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return enqueued;
    }

    public async Task<int> EnqueueQueryMatchesAsync(
        CachedProject project, string queryId, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        var chatIds = new List<long>();
        using (var select = connection.CreateCommand())
        {
            // Saved-search alerts bypass ProjectMatchPolicy — the query IS the filter.
            // Same 'active' state gate the pref-match path uses via ListActiveSubscribersAsync.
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

        var enqueued = 0;
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        foreach (var chatId in chatIds)
        {
            enqueued += await EnqueueLedgerRowAsync(
                connection, transaction, chatId, project, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return enqueued;
    }

    /// <summary>
    /// The single ledger-enqueue decision: <c>INSERT OR IGNORE</c> on the
    /// (chat_id, source_id, site_project_id) PK with 'pending'/attempt 0 — shared by the
    /// pref-match and saved-query lanes so the row shape can never drift between them.
    /// </summary>
    private static async Task<int> EnqueueLedgerRowAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long chatId,
        CachedProject project,
        CancellationToken cancellationToken)
    {
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT OR IGNORE INTO telegram_delivery_ledger
                (chat_id, source_id, site_project_id, status, attempt_count, created_at_utc)
            VALUES ($chat, $src, $pid, 'pending', 0, $now);
            """;
        insert.Parameters.AddWithValue("$chat", chatId);
        insert.Parameters.AddWithValue("$src", project.SourceId.ToString());
        insert.Parameters.AddWithValue("$pid", StorageText.Sanitize(project.SiteProjectId));
        insert.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso());
        return await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DeliveryRow>> ClaimDueAsync(int limit, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        var now = CanonicalTimestamp.NowUtcIso();
        var leaseUntil = CanonicalTimestamp.FormatUtc(
            DateTimeOffset.UtcNow.Add(DeliverySchedulerPolicy.ClaimLease).UtcDateTime);
        var claimed = new List<DeliveryRow>();

        using (var select = connection.CreateCommand())
        {
            // Due = claimable status AND (no lease or lease expired). The claim
            // stamps next_retry_at_utc with the lease, so a row being dispatched
            // right now cannot be re-claimed by the next 1s cycle — that was the
            // duplicate-send bug: 'pending' ignored next_retry entirely.
            select.CommandText = """
                SELECT l.chat_id, l.source_id, l.site_project_id, l.attempt_count
                FROM telegram_delivery_ledger l
                JOIN telegram_subscribers s ON s.chat_id = l.chat_id AND s.state = 'active'
                WHERE l.status IN ('pending', 'failed_retryable')
                  AND (l.next_retry_at_utc IS NULL OR l.next_retry_at_utc <= $now)
                ORDER BY l.created_at_utc
                LIMIT $limit;
                """;
            select.Parameters.AddWithValue("$now", now);
            select.Parameters.AddWithValue("$limit", limit);
            using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var chatId = reader.GetInt64(0);
                var sourceWire = reader.GetString(1);
                var siteProjectId = reader.GetString(2);
                var attemptCount = reader.GetInt32(3);

                if (!SourceId.TryFrom(PlainString.From(sourceWire), out var sourceId))
                {
                    continue;
                }

                var project = await GetCachedProjectAsync(connection, sourceWire, siteProjectId, cancellationToken);
                if (project is null)
                {
                    continue;
                }

                var languageTag = await LoadSubscriberLanguageAsync(connection, chatId, cancellationToken);
                if (languageTag is null)
                {
                    continue;
                }

                // Per-chat courtesy: skip if last send was < PerChatInterval ago.
                var lastSent = await LastSentAtAsync(connection, chatId, cancellationToken);
                if (lastSent is not null
                    && DeliverySchedulerPolicy.EarliestPerChatSend(lastSent.Value) > DateTimeOffset.UtcNow)
                {
                    continue;
                }

                claimed.Add(new DeliveryRow(
                    TelegramChatId.From(PlainLong.From(chatId)), sourceId, siteProjectId, attemptCount,
                    project, languageTag.Value));

                using var mark = connection.CreateCommand();
                mark.CommandText = """
                    UPDATE telegram_delivery_ledger
                    SET status = 'pending', attempt_count = attempt_count + 1,
                        next_retry_at_utc = $lease
                    WHERE chat_id = $chat AND source_id = $src AND site_project_id = $pid
                      AND status IN ('pending', 'failed_retryable')
                      AND (next_retry_at_utc IS NULL OR next_retry_at_utc <= $now);
                    """;
                mark.Parameters.AddWithValue("$chat", chatId);
                mark.Parameters.AddWithValue("$src", sourceWire);
                mark.Parameters.AddWithValue("$pid", siteProjectId);
                mark.Parameters.AddWithValue("$lease", leaseUntil);
                mark.Parameters.AddWithValue("$now", now);
                await mark.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        return claimed;
    }

    public Task MarkSentAsync(TelegramChatId chatId, SourceId sourceId, string siteProjectId, TelegramMessageId telegramMessageId, CancellationToken cancellationToken) =>
        UpdateLedgerAsync(chatId, sourceId, siteProjectId, """
            UPDATE telegram_delivery_ledger
            SET status = 'sent', telegram_message_id = $mid, sent_at_utc = $now, last_error_code = NULL
            WHERE chat_id = $chat AND source_id = $src AND site_project_id = $pid;
            """, ("$mid", telegramMessageId.Primitive.Value), null, cancellationToken);

    public Task MarkRetryableAsync(TelegramChatId chatId, SourceId sourceId, string siteProjectId, int attemptCount, DateTimeOffset nextRetryAtUtc, string? errorCode, CancellationToken cancellationToken) =>
        UpdateLedgerAsync(chatId, sourceId, siteProjectId, """
            UPDATE telegram_delivery_ledger
            SET status = 'failed_retryable', next_retry_at_utc = $retry, last_error_code = $err
            WHERE chat_id = $chat AND source_id = $src AND site_project_id = $pid;
            """, ("$retry", CanonicalTimestamp.FormatUtc(UtcInstant.From(nextRetryAtUtc))), ("$err", (object?)errorCode ?? DBNull.Value), cancellationToken);

    public Task MarkPermanentAsync(TelegramChatId chatId, SourceId sourceId, string siteProjectId, int attemptCount, string? errorCode, CancellationToken cancellationToken) =>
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
        command.Parameters.AddWithValue("$token", StorageText.Sanitize(token));
        command.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // ---------------- internals ----------------

    private static async Task<CachedProject?> GetCachedProjectAsync(
        SqliteConnection connection, string sourceWire, string siteProjectId, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT title, description, category_slug, budget_text, budget_min, budget_max,
                   currency_iso, proposal_count, duration_text, owner_rating, url, published_at_utc,
                   url_pattern
            FROM telegram_cached_projects
            WHERE source_id = $src AND site_project_id = $pid;
            """;
        command.Parameters.AddWithValue("$src", sourceWire);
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
            skillCommand.Parameters.AddWithValue("$src", sourceWire);
            skillCommand.Parameters.AddWithValue("$pid", siteProjectId);
            using var skillReader = await skillCommand.ExecuteReaderAsync(cancellationToken);
            while (await skillReader.ReadAsync(cancellationToken))
            {
                skills.Add(skillReader.GetString(0));
            }
        }

        // Re-validate with the pattern captured at ingest: a source whose canonical shape is
        // not /project/{id}-{slug} stores its own grammar in url_pattern (NULL = default).
        var storedPatternWire = await ReadStringOrNullAsync(reader, 12, cancellationToken);
        var urlPattern = CanonicalProjectUrlPattern.TryFrom(
            PlainString.From(storedPatternWire ?? string.Empty), out var parsedPattern)
            ? parsedPattern
            : CanonicalProjectUrlPattern.Default;
        if (!SourceId.TryFrom(PlainString.From(sourceWire), out var sourceId)
            || !CanonicalProjectUrl.TryFrom(PlainString.From(reader.GetString(10)), urlPattern, out var url))
        {
            return null;
        }

        var description = await ReadStringOrNullAsync(reader, 1, cancellationToken);
        var categorySlug = await ReadStringOrNullAsync(reader, 2, cancellationToken);
        var budgetText = await ReadStringOrNullAsync(reader, 3, cancellationToken);
        var budgetMin = await ReadStringOrNullAsync(reader, 4, cancellationToken);
        var budgetMax = await ReadStringOrNullAsync(reader, 5, cancellationToken);
        var currencyIso = await ReadStringOrNullAsync(reader, 6, cancellationToken);
        var proposalCount = await ReadInt64OrNullAsync(reader, 7, cancellationToken);
        var durationText = await ReadStringOrNullAsync(reader, 8, cancellationToken);
        var ownerRating = await ReadStringOrNullAsync(reader, 9, cancellationToken);
        var publishedAtUtc = await ReadStringOrNullAsync(reader, 11, cancellationToken);

        return new CachedProject(
            sourceId, siteProjectId,
            reader.GetString(0),
            description,
            categorySlug,
            budgetText,
            budgetMin,
            budgetMax,
            currencyIso,
            proposalCount,
            durationText,
            ownerRating,
            url,
            publishedAtUtc,
            skills,
            storedPatternWire);
    }

    private static async Task<string?> ReadStringOrNullAsync(
        SqliteDataReader reader, int ordinal, CancellationToken cancellationToken) =>
        await reader.IsDBNullAsync(ordinal, cancellationToken) ? null : reader.GetString(ordinal);

    private static async Task<long?> ReadInt64OrNullAsync(
        SqliteDataReader reader, int ordinal, CancellationToken cancellationToken) =>
        await reader.IsDBNullAsync(ordinal, cancellationToken) ? null : reader.GetInt64(ordinal);

    private static async Task<LanguageTag?> LoadSubscriberLanguageAsync(
        SqliteConnection connection, long chatId, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT language_tag FROM telegram_subscribers WHERE chat_id = $chat AND state = 'active';";
        command.Parameters.AddWithValue("$chat", chatId);
        var lang = await command.ExecuteScalarAsync(cancellationToken) as string;
        return lang is null ? null : SqliteSubscriberRepository.LanguageTagFromStorage(lang);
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
        return value is not null
            && DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : null;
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
            SELECT display_name, language_tag, state, onboarding_step, row_version, pending_input
            FROM telegram_subscribers WHERE chat_id = $chatId;
            """;
        command.Parameters.AddWithValue("$chatId", chatId);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var sources = await SqliteSubscriberRepository.ReadSourceSetAsync(connection, chatId, cancellationToken);
        var categories = await ReadCategorySetAsync(connection, chatId, cancellationToken);
        return new SubscriberSnapshot(
            TelegramChatId.From(PlainLong.From(chatId)), reader.GetString(0),
            SqliteSubscriberRepository.LanguageTagFromStorage(reader.GetString(1)),
            SubscriberStateCodec.ParseState(reader.GetString(2)),
            SubscriberStateCodec.ParseStep(reader.GetString(3)),
            sources, categories,
            SubscriberStateCodec.ParsePendingInput(
                await reader.IsDBNullAsync(5, cancellationToken) ? null : reader.GetString(5)),
            reader.GetInt64(4));
    }

    private static async Task<HashSet<string>> ReadCategorySetAsync(
        SqliteConnection connection, long chatId, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT category_slug FROM telegram_subscriber_categories WHERE chat_id = $chatId;";
        command.Parameters.AddWithValue("$chatId", chatId);
        var set = new HashSet<string>(StringComparer.Ordinal);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            set.Add(reader.GetString(0));
        }

        return set;
    }

    private async Task UpdateLedgerAsync(
        TelegramChatId chatId, SourceId sourceId, string siteProjectId, string sql,
        (string Name, object Value) param1, (string Name, object Value)? param2,
        CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$chat", chatId.Primitive.Value);
        command.Parameters.AddWithValue("$src", sourceId.ToString());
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
