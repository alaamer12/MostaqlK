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
/// and atomically validates <c>rowsAffected == 1</c>, returning post-increment attempt counts.
/// Uses injected <see cref="TimeProvider"/> and <see cref="CanonicalTimestamp"/> exclusively.
/// </summary>
public sealed class SqliteBotStores(
    SqliteConnectionFactory factory,
    TimeProvider? timeProvider = null)
    : ICachedProjectRepository, IDeliveryLedgerRepository, IFeedCursorRepository
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    // ---------------- cached projects ----------------

    public async Task UpsertProjectsAsync(IReadOnlyList<CachedProject> projects, CancellationToken cancellationToken)
    {
        if (projects.Count == 0)
        {
            return;
        }

        using var connection = factory.CreateConnection();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        var nowIso = CanonicalTimestamp.NowUtcIso(_time);

        foreach (var project in projects)
        {
            var sourceWire = project.SourceId.ToString();
            var projectIdWire = project.SiteProjectId.ToString();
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
                upsert.Parameters.AddWithValue("$pid", projectIdWire);
                upsert.Parameters.AddWithValue("$title", StorageText.Sanitize(project.Title.Primitive.Value));
                upsert.Parameters.AddWithValue("$desc", (object?)StorageText.Sanitize(project.Description?.Value) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$cat", (object?)StorageText.Sanitize(project.CategorySlug?.Value) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$btext", (object?)StorageText.Sanitize(project.BudgetText?.Value) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$bmin", (object?)StorageText.Sanitize(project.BudgetMin?.Value) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$bmax", (object?)StorageText.Sanitize(project.BudgetMax?.Value) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$cur", (object?)project.CurrencyIso?.AsPlain().Value ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$props", project.ProposalCount is { } pc ? (object)(long)pc.Primitive.Value : DBNull.Value);
                upsert.Parameters.AddWithValue("$dur", (object?)StorageText.Sanitize(project.DurationText?.Value) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$owner", (object?)StorageText.Sanitize(project.OwnerRating?.Value) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$url", project.Url.ToString());
                upsert.Parameters.AddWithValue("$pub", (object?)CanonicalTimestamp.FormatUtcOrNull(project.PublishedAtUtc?.Primitive) ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$urlp", (object?)project.UrlPattern?.AsPlain().Value ?? DBNull.Value);
                upsert.Parameters.AddWithValue("$now", nowIso);
                await upsert.ExecuteNonQueryAsync(cancellationToken);
            }

            using (var deleteSkills = connection.CreateCommand())
            {
                deleteSkills.Transaction = transaction;
                deleteSkills.CommandText =
                    "DELETE FROM telegram_cached_project_skills WHERE source_id = $src AND site_project_id = $pid;";
                deleteSkills.Parameters.AddWithValue("$src", sourceWire);
                deleteSkills.Parameters.AddWithValue("$pid", projectIdWire);
                await deleteSkills.ExecuteNonQueryAsync(cancellationToken);
            }

            foreach (var skill in project.Skills)
            {
                var skillName = StorageText.Sanitize(skill.Primitive.Value);
                if (string.IsNullOrEmpty(skillName))
                {
                    continue;
                }

                using var insertSkill = connection.CreateCommand();
                insertSkill.Transaction = transaction;
                insertSkill.CommandText =
                    "INSERT OR IGNORE INTO telegram_cached_project_skills (source_id, site_project_id, skill_name) VALUES ($src, $pid, $skill);";
                insertSkill.Parameters.AddWithValue("$src", sourceWire);
                insertSkill.Parameters.AddWithValue("$pid", projectIdWire);
                insertSkill.Parameters.AddWithValue("$skill", skillName);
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
            if (!ProjectMatchPolicy.Matches(subscriber, project).Value)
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

    private async Task<int> EnqueueLedgerRowAsync(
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
        insert.Parameters.AddWithValue("$pid", project.SiteProjectId.ToString());
        insert.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso(_time));
        return await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DeliveryRow>> ClaimDueAsync(int limit, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        var utcNow = _time.GetUtcNow();
        var now = CanonicalTimestamp.FormatUtc(UtcInstant.From(utcNow));
        var leaseUntil = CanonicalTimestamp.FormatUtc(
            UtcInstant.From(utcNow.Add(DeliverySchedulerPolicy.ClaimLease)));
        var claimed = new List<DeliveryRow>();

        using (var select = connection.CreateCommand())
        {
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

                var lastSent = await LastSentAtAsync(connection, chatId, cancellationToken);
                if (lastSent is not null
                    && DeliverySchedulerPolicy.EarliestPerChatSend(UtcInstant.From(lastSent.Value)).Value > utcNow)
                {
                    continue;
                }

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
                var rowsAffected = await mark.ExecuteNonQueryAsync(cancellationToken);
                if (rowsAffected != 1)
                {
                    continue;
                }

                // Return post-increment attempt count so MaxAttempts fires accurately.
                claimed.Add(new DeliveryRow(
                    TelegramChatId.From(PlainLong.From(chatId)), sourceId, siteProjectId, attemptCount + 1,
                    project, languageTag.Value));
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
        command.Parameters.AddWithValue("$token", StorageText.Sanitize(token) ?? string.Empty);
        command.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso(_time));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task ResetTokenAsync(string feedName, CancellationToken cancellationToken)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM telegram_feed_cursors WHERE feed_name = $name;";
        command.Parameters.AddWithValue("$name", feedName);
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

        var skills = new List<SkillName>();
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
                var rawSkill = skillReader.GetString(0);
                if (!string.IsNullOrWhiteSpace(rawSkill))
                {
                    skills.Add(SkillName.From(PlainString.From(rawSkill)));
                }
            }
        }

        var storedPatternWire = await ReadStringOrNullAsync(reader, 12, cancellationToken);
        CanonicalProjectUrlPattern? parsedPatternOrNull =
            CanonicalProjectUrlPattern.TryFrom(PlainString.From(storedPatternWire ?? string.Empty), out var parsedPattern)
                ? parsedPattern
                : null;
        var urlPattern = parsedPatternOrNull ?? CanonicalProjectUrlPattern.Default;

        if (!SourceId.TryFrom(PlainString.From(sourceWire), out var sourceId)
            || !long.TryParse(siteProjectId, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var pidNum)
            || !SiteProjectId.TryFrom(PlainLong.From(pidNum), out var typedProjectId)
            || !CanonicalProjectUrl.TryFrom(PlainString.From(reader.GetString(10)), urlPattern, out var url))
        {
            return null;
        }

        var titleRaw = reader.GetString(0);
        if (string.IsNullOrWhiteSpace(titleRaw))
        {
            return null;
        }

        var description = await ReadStringOrNullAsync(reader, 1, cancellationToken);
        var categorySlug = await ReadStringOrNullAsync(reader, 2, cancellationToken);
        var budgetText = await ReadStringOrNullAsync(reader, 3, cancellationToken);
        var budgetMin = await ReadStringOrNullAsync(reader, 4, cancellationToken);
        var budgetMax = await ReadStringOrNullAsync(reader, 5, cancellationToken);
        var currencyRaw = await ReadStringOrNullAsync(reader, 6, cancellationToken);
        var proposalCountRaw = await ReadInt64OrNullAsync(reader, 7, cancellationToken);
        var durationText = await ReadStringOrNullAsync(reader, 8, cancellationToken);
        var ownerRating = await ReadStringOrNullAsync(reader, 9, cancellationToken);
        var publishedRaw = await ReadStringOrNullAsync(reader, 11, cancellationToken);

        CurrencyIso? currencyIso = currencyRaw is not null
            && CurrencyIso.TryFrom(PlainString.From(currencyRaw), out var parsedCurrency)
            ? parsedCurrency
            : null;
        ProposalCount? proposalCount = proposalCountRaw is { } pc && pc >= 0 && pc <= int.MaxValue
            ? ProposalCount.From(PlainInt.From((int)pc))
            : null;
        UtcTimestamp? publishedAt = publishedRaw is not null
            && CanonicalTimestamp.TryParseUtc(publishedRaw, out var parsedPublished)
            ? UtcTimestamp.From(UtcInstant.From(parsedPublished))
            : null;

        return new CachedProject(
            sourceId,
            typedProjectId,
            ProjectTitle.From(PlainString.From(titleRaw)),
            description is null ? null : PlainString.From(description),
            categorySlug is null ? null : PlainString.From(categorySlug),
            budgetText is null ? null : PlainString.From(budgetText),
            budgetMin is null ? null : PlainString.From(budgetMin),
            budgetMax is null ? null : PlainString.From(budgetMax),
            currencyIso,
            proposalCount,
            durationText is null ? null : PlainString.From(durationText),
            ownerRating is null ? null : PlainString.From(ownerRating),
            url,
            publishedAt,
            skills,
            parsedPatternOrNull);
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
        return value is not null && CanonicalTimestamp.TryParseUtc(value, out var parsed)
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
        var displayName = NonEmptyString.TryFrom(PlainString.From(reader.GetString(0)), out var dn)
            ? dn
            : NonEmptyString.From(PlainString.From("user"));
        var rowVersionRaw = reader.GetInt64(4);
        var rowVersion = PositiveLong.From(PlainLong.From(Math.Max(1L, rowVersionRaw)));

        return new SubscriberSnapshot(
            TelegramChatId.From(PlainLong.From(chatId)),
            displayName,
            SqliteSubscriberRepository.LanguageTagFromStorage(reader.GetString(1)),
            SubscriberStateCodec.ParseState(reader.GetString(2)),
            SubscriberStateCodec.ParseStep(reader.GetString(3)),
            sources,
            categories,
            SubscriberStateCodec.ParsePendingInput(
                await reader.IsDBNullAsync(5, cancellationToken) ? null : reader.GetString(5)),
            rowVersion);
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
            command.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso(_time));
        }

        command.Parameters.AddWithValue(param1.Name, param1.Value);
        if (param2 is { } p2)
        {
            command.Parameters.AddWithValue(p2.Name, p2.Value);
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
