using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Persistence;

/// <summary>
/// Server authority for /ff: evaluates <c>ff_definitions</c> +
/// <c>ff_targeting_rules</c> + <c>ff_rule_capabilities</c> + live
/// <c>ff_overrides</c> into a <see cref="FlagSnapshot"/> for a consumer's
/// <see cref="FlagEvaluationContext"/>, and owns the operator write surface
/// (definition PATCH, scoped overrides) behind optimistic concurrency.
/// Evaluation order per flag: ancestor ceiling → matching override →
/// first matching enabled targeting rule → compiled safe default — mirroring
/// <see cref="RuntimeFeatureFlagEvaluator"/>'s chain minus env/settings sources.
/// </summary>
public sealed class SqliteFeatureFlagRepository(SqliteConnectionFactory connectionFactory, TimeProvider? clock = null)
    : IFeatureFlagSource
{
    /// <summary>Freshness window advertised to consumers on <c>GET /api/v1/flags/evaluate</c>.</summary>
    public const int SnapshotTtlSeconds = 300;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>
    /// Idempotently seeds every definition in <paramref name="catalog"/> into
    /// <c>ff_definitions</c> using <c>INSERT OR IGNORE</c> so operator-mutated
    /// <c>status</c>, <c>safe_default</c>, <c>row_version</c>, and metadata are
    /// never clobbered on restart. Parent rows are ordered before children so
    /// self-referencing foreign keys succeed on a fresh database.
    /// </summary>
    public async Task SeedCatalogAsync(FlagCatalog catalog, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        FlagRuleEngine.ValidateCatalog(catalog);

        var now = CanonicalTimestamp.NowUtcIso(_clock);
        var ordered = OrderDefinitionsParentsFirst(catalog);

        await using var connection = connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        foreach (var definition in ordered)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR IGNORE INTO ff_definitions
                    (flag_key, type, mode, status, parent_key, owner, safe_default,
                     review_by_utc, cleanup_ticket, description, row_version, updated_at_utc)
                VALUES
                    ($key, $type, $mode, $status, $parent, $owner, $safe_default,
                     $review_by, $cleanup, $description, 1, $now);
                """;
            command.Parameters.AddWithValue("$key", definition.Key.ToString());
            command.Parameters.AddWithValue("$type", definition.Type.ToStorageName().Value);
            command.Parameters.AddWithValue("$mode", definition.Mode.ToWire().Value);
            command.Parameters.AddWithValue("$status", definition.Status.ToWire().Value);
            command.Parameters.AddWithValue("$parent", definition.Parent is { } parent ? parent.ToString() : DBNull.Value);
            command.Parameters.AddWithValue("$owner", definition.Owner.Value);
            command.Parameters.AddWithValue("$safe_default", definition.SafeDefault.Value ? 1 : 0);
            command.Parameters.AddWithValue("$review_by", definition.ReviewBy?.Value ?? "2027-06-01");
            command.Parameters.AddWithValue("$cleanup", definition.CleanupTicket?.Value ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("$description", definition.Description?.Value ?? $"Feature flag '{definition.Key}'.");
            command.Parameters.AddWithValue("$now", now);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static List<FeatureFlagDefinition> OrderDefinitionsParentsFirst(FlagCatalog catalog)
    {
        var ordered = new List<FeatureFlagDefinition>(catalog.Definitions.Count);
        var visited = new HashSet<FeatureFlagKey>();

        void Visit(FeatureFlagDefinition definition)
        {
            if (!visited.Add(definition.Key))
            {
                return;
            }

            if (definition.Parent is { } parent && catalog.TryGetDefinition(parent, out var parentDef))
            {
                Visit(parentDef);
            }

            ordered.Add(definition);
        }

        foreach (var definition in catalog.Definitions.Values.OrderBy(d => d.Key.ToString(), StringComparer.Ordinal))
        {
            Visit(definition);
        }

        return ordered;
    }

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "store failure mapped to RemoteFetchFailed")]
    public async ValueTask<Result<FlagSnapshot>> GetSnapshotAsync(
        FlagEvaluationContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = connectionFactory.CreateConnection();
            var store = await LoadStoreAsync(connection, cancellationToken).ConfigureAwait(false);
            var flags = EvaluateAll(store, context);
            var etag = ComputeEtag(store, flags);
            var snapshot = new FlagSnapshot(
                flags,
                PlainString.From($"\"{etag}\""),
                UtcTimestamp.Now(_clock),
                PositiveInt.From(PlainInt.From(SnapshotTtlSeconds)));
            return Result<FlagSnapshot>.Ok(snapshot);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && exception is SqliteException or IOException or InvalidOperationException)
        {
            return Result<FlagSnapshot>.Err(FeatureFlagErrors.RemoteFetchFailed(PlainString.From(exception.Message)));
        }
    }

    /// <summary>
    /// Consumer-delivery snapshot for <c>GET /api/v1/flags/evaluate</c>: the same
    /// evaluation as <see cref="GetSnapshotAsync"/> but with the zero-delivery-leak
    /// filter applied — <c>draft</c> and <c>retired</c> flags (of any type) plus
    /// <c>off</c> release and experiment flags are omitted from BOTH the payload
    /// and the ETag hash so unreleased rollouts never reach consumers.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Handled, Label = "store failure mapped to RemoteFetchFailed")]
    public async ValueTask<Result<FlagSnapshot>> GetConsumerSnapshotAsync(
        FlagEvaluationContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = connectionFactory.CreateConnection();
            var store = await LoadStoreAsync(connection, cancellationToken).ConfigureAwait(false);
            var flags = EvaluateAll(store, context);
            var deliverable = flags
                .Where(pair => IsDeliverable(store.Definitions, pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value);
            var etag = ComputeEtag(store, deliverable);
            var filtered = new FlagSnapshot(
                deliverable,
                PlainString.From($"\"{etag}\""),
                UtcTimestamp.Now(_clock),
                PositiveInt.From(PlainInt.From(SnapshotTtlSeconds)));
            return Result<FlagSnapshot>.Ok(filtered);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && exception is SqliteException or IOException or InvalidOperationException)
        {
            return Result<FlagSnapshot>.Err(FeatureFlagErrors.RemoteFetchFailed(PlainString.From(exception.Message)));
        }
    }

    /// <summary>Whether a flag's name+state may appear in consumer payloads.</summary>
    public static bool IsDeliverable(
        IReadOnlyDictionary<FeatureFlagKey, FeatureFlagDefinition> definitions,
        FeatureFlagKey key)
    {
        if (!definitions.TryGetValue(key, out var definition))
        {
            return false; // unregistered keys never deliver
        }

        if (definition.Status is FlagStatus.Draft or FlagStatus.Retired)
        {
            return false;
        }

        return definition.Type is FlagType.Ops or FlagType.Permission
            || definition.Status is FlagStatus.On or FlagStatus.RollingOut;
    }

    // ---------- Operator read surface (GET /api/v1/admin/flags) ----------

    /// <summary>One <c>ff_definitions</c> row projected for the admin DTO.</summary>
    public sealed record DefinitionRow(
        FeatureFlagKey FlagKey,
        string Type,
        string Mode,
        string Status,
        FeatureFlagKey? ParentKey,
        string Owner,
        bool SafeDefault,
        string ReviewByUtc,
        string? CleanupTicket,
        string Description,
        long RowVersion,
        string UpdatedAtUtc);

    /// <summary>One <c>ff_targeting_rules</c> row plus its capability ids.</summary>
    public sealed record RuleRow(
        string RuleId,
        FeatureFlagKey FlagKey,
        int Priority,
        bool Enabled,
        string? Surface,
        string? Channel,
        string? Environment,
        string? SourceId,
        string? MinAppVersion,
        int RolloutPermille,
        IReadOnlyList<string> Capabilities);

    /// <summary>One <c>ff_overrides</c> row.</summary>
    public sealed record OverrideRow(
        string OverrideId,
        FeatureFlagKey FlagKey,
        string? Surface,
        string? Channel,
        string? Environment,
        string? SourceId,
        bool Enabled,
        string Reason,
        string ActorId,
        string? ExpiresAtUtc,
        string UpdatedAtUtc);

    /// <summary>Loads every definition, rule, and override for the admin list endpoint.</summary>
    public async Task<AdminFlagStore> LoadAdminStoreAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = connectionFactory.CreateConnection();
        var store = await LoadStoreAsync(connection, cancellationToken).ConfigureAwait(false);
        return store;
    }

    /// <summary>ETag for the admin resource: hash over definition row versions, status, metadata, rules, and override ids.</summary>
    public static string AdminEtag(AdminFlagStore store)
    {
        var builder = new StringBuilder();
        foreach (var row in store.DefinitionRows.OrderBy(d => d.FlagKey.ToString(), StringComparer.Ordinal))
        {
            builder.Append(row.FlagKey)
                .Append("=v").Append(row.RowVersion)
                .Append(':').Append(row.Status)
                .Append(':').Append(row.SafeDefault)
                .Append(':').Append(row.CleanupTicket ?? string.Empty)
                .Append(':').Append(row.ParentKey?.ToString() ?? string.Empty)
                .Append(';');
        }

        foreach (var rule in store.Rules.Values.SelectMany(r => r).OrderBy(r => r.RuleId.ToString(), StringComparer.Ordinal))
        {
            builder.Append(rule.RuleId).Append(';');
        }

        foreach (var id in store.Overrides.Select(o => o.OverrideId).OrderBy(s => s, StringComparer.Ordinal))
        {
            builder.Append(id).Append(';');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))
            .ToLowerInvariant();
    }

    /// <summary>
    /// Applies a PATCH to one definition. The current <c>row_version</c> is read
    /// and CAS-updated inside the same transaction, so a concurrent writer always
    /// loses cleanly (<see cref="FlagPatchResult.PreconditionFailed"/>). Returns
    /// <see cref="FlagPatchResult.NotFound"/> when the key is absent.
    /// Nullable fields (<c>cleanup_ticket</c>, <c>parent_key</c>) use explicit
    /// presence flags so callers can clear them to SQL <c>NULL</c>.
    /// </summary>
    public async Task<FlagPatchResult> UpdateDefinitionAsync(
        FeatureFlagKey flagKey,
        string? status,
        bool? safeDefault,
        string? reviewByUtc,
        string? cleanupTicket,
        string? description,
        string actorId,
        CancellationToken cancellationToken = default,
        bool hasCleanupTicket = false,
        bool hasParentKey = false,
        string? parentKey = null)
    {
        var now = CanonicalTimestamp.NowUtcIso(_clock);
        await using var connection = connectionFactory.CreateConnection();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        long rowVersion;
        await using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = "SELECT row_version FROM ff_definitions WHERE flag_key = $key;";
            select.Parameters.AddWithValue("$key", flagKey.ToString());
            var scalar = await select.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (scalar is null)
            {
                return FlagPatchResult.NotFound;
            }

            rowVersion = Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
        }

        await using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE ff_definitions
                SET status           = COALESCE($status, status),
                    safe_default    = COALESCE($safe_default, safe_default),
                    review_by_utc   = COALESCE($review_by, review_by_utc),
                    cleanup_ticket  = CASE WHEN $set_cleanup = 1 THEN $cleanup ELSE cleanup_ticket END,
                    parent_key      = CASE WHEN $set_parent = 1 THEN $parent ELSE parent_key END,
                    description     = COALESCE($description, description),
                    row_version     = row_version + 1,
                    updated_at_utc  = $now
                WHERE flag_key = $key AND row_version = $expected
                """;
            update.Parameters.AddWithValue("$status", (object?)status ?? DBNull.Value);
            update.Parameters.AddWithValue("$safe_default", safeDefault.HasValue ? safeDefault.Value ? 1 : 0 : DBNull.Value);
            update.Parameters.AddWithValue("$review_by", (object?)reviewByUtc ?? DBNull.Value);
            update.Parameters.AddWithValue("$set_cleanup", hasCleanupTicket ? 1 : 0);
            update.Parameters.AddWithValue("$cleanup", (object?)cleanupTicket ?? DBNull.Value);
            update.Parameters.AddWithValue("$set_parent", hasParentKey ? 1 : 0);
            update.Parameters.AddWithValue("$parent", (object?)parentKey ?? DBNull.Value);
            update.Parameters.AddWithValue("$description", (object?)description ?? DBNull.Value);
            update.Parameters.AddWithValue("$now", now);
            update.Parameters.AddWithValue("$key", flagKey.ToString());
            update.Parameters.AddWithValue("$expected", rowVersion);
            var affected = await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (affected == 0)
            {
                return FlagPatchResult.PreconditionFailed;
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return FlagPatchResult.Patched;
    }

    /// <summary>Result of a guarded definition PATCH.</summary>
    public enum FlagPatchResult
    {
        /// <summary>Row updated.</summary>
        Patched,

        /// <summary>No row matched the key + expected row_version.</summary>
        PreconditionFailed,

        /// <summary>Flag key absent from ff_definitions.</summary>
        NotFound,
    }

    /// <summary>Creates or replaces a scoped override; returns the new override id.</summary>
    public async Task<string> UpsertOverrideAsync(
        FeatureFlagKey flagKey,
        string? surface,
        string? channel,
        string? environment,
        string? sourceId,
        bool enabled,
        string reason,
        string actorId,
        string? expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        var now = CanonicalTimestamp.NowUtcIso(_clock);
        var overrideId = $"ovr_{Guid.NewGuid():N}";
        await using var connection = connectionFactory.CreateConnection();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        // ff_overrides has no natural unique key — dedup the scope tuple in code,
        // inside one transaction so delete+insert is atomic.
        command.CommandText = """
            DELETE FROM ff_overrides
            WHERE flag_key = $key AND IFNULL(surface,'') = IFNULL($surface,'')
              AND IFNULL(channel,'') = IFNULL($channel,'')
              AND IFNULL(environment,'') = IFNULL($environment,'')
              AND IFNULL(source_id,'') = IFNULL($source,'');
            INSERT INTO ff_overrides
                (override_id, flag_key, surface, channel, environment, source_id,
                 enabled, reason, actor_id, expires_at_utc, updated_at_utc)
            VALUES ($id, $key, $surface, $channel, $environment, $source, $enabled, $reason, $actor, $expires, $now);
            """;
        command.Parameters.AddWithValue("$id", overrideId);
        command.Parameters.AddWithValue("$key", flagKey.ToString());
        command.Parameters.AddWithValue("$surface", (object?)surface ?? DBNull.Value);
        command.Parameters.AddWithValue("$channel", (object?)channel ?? DBNull.Value);
        command.Parameters.AddWithValue("$environment", (object?)environment ?? DBNull.Value);
        command.Parameters.AddWithValue("$source", (object?)sourceId ?? DBNull.Value);
        command.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
        command.Parameters.AddWithValue("$reason", reason);
        command.Parameters.AddWithValue("$actor", actorId);
        command.Parameters.AddWithValue("$expires", (object?)expiresAtUtc ?? DBNull.Value);
        command.Parameters.AddWithValue("$now", now);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return overrideId;
    }

    /// <summary>Deletes every override row matching the flag + optional scope axes.</summary>
    public async Task<int> ClearOverridesAsync(
        FeatureFlagKey flagKey,
        string? surface,
        string? channel,
        string? environment,
        string? sourceId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = connectionFactory.CreateConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM ff_overrides
            WHERE flag_key = $key
              AND ($surface IS NULL OR surface IS $surface)
              AND ($channel IS NULL OR channel IS $channel)
              AND ($environment IS NULL OR environment IS $environment)
              AND ($source IS NULL OR source_id IS $source)
            """;
        command.Parameters.AddWithValue("$key", flagKey.ToString());
        command.Parameters.AddWithValue("$surface", (object?)surface ?? DBNull.Value);
        command.Parameters.AddWithValue("$channel", (object?)channel ?? DBNull.Value);
        command.Parameters.AddWithValue("$environment", (object?)environment ?? DBNull.Value);
        command.Parameters.AddWithValue("$source", (object?)sourceId ?? DBNull.Value);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // ---------- Evaluation ----------

    /// <summary>Everything the evaluator needs, loaded in three round-trips.</summary>
    public sealed class AdminFlagStore
    {
        public required Dictionary<FeatureFlagKey, FeatureFlagDefinition> Definitions { get; init; }
        public required Dictionary<FeatureFlagKey, List<FlagTargetingRule>> Rules { get; init; }
        public required List<OverrideRow> Overrides { get; init; }
        public required List<DefinitionRow> DefinitionRows { get; init; }
        public required List<RuleRow> RuleRows { get; init; }
    }

    private static async Task<AdminFlagStore> LoadStoreAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var definitions = new Dictionary<FeatureFlagKey, FeatureFlagDefinition>();
        var definitionRows = new List<DefinitionRow>();
        var rules = new Dictionary<FeatureFlagKey, List<FlagTargetingRule>>();
        var ruleRows = new List<RuleRow>();
        var overrides = new List<OverrideRow>();

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT flag_key, type, mode, status, parent_key, owner, safe_default,
                       review_by_utc, cleanup_ticket, description, row_version, updated_at_utc
                FROM ff_definitions ORDER BY flag_key;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var key = ReadFlagKey(reader, 0);
                var parentKey = await reader.IsDBNullAsync(4, cancellationToken) ? (FeatureFlagKey?)null : ReadFlagKey(reader, 4);
                var definition = new FeatureFlagDefinition(
                    key,
                    FlagTypeExtensions.ParseOrDefault(PlainString.From(reader.GetString(1))),
                    FlagModeExtensions.ParseOrDefault(PlainString.From(reader.GetString(2))),
                    FlagStatusExtensions.ParseOrDefault(PlainString.From(reader.GetString(3))),
                    parentKey,
                    NonEmptyString.From(PlainString.From(reader.GetString(5))),
                    PlainBool.From(reader.GetInt32(6) != 0),
                    PlainString.From(reader.GetString(7)),
                    await reader.IsDBNullAsync(8, cancellationToken) ? null : NonEmptyString.From(PlainString.From(reader.GetString(8))),
                    NonEmptyString.From(PlainString.From(reader.GetString(9))));
                definitions[key] = definition;
                definitionRows.Add(new DefinitionRow(
                    key,
                    reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    parentKey, reader.GetString(5), reader.GetInt32(6) != 0,
                    reader.GetString(7),
                    await reader.IsDBNullAsync(8, cancellationToken) ? null : reader.GetString(8),
                    reader.GetString(9), reader.GetInt64(10), reader.GetString(11)));
            }
        }

        var capabilitiesByRule = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT rule_id, capability_id FROM ff_rule_capabilities ORDER BY rule_id, capability_id;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var ruleId = reader.GetString(0);
                if (!capabilitiesByRule.TryGetValue(ruleId, out var list))
                {
                    list = [];
                    capabilitiesByRule[ruleId] = list;
                }

                list.Add(reader.GetString(1));
            }
        }

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT rule_id, flag_key, priority, enabled, surface, channel, environment,
                       source_id, min_app_version, rollout_permille
                FROM ff_targeting_rules ORDER BY flag_key, priority;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var flagKey = ReadFlagKey(reader, 1);
                var ruleIdText = reader.GetString(0);
                var rule = new FlagTargetingRule(
                    FlagRuleId.From(PlainString.From(ruleIdText)),
                    flagKey,
                    NonNegativeInt.From(PlainInt.From(reader.GetInt32(2))),
                    PlainBool.From(reader.GetInt32(3) != 0),
                    await ReadSurfaceAsync(reader, 4, cancellationToken),
                    await ReadChannelAsync(reader, 5, cancellationToken),
                    await ReadEnvironmentAsync(reader, 6, cancellationToken),
                    await ReadSourceAsync(reader, 7, cancellationToken),
                    await reader.IsDBNullAsync(8, cancellationToken) ? null : PlainString.From(reader.GetString(8)),
                    NonNegativeInt.From(PlainInt.From(reader.GetInt32(9))),
                    capabilitiesByRule.TryGetValue(ruleIdText, out var caps) && caps.Count > 0
                        ? caps.Select(c => CapabilityId.From(PlainString.From(c))).ToArray()
                        : null);
                if (!rules.TryGetValue(flagKey, out var list))
                {
                    list = [];
                    rules[flagKey] = list;
                }

                list.Add(rule);
                ruleRows.Add(new RuleRow(
                    ruleIdText, flagKey, reader.GetInt32(2), reader.GetInt32(3) != 0,
                    await reader.IsDBNullAsync(4, cancellationToken) ? null : reader.GetString(4),
                    await reader.IsDBNullAsync(5, cancellationToken) ? null : reader.GetString(5),
                    await reader.IsDBNullAsync(6, cancellationToken) ? null : reader.GetString(6),
                    await reader.IsDBNullAsync(7, cancellationToken) ? null : reader.GetString(7),
                    await reader.IsDBNullAsync(8, cancellationToken) ? null : reader.GetString(8),
                    reader.GetInt32(9),
                    capabilitiesByRule.TryGetValue(ruleIdText, out var rowCaps) ? rowCaps : []));
            }
        }

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT override_id, flag_key, surface, channel, environment, source_id,
                       enabled, reason, actor_id, expires_at_utc, updated_at_utc
                FROM ff_overrides ORDER BY flag_key, updated_at_utc DESC;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                overrides.Add(new OverrideRow(
                    reader.GetString(0),
                    ReadFlagKey(reader, 1),
                    await reader.IsDBNullAsync(2, cancellationToken) ? null : reader.GetString(2),
                    await reader.IsDBNullAsync(3, cancellationToken) ? null : reader.GetString(3),
                    await reader.IsDBNullAsync(4, cancellationToken) ? null : reader.GetString(4),
                    await reader.IsDBNullAsync(5, cancellationToken) ? null : reader.GetString(5),
                    reader.GetInt32(6) != 0,
                    reader.GetString(7),
                    reader.GetString(8),
                    await reader.IsDBNullAsync(9, cancellationToken) ? null : reader.GetString(9),
                    reader.GetString(10)));
            }
        }

        return new AdminFlagStore
        {
            Definitions = definitions,
            Rules = rules,
            Overrides = overrides,
            DefinitionRows = definitionRows,
            RuleRows = ruleRows,
        };
    }

    private Dictionary<FeatureFlagKey, PlainBool> EvaluateAll(AdminFlagStore store, FlagEvaluationContext context)
    {
        var now = _clock.GetUtcNow();
        var activeOverrides = store.Overrides
            .Where(o => !IsExpired(o, now) && OverrideMatches(o, context))
            .GroupBy(o => o.FlagKey)
            .ToDictionary(g => g.Key, g => g.First()); // rows arrive updated_at_utc DESC
        var memo = new Dictionary<FeatureFlagKey, PlainBool>();
        var result = new Dictionary<FeatureFlagKey, PlainBool>();

        foreach (var key in store.Definitions.Keys)
        {
            result[key] = EvaluateEffective(key, store, activeOverrides, context, memo, depth: 0);
        }

        return result;
    }

    private PlainBool EvaluateEffective(
        FeatureFlagKey key,
        AdminFlagStore store,
        IReadOnlyDictionary<FeatureFlagKey, OverrideRow> overrides,
        FlagEvaluationContext context,
        Dictionary<FeatureFlagKey, PlainBool> memo,
        int depth)
    {
        if (memo.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (depth > store.Definitions.Count)
        {
            return PlainBool.False; // cycle defense; ValidateCatalog rejects these upstream
        }

        if (!store.Definitions.TryGetValue(key, out var definition))
        {
            return PlainBool.False;
        }

        // Ancestor ceiling: a disabled/missing parent forces the child off.
        if (definition.Parent is { } parent
            && !EvaluateEffective(LegacyAliases.CanonicalFor(parent), store, overrides, context, memo, depth + 1).Value)
        {
            memo[key] = PlainBool.False;
            return PlainBool.False;
        }

        PlainBool value;
        if (overrides.TryGetValue(key, out var over))
        {
            value = PlainBool.From(over.Enabled);
        }
        else if (definition.Status is FlagStatus.Draft or FlagStatus.Off or FlagStatus.Retired)
        {
            value = PlainBool.False;
        }
        else
        {
            var rules = store.Rules.TryGetValue(key, out var list) ? list : [];
            value = FlagRuleEngine.EvaluateRules(definition, rules, context).Value;
        }

        memo[key] = value;
        return value;
    }

    private static bool OverrideMatches(OverrideRow over, FlagEvaluationContext context) =>
        (over.Surface is null || string.Equals(context.Surface.ToString(), over.Surface, StringComparison.Ordinal))
        && (over.Channel is null || string.Equals(context.Channel.ToWire().Value, over.Channel, StringComparison.Ordinal))
        && (over.Environment is null || string.Equals(EnvironmentStorageName(context.Environment), over.Environment, StringComparison.Ordinal))
        && (over.SourceId is null || (context.Source is { } s && string.Equals(s.ToString(), over.SourceId, StringComparison.Ordinal)));

    private static bool IsExpired(OverrideRow over, DateTimeOffset now) =>
        over.ExpiresAtUtc is { } expires
        && CanonicalTimestamp.TryParseUtc(expires, out var parsed)
        && parsed <= now;

    private static string EnvironmentStorageName(EnvironmentMode mode) => mode switch
    {
        EnvironmentMode.Development => "development",
        EnvironmentMode.Test => "test",
        EnvironmentMode.Staging => "staging",
        EnvironmentMode.Production => "production",
        _ => "production",
    };

    private static async ValueTask<FeatureSurface?> ReadSurfaceAsync(
        SqliteDataReader reader, int ordinal, CancellationToken cancellationToken) =>
        await reader.IsDBNullAsync(ordinal, cancellationToken)
            ? null
            : EnumPrimitives.TryParse(PlainString.From(reader.GetString(ordinal)), out FeatureSurface s)
                && Enum.IsDefined(s) ? s : null;

    private static async ValueTask<ReleaseChannel?> ReadChannelAsync(
        SqliteDataReader reader, int ordinal, CancellationToken cancellationToken) =>
        await reader.IsDBNullAsync(ordinal, cancellationToken)
            ? null
            : ReleaseChannelExtensions.TryParse(PlainString.From(reader.GetString(ordinal)), out var c) ? c : null;

    private static async ValueTask<EnvironmentMode?> ReadEnvironmentAsync(
        SqliteDataReader reader, int ordinal, CancellationToken cancellationToken) =>
        await reader.IsDBNullAsync(ordinal, cancellationToken)
            ? null
            : reader.GetString(ordinal) switch
            {
                "development" => EnvironmentMode.Development,
                "test" => EnvironmentMode.Test,
                "staging" => EnvironmentMode.Staging,
                "production" => EnvironmentMode.Production,
                _ => (EnvironmentMode?)null,
            };

    private static async ValueTask<SourceId?> ReadSourceAsync(
        SqliteDataReader reader, int ordinal, CancellationToken cancellationToken) =>
        await reader.IsDBNullAsync(ordinal, cancellationToken)
            ? null
            : SourceId.TryFrom(PlainString.From(reader.GetString(ordinal)), out var id) ? id : null;

    private static FeatureFlagKey ReadFlagKey(SqliteDataReader reader, int ordinal) =>
        FeatureFlagKey.From(PlainString.From(reader.GetString(ordinal)));

    private static string ComputeEtag(AdminFlagStore store, IReadOnlyDictionary<FeatureFlagKey, PlainBool> flags)
    {
        var builder = new StringBuilder();
        foreach (var pair in flags.OrderBy(p => p.Key.ToString(), StringComparer.Ordinal))
        {
            builder.Append(pair.Key).Append('=').Append(pair.Value.Value).Append(';');
        }

        foreach (var id in store.Overrides.Select(o => o.OverrideId).OrderBy(s => s, StringComparer.Ordinal))
        {
            builder.Append(id).Append(';');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))
            .ToLowerInvariant();
    }
}
