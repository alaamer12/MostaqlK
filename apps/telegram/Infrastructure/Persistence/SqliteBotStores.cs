using System.Globalization;
using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Infrastructure.Persistence;

/// <summary>
/// Cache + ledger + cursor persistence over telegram.sv1.db routed through
/// <see cref="SqliteWriteBarrier"/> (<c>BEGIN IMMEDIATE</c>, zero <c>DEFERRED</c> write
/// transactions, zero writes inside an open <see cref="SqliteDataReader"/>). Delivery claims
/// batch subscriber prefs, cooldown lookups, and cached project payloads outside any reader
/// before stamping leases atomically with <c>rowsAffected == 1</c>.
/// </summary>
public sealed class SqliteBotStores(
    SqliteConnectionFactory factory,
    TimeProvider? timeProvider = null)
    : ICachedProjectRepository, IDeliveryLedgerRepository, IFeedCursorRepository
{
    private const int SqliteInChunkSize = 400;

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    private SqliteWriteBarrier WriteBarrier => factory.GetWriteBarrier(timeProvider: _time);

    // ---------------- cached projects ----------------

    public async Task UpsertProjectsAsync(IReadOnlyList<CachedProject> projects, CancellationToken cancellationToken)
    {
        if (projects.Count == 0)
        {
            return;
        }

        await WriteBarrier.ExecuteImmediateAsync(async (ctx, ct) =>
        {
            var connection = ctx.Connection;
            var transaction = ctx.Transaction!;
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
                    await upsert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                using (var deleteSkills = connection.CreateCommand())
                {
                    deleteSkills.Transaction = transaction;
                    deleteSkills.CommandText =
                        "DELETE FROM telegram_cached_project_skills WHERE source_id = $src AND site_project_id = $pid;";
                    deleteSkills.Parameters.AddWithValue("$src", sourceWire);
                    deleteSkills.Parameters.AddWithValue("$pid", projectIdWire);
                    await deleteSkills.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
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
                    await insertSkill.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }

            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    // ---------------- delivery ledger ----------------

    public Task<int> EnqueueMatchesAsync(CachedProject project, CancellationToken cancellationToken) =>
        EnqueueMatchesBatchAsync([project], cancellationToken);

    public async Task<int> EnqueueMatchesBatchAsync(
        IReadOnlyList<CachedProject> projects, CancellationToken cancellationToken)
    {
        if (projects.Count == 0)
        {
            return 0;
        }

        IReadOnlyList<SubscriberSnapshot> subscribers;
        using (var readConnection = factory.CreateConnection())
        {
            subscribers = await ListActiveSubscribersBatchedAsync(readConnection, cancellationToken).ConfigureAwait(false);
        }

        if (subscribers.Count == 0)
        {
            return 0;
        }

        var pairs = new List<(long ChatId, CachedProject Project)>();
        foreach (var project in projects)
        {
            foreach (var subscriber in subscribers)
            {
                if (ProjectMatchPolicy.Matches(subscriber, project).Value)
                {
                    pairs.Add((subscriber.ChatId.Primitive.Value, project));
                }
            }
        }

        if (pairs.Count == 0)
        {
            return 0;
        }

        return await WriteBarrier.ExecuteImmediateAsync(async (ctx, ct) =>
        {
            var enqueued = 0;
            var nowIso = CanonicalTimestamp.NowUtcIso(_time);
            foreach (var (chatId, project) in pairs)
            {
                enqueued += await EnqueueLedgerRowAsync(ctx.Connection, ctx.Transaction!, chatId, project, nowIso, ct)
                    .ConfigureAwait(false);
            }

            return enqueued;
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task<int> EnqueueQueryMatchesAsync(
        CachedProject project, string queryId, CancellationToken cancellationToken) =>
        EnqueueQueryMatchesBatchAsync([project], queryId, cancellationToken);

    public async Task<int> EnqueueQueryMatchesBatchAsync(
        IReadOnlyList<CachedProject> projects, string queryId, CancellationToken cancellationToken)
    {
        if (projects.Count == 0)
        {
            return 0;
        }

        var chatIds = new List<long>();
        using (var readConnection = factory.CreateConnection())
        using (var select = readConnection.CreateCommand())
        {
            select.CommandText = """
                SELECT q.chat_id FROM telegram_subscriber_queries q
                JOIN telegram_subscribers s ON s.chat_id = q.chat_id AND s.state = 'active'
                WHERE q.query_id = $queryId;
                """;
            select.Parameters.AddWithValue("$queryId", queryId);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                chatIds.Add(reader.GetInt64(0));
            }
        }

        if (chatIds.Count == 0)
        {
            return 0;
        }

        return await WriteBarrier.ExecuteImmediateAsync(async (ctx, ct) =>
        {
            var enqueued = 0;
            var nowIso = CanonicalTimestamp.NowUtcIso(_time);
            foreach (var project in projects)
            {
                foreach (var chatId in chatIds)
                {
                    enqueued += await EnqueueLedgerRowAsync(ctx.Connection, ctx.Transaction!, chatId, project, nowIso, ct)
                        .ConfigureAwait(false);
                }
            }

            return enqueued;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> EnqueueLedgerRowAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long chatId,
        CachedProject project,
        string nowIso,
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
        insert.Parameters.AddWithValue("$now", nowIso);
        return await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DeliveryRow>> ClaimDueAsync(int limit, CancellationToken cancellationToken)
    {
        if (limit <= 0)
        {
            return [];
        }

        var utcNow = _time.GetUtcNow();
        var now = CanonicalTimestamp.FormatUtc(UtcInstant.From(utcNow));
        var leaseUntil = CanonicalTimestamp.FormatUtc(
            UtcInstant.From(utcNow.Add(DeliverySchedulerPolicy.ClaimLease)));

        return await WriteBarrier.ExecuteImmediateAsync(async (ctx, ct) =>
        {
            var connection = ctx.Connection;
            var transaction = ctx.Transaction!;

            // Step 1: Load candidate ledger rows joined with active subscriber language_tag.
            // Reader closes immediately before any subsequent query or UPDATE.
            var candidates = new List<ClaimCandidate>();
            using (var select = connection.CreateCommand())
            {
                select.Transaction = transaction;
                select.CommandText = """
                    SELECT l.chat_id, l.source_id, l.site_project_id, l.attempt_count, s.language_tag
                    FROM telegram_delivery_ledger l
                    JOIN telegram_subscribers s ON s.chat_id = l.chat_id AND s.state = 'active'
                    WHERE l.status IN ('pending', 'failed_retryable')
                      AND (l.next_retry_at_utc IS NULL OR l.next_retry_at_utc <= $now)
                    ORDER BY l.created_at_utc
                    LIMIT $limit;
                    """;
                select.Parameters.AddWithValue("$now", now);
                select.Parameters.AddWithValue("$limit", limit);
                await using var reader = await select.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    var chatId = reader.GetInt64(0);
                    var sourceWire = reader.GetString(1);
                    var siteProjectId = reader.GetString(2);
                    var attemptCount = reader.GetInt32(3);
                    var languageRaw = reader.GetString(4);

                    if (!SourceId.TryFrom(PlainString.From(sourceWire), out var sourceId))
                    {
                        continue;
                    }

                    candidates.Add(new ClaimCandidate(
                        chatId,
                        sourceWire,
                        sourceId,
                        siteProjectId,
                        attemptCount,
                        SqliteSubscriberRepository.LanguageTagFromStorage(languageRaw)));
                }
            }

            if (candidates.Count == 0)
            {
                return (IReadOnlyList<DeliveryRow>)[];
            }

            // Step 2: Batch-load last sent timestamps across distinct candidate chats (outside any open reader).
            var distinctChats = candidates.Select(c => c.ChatId).Distinct().ToArray();
            var lastSentByChat = await LoadLastSentAtBatchedAsync(connection, transaction, distinctChats, ct)
                .ConfigureAwait(false);

            var eligibleCandidates = new List<ClaimCandidate>(candidates.Count);
            foreach (var candidate in candidates)
            {
                if (lastSentByChat.TryGetValue(candidate.ChatId, out var lastSent)
                    && DeliverySchedulerPolicy.EarliestPerChatSend(UtcInstant.From(lastSent)).Value > utcNow)
                {
                    continue;
                }

                eligibleCandidates.Add(candidate);
            }

            if (eligibleCandidates.Count == 0)
            {
                return (IReadOnlyList<DeliveryRow>)[];
            }

            // Step 3: Batch-load cached project payloads and skills via IN (...) (outside any open reader).
            var distinctProjectKeys = eligibleCandidates
                .Select(c => (c.SourceWire, c.SiteProjectId))
                .Distinct()
                .ToArray();
            var projectsByKey = await LoadCachedProjectsBatchedAsync(connection, transaction, distinctProjectKeys, ct)
                .ConfigureAwait(false);

            // Step 4: Atomically stamp leases inside the open BEGIN IMMEDIATE transaction (zero open readers).
            var claimed = new List<DeliveryRow>(eligibleCandidates.Count);
            foreach (var candidate in eligibleCandidates)
            {
                if (!projectsByKey.TryGetValue((candidate.SourceWire, candidate.SiteProjectId), out var project))
                {
                    continue;
                }

                using var mark = connection.CreateCommand();
                mark.Transaction = transaction;
                mark.CommandText = """
                    UPDATE telegram_delivery_ledger
                    SET status = 'pending', attempt_count = attempt_count + 1,
                        next_retry_at_utc = $lease
                    WHERE chat_id = $chat AND source_id = $src AND site_project_id = $pid
                      AND status IN ('pending', 'failed_retryable')
                      AND (next_retry_at_utc IS NULL OR next_retry_at_utc <= $now);
                    """;
                mark.Parameters.AddWithValue("$chat", candidate.ChatId);
                mark.Parameters.AddWithValue("$src", candidate.SourceWire);
                mark.Parameters.AddWithValue("$pid", candidate.SiteProjectId);
                mark.Parameters.AddWithValue("$lease", leaseUntil);
                mark.Parameters.AddWithValue("$now", now);
                var rowsAffected = await mark.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                if (rowsAffected != 1)
                {
                    continue;
                }

                // Return post-increment attempt count so MaxAttempts fires accurately.
                claimed.Add(new DeliveryRow(
                    TelegramChatId.From(PlainLong.From(candidate.ChatId)),
                    candidate.SourceId,
                    candidate.SiteProjectId,
                    candidate.AttemptCount + 1,
                    project,
                    candidate.LanguageTag));
            }

            return (IReadOnlyList<DeliveryRow>)claimed;
        }, cancellationToken).ConfigureAwait(false);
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
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    public async Task SaveTokenAsync(string feedName, string token, CancellationToken cancellationToken)
    {
        await WriteBarrier.ExecuteImmediateAsync(async (ctx, ct) =>
        {
            using var command = ctx.Connection.CreateCommand();
            command.Transaction = ctx.Transaction;
            command.CommandText = """
                INSERT INTO telegram_feed_cursors (feed_name, opaque_page_token, last_synced_at_utc)
                VALUES ($name, $token, $now)
                ON CONFLICT(feed_name) DO UPDATE SET
                    opaque_page_token = $token, last_synced_at_utc = $now;
                """;
            command.Parameters.AddWithValue("$name", feedName);
            command.Parameters.AddWithValue("$token", StorageText.Sanitize(token) ?? string.Empty);
            command.Parameters.AddWithValue("$now", CanonicalTimestamp.NowUtcIso(_time));
            return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task ResetTokenAsync(string feedName, CancellationToken cancellationToken)
    {
        await WriteBarrier.ExecuteImmediateAsync(async (ctx, ct) =>
        {
            using var command = ctx.Connection.CreateCommand();
            command.Transaction = ctx.Transaction;
            command.CommandText = "DELETE FROM telegram_feed_cursors WHERE feed_name = $name;";
            command.Parameters.AddWithValue("$name", feedName);
            return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    // ---------------- internals ----------------

    private static async Task<Dictionary<long, DateTimeOffset>> LoadLastSentAtBatchedAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<long> chatIds,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<long, DateTimeOffset>(chatIds.Count);
        for (var offset = 0; offset < chatIds.Count; offset += SqliteInChunkSize)
        {
            var chunkLen = Math.Min(SqliteInChunkSize, chatIds.Count - offset);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            var placeholders = new string[chunkLen];
            for (var i = 0; i < chunkLen; i++)
            {
                var param = $"$c{i}";
                placeholders[i] = param;
                command.Parameters.AddWithValue(param, chatIds[offset + i]);
            }

            command.CommandText = $"""
                SELECT chat_id, MAX(sent_at_utc)
                FROM telegram_delivery_ledger
                WHERE status = 'sent' AND chat_id IN ({string.Join(", ", placeholders)})
                GROUP BY chat_id;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                var raw = reader.GetString(1);
                if (CanonicalTimestamp.TryParseUtc(raw, out var parsed))
                {
                    result[reader.GetInt64(0)] = parsed;
                }
            }
        }

        return result;
    }

    private static async Task<Dictionary<(string SourceWire, string SiteProjectId), CachedProject>> LoadCachedProjectsBatchedAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<(string SourceWire, string SiteProjectId)> keys,
        CancellationToken cancellationToken)
    {
        var keySet = new HashSet<(string SourceWire, string SiteProjectId)>(keys);
        var skillsByKey = new Dictionary<(string SourceWire, string SiteProjectId), List<SkillName>>(keys.Count);
        var rawRows = new List<RawProjectRow>(keys.Count);

        for (var offset = 0; offset < keys.Count; offset += SqliteInChunkSize)
        {
            var chunkLen = Math.Min(SqliteInChunkSize, keys.Count - offset);
            var distinctSources = new List<string>(chunkLen);
            var distinctPids = new List<string>(chunkLen);
            var seenSources = new HashSet<string>(StringComparer.Ordinal);
            var seenPids = new HashSet<string>(StringComparer.Ordinal);

            for (var i = 0; i < chunkLen; i++)
            {
                var (src, pid) = keys[offset + i];
                if (seenSources.Add(src))
                {
                    distinctSources.Add(src);
                }

                if (seenPids.Add(pid))
                {
                    distinctPids.Add(pid);
                }
            }

            // Load skills first into memory and close reader immediately.
            using (var skillCommand = connection.CreateCommand())
            {
                skillCommand.Transaction = transaction;
                var srcParams = AddInParameters(skillCommand, "$ss", distinctSources);
                var pidParams = AddInParameters(skillCommand, "$sp", distinctPids);
                skillCommand.CommandText = $"""
                    SELECT source_id, site_project_id, skill_name
                    FROM telegram_cached_project_skills
                    WHERE source_id IN ({srcParams}) AND site_project_id IN ({pidParams});
                    """;
                await using var skillReader = await skillCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await skillReader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var key = (skillReader.GetString(0), skillReader.GetString(1));
                    if (!keySet.Contains(key))
                    {
                        continue;
                    }

                    var rawSkill = skillReader.GetString(2);
                    if (string.IsNullOrWhiteSpace(rawSkill))
                    {
                        continue;
                    }

                    if (!skillsByKey.TryGetValue(key, out var list))
                    {
                        list = [];
                        skillsByKey[key] = list;
                    }

                    list.Add(SkillName.From(PlainString.From(rawSkill)));
                }
            }

            // Load project rows into memory and close reader immediately.
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                var srcParams = AddInParameters(command, "$ps", distinctSources);
                var pidParams = AddInParameters(command, "$pp", distinctPids);
                command.CommandText = $"""
                    SELECT source_id, site_project_id, title, description, category_slug,
                           budget_text, budget_min, budget_max, currency_iso, proposal_count,
                           duration_text, owner_rating, url, published_at_utc, url_pattern
                    FROM telegram_cached_projects
                    WHERE source_id IN ({srcParams}) AND site_project_id IN ({pidParams});
                    """;
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var key = (reader.GetString(0), reader.GetString(1));
                    if (!keySet.Contains(key))
                    {
                        continue;
                    }

                    rawRows.Add(new RawProjectRow(
                        key.Item1,
                        key.Item2,
                        reader.GetString(2),
                        await ReadStringOrNullAsync(reader, 3, cancellationToken).ConfigureAwait(false),
                        await ReadStringOrNullAsync(reader, 4, cancellationToken).ConfigureAwait(false),
                        await ReadStringOrNullAsync(reader, 5, cancellationToken).ConfigureAwait(false),
                        await ReadStringOrNullAsync(reader, 6, cancellationToken).ConfigureAwait(false),
                        await ReadStringOrNullAsync(reader, 7, cancellationToken).ConfigureAwait(false),
                        await ReadStringOrNullAsync(reader, 8, cancellationToken).ConfigureAwait(false),
                        await ReadInt64OrNullAsync(reader, 9, cancellationToken).ConfigureAwait(false),
                        await ReadStringOrNullAsync(reader, 10, cancellationToken).ConfigureAwait(false),
                        await ReadStringOrNullAsync(reader, 11, cancellationToken).ConfigureAwait(false),
                        reader.GetString(12),
                        await ReadStringOrNullAsync(reader, 13, cancellationToken).ConfigureAwait(false),
                        await ReadStringOrNullAsync(reader, 14, cancellationToken).ConfigureAwait(false)));
                }
            }
        }

        var result = new Dictionary<(string SourceWire, string SiteProjectId), CachedProject>(rawRows.Count);
        foreach (var row in rawRows)
        {
            var project = MaterializeProject(
                row,
                skillsByKey.TryGetValue((row.SourceWire, row.SiteProjectId), out var skills) ? skills : []);
            if (project is not null)
            {
                result[(row.SourceWire, row.SiteProjectId)] = project;
            }
        }

        return result;
    }

    private static CachedProject? MaterializeProject(RawProjectRow row, List<SkillName> skills)
    {
        CanonicalProjectUrlPattern? parsedPatternOrNull =
            CanonicalProjectUrlPattern.TryFrom(PlainString.From(row.StoredPatternWire ?? string.Empty), out var parsedPattern)
                ? parsedPattern
                : null;
        var urlPattern = parsedPatternOrNull ?? CanonicalProjectUrlPattern.Default;

        if (!SourceId.TryFrom(PlainString.From(row.SourceWire), out var sourceId)
            || !long.TryParse(row.SiteProjectId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pidNum)
            || !SiteProjectId.TryFrom(PlainLong.From(pidNum), out var typedProjectId)
            || !CanonicalProjectUrl.TryFrom(PlainString.From(row.UrlWire), urlPattern, out var url)
            || string.IsNullOrWhiteSpace(row.TitleRaw))
        {
            return null;
        }

        CurrencyIso? currencyIso = row.CurrencyRaw is not null
            && CurrencyIso.TryFrom(PlainString.From(row.CurrencyRaw), out var parsedCurrency)
            ? parsedCurrency
            : null;
        ProposalCount? proposalCount = row.ProposalCountRaw is { } pc && pc >= 0 && pc <= int.MaxValue
            ? ProposalCount.From(PlainInt.From((int)pc))
            : null;
        UtcTimestamp? publishedAt = row.PublishedRaw is not null
            && CanonicalTimestamp.TryParseUtc(row.PublishedRaw, out var parsedPublished)
            ? UtcTimestamp.From(UtcInstant.From(parsedPublished))
            : null;

        return new CachedProject(
            sourceId,
            typedProjectId,
            ProjectTitle.From(PlainString.From(row.TitleRaw)),
            row.Description is null ? null : PlainString.From(row.Description),
            row.CategorySlug is null ? null : PlainString.From(row.CategorySlug),
            row.BudgetText is null ? null : PlainString.From(row.BudgetText),
            row.BudgetMin is null ? null : PlainString.From(row.BudgetMin),
            row.BudgetMax is null ? null : PlainString.From(row.BudgetMax),
            currencyIso,
            proposalCount,
            row.DurationText is null ? null : PlainString.From(row.DurationText),
            row.OwnerRating is null ? null : PlainString.From(row.OwnerRating),
            url,
            publishedAt,
            skills,
            parsedPatternOrNull);
    }

    private static string AddInParameters(SqliteCommand command, string prefix, IReadOnlyList<string> values)
    {
        var placeholders = new string[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            var name = $"{prefix}{i}";
            placeholders[i] = name;
            command.Parameters.AddWithValue(name, values[i]);
        }

        return string.Join(", ", placeholders);
    }

    private static async Task<string?> ReadStringOrNullAsync(
        SqliteDataReader reader, int ordinal, CancellationToken cancellationToken) =>
        await reader.IsDBNullAsync(ordinal, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(ordinal);

    private static async Task<long?> ReadInt64OrNullAsync(
        SqliteDataReader reader, int ordinal, CancellationToken cancellationToken) =>
        await reader.IsDBNullAsync(ordinal, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(ordinal);

    private static async Task<IReadOnlyList<SubscriberSnapshot>> ListActiveSubscribersBatchedAsync(
        SqliteConnection connection, CancellationToken cancellationToken)
    {
        var bases = new List<(long ChatId, string DisplayName, string Language, string State, string Step, long RowVersion, string? PendingInput)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT chat_id, display_name, language_tag, state, onboarding_step, row_version, pending_input
                FROM telegram_subscribers
                WHERE state = 'active';
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bases.Add((
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetInt64(5),
                    await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(6)));
            }
        }

        if (bases.Count == 0)
        {
            return [];
        }

        var sourcesByChat = new Dictionary<long, HashSet<SourceId>>(bases.Count);
        var categoriesByChat = new Dictionary<long, HashSet<NonEmptyString>>(bases.Count);

        using (var srcCmd = connection.CreateCommand())
        {
            srcCmd.CommandText = """
                SELECT ss.chat_id, ss.source_id
                FROM telegram_subscriber_sources ss
                JOIN telegram_subscribers s ON s.chat_id = ss.chat_id AND s.state = 'active';
                """;
            await using var reader = await srcCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!SourceId.TryFrom(PlainString.From(reader.GetString(1)), out var sourceId))
                {
                    continue;
                }

                var chatId = reader.GetInt64(0);
                if (!sourcesByChat.TryGetValue(chatId, out var set))
                {
                    set = [];
                    sourcesByChat[chatId] = set;
                }

                set.Add(sourceId);
            }
        }

        using (var catCmd = connection.CreateCommand())
        {
            catCmd.CommandText = """
                SELECT sc.chat_id, sc.category_slug
                FROM telegram_subscriber_categories sc
                JOIN telegram_subscribers s ON s.chat_id = sc.chat_id AND s.state = 'active';
                """;
            await using var reader = await catCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!NonEmptyString.TryFrom(PlainString.From(reader.GetString(1)), out var category))
                {
                    continue;
                }

                var chatId = reader.GetInt64(0);
                if (!categoriesByChat.TryGetValue(chatId, out var set))
                {
                    set = [];
                    categoriesByChat[chatId] = set;
                }

                set.Add(category);
            }
        }

        var result = new List<SubscriberSnapshot>(bases.Count);
        foreach (var row in bases)
        {
            var displayName = NonEmptyString.TryFrom(PlainString.From(row.DisplayName), out var dn)
                ? dn
                : NonEmptyString.From(PlainString.From("user"));
            var rowVersion = PositiveLong.From(PlainLong.From(Math.Max(1L, row.RowVersion)));

            result.Add(new SubscriberSnapshot(
                TelegramChatId.From(PlainLong.From(row.ChatId)),
                displayName,
                SqliteSubscriberRepository.LanguageTagFromStorage(row.Language),
                SubscriberStateCodec.ParseState(row.State),
                SubscriberStateCodec.ParseStep(row.Step),
                sourcesByChat.TryGetValue(row.ChatId, out var sources) ? sources : [],
                categoriesByChat.TryGetValue(row.ChatId, out var categories) ? categories : [],
                SubscriberStateCodec.ParsePendingInput(row.PendingInput),
                rowVersion));
        }

        return result;
    }

    private async Task UpdateLedgerAsync(
        TelegramChatId chatId, SourceId sourceId, string siteProjectId, string sql,
        (string Name, object Value) param1, (string Name, object Value)? param2,
        CancellationToken cancellationToken)
    {
        await WriteBarrier.ExecuteImmediateAsync(async (ctx, ct) =>
        {
            using var command = ctx.Connection.CreateCommand();
            command.Transaction = ctx.Transaction;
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

            return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    private readonly record struct ClaimCandidate(
        long ChatId,
        string SourceWire,
        SourceId SourceId,
        string SiteProjectId,
        int AttemptCount,
        LanguageTag LanguageTag);

    private readonly record struct RawProjectRow(
        string SourceWire,
        string SiteProjectId,
        string TitleRaw,
        string? Description,
        string? CategorySlug,
        string? BudgetText,
        string? BudgetMin,
        string? BudgetMax,
        string? CurrencyRaw,
        long? ProposalCountRaw,
        string? DurationText,
        string? OwnerRating,
        string UrlWire,
        string? PublishedRaw,
        string? StoredPatternWire);
}
