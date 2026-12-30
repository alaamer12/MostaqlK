using System.Globalization;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Access;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Configuration;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Persistence;

/// <summary>
/// Commercial authority for the access vessel (ADR-0021): materializes
/// <see cref="EntitlementSnapshot"/>/<see cref="QuotaSnapshot"/> from the
/// normalized entitlement schema for <see cref="IEntitlementSnapshotSource"/>/
/// <see cref="IQuotaSnapshotSource"/>, answers <see cref="IEntitlementPolicy"/>
/// lookups for the Tier-50 soul, and owns the operator write surface
/// (plans, subscriptions, upgrade intents) behind optimistic concurrency.
/// Subjects without an active subscription resolve to the seeded
/// <c>free</c> plan — the commercial default, never an error.
/// </summary>
public sealed class SqliteEntitlementRepository(
    SqliteConnectionFactory connectionFactory,
    IAuthorityBus? authorityBus = null,
    TimeProvider? clock = null)
    : IEntitlementSnapshotSource, IQuotaSnapshotSource, IEntitlementPolicy
{
    /// <summary>Plan id applied to subjects with no active subscription.</summary>
    public const string FreePlanId = "free";

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    // ---------- Snapshot sources (sync contract; vessel consumes materialized data only) ----------

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "store failure mapped to SnapshotUnavailable")]
    public Result<EntitlementSnapshot> GetSnapshot(BucketSubjectKey subject)
    {
        try
        {
            using var connection = connectionFactory.CreateConnection();
            var planId = ResolvePlanId(connection, subject.ToString());
            var grants = LoadFeatureGrants(connection, planId);
            var (globalBounds, scopedBounds) = LoadConfigBounds(connection, planId);
            return Result<EntitlementSnapshot>.Ok(new EntitlementSnapshot(
                subject,
                PlanTierId.From(PlainString.From(planId)),
                grants,
                globalBounds,
                UtcTimestamp.Now(_clock),
                scopedBounds));
        }
        catch (Exception exception) when (exception is not OperationCanceledException && exception is SqliteException or InvalidOperationException)
        {
            return Result<EntitlementSnapshot>.Err(AccessErrors.SnapshotUnavailable(exception));
        }
    }

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "store failure or invalid window mapped to error result")]
    public Result<QuotaSnapshot> GetQuotaSnapshot(BucketSubjectKey subject)
    {
        try
        {
            using var connection = connectionFactory.CreateConnection();
            var planId = ResolvePlanId(connection, subject.ToString());
            var now = _clock.GetUtcNow();
            var (usage, limits, windowStart, resetAt) = SqliteEntitlementRepository.LoadQuota(connection, subject.ToString(), planId, now);
            if (windowStart >= resetAt)
            {
                return Result<QuotaSnapshot>.Err(AccessErrors.QuotaWindowInvalid());
            }

            return Result<QuotaSnapshot>.Ok(new QuotaSnapshot(
                subject,
                UtcTimestamp.From(UtcInstant.From(windowStart)),
                UtcTimestamp.From(UtcInstant.From(resetAt)),
                usage,
                limits));
        }
        catch (Exception exception) when (exception is not OperationCanceledException && exception is SqliteException or InvalidOperationException)
        {
            return Result<QuotaSnapshot>.Err(AccessErrors.SnapshotUnavailable(exception));
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Store failures propagate — returning <see langword="null"/> on error
    /// would silently ungate every commercial feature (fail-open). The vessel
    /// caller treats a thrown policy lookup as an evaluation defect.
    /// </remarks>
    public EntitlementRequirement? RequirementFor(FeatureId feature)
    {
        using var connection = connectionFactory.CreateConnection();
        connection.Open();
        // The requirement is anchored on the LOWEST-RANK active plan that grants
        // the feature — that is the upgrade target. Its row also carries the
        // presentation mode + CTA key the gate renders with.
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT p.plan_id, e.presentation_mode, e.upgrade_action_key, e.upgrade_message
            FROM plan_feature_entitlements e
            JOIN billing_plans p ON p.plan_id = e.plan_id
            WHERE e.feature_id = $feature AND e.is_included = 1 AND p.is_active = 1
            ORDER BY p.rank ASC
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$feature", feature.ToString());
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var planId = reader.GetString(0);
        var presentation = ParsePresentation(reader.GetString(1));
        var actionKey = reader.IsDBNull(2) ? (UpgradeActionKey?)null : UpgradeActionKey.From(PlainString.From(reader.GetString(2)));
        var message = !reader.IsDBNull(3) && NonEmptyString.TryFrom(PlainString.From(reader.GetString(3)), out var parsedMessage)
            ? parsedMessage
            : (NonEmptyString?)null;
        return new EntitlementRequirement(
            PlanTierId.From(PlainString.From(planId)),
            presentation,
            actionKey ?? UpgradeActionKey.From(PlainString.From("upgrade_plan")),
            message);
    }

    // Explicit: IEntitlementSnapshotSource.GetSnapshot and
    // IQuotaSnapshotSource.GetSnapshot share a signature — C# cannot overload
    // on return type, so the quota leg is explicit + a named public method.
    Result<QuotaSnapshot> IQuotaSnapshotSource.GetSnapshot(BucketSubjectKey subject) =>
        GetQuotaSnapshot(subject);

    // ---------- Admin read surface ----------

    /// <summary>One billing plan row for the admin registry.</summary>
    public sealed record PlanRow(
        string PlanId,
        string DisplayName,
        int Rank,
        bool IsActive,
        long RowVersion,
        string UpdatedAtUtc);

    /// <summary>One plan×feature entitlement row.</summary>
    public sealed record FeatureEntitlementRow(
        string FeatureId,
        bool IsIncluded,
        string PresentationMode,
        string? UpgradeActionKey,
        string? UpgradeMessage);

    /// <summary>One plan quota-limit row.</summary>
    public sealed record QuotaLimitRow(
        string MetricId,
        int MaxLimit,
        string WindowKind,
        string? UpgradeActionKey);

    /// <summary>One plan config-bound row.</summary>
    public sealed record PlanBoundRow(
        long BoundId,
        string SettingKey,
        string? Surface,
        string? SourceId,
        int? MinValue,
        int? MaxValue,
        string? UpgradeActionKey,
        string? UpgradeMessage);

    /// <summary>Aggregated plan detail for the admin editor.</summary>
    public sealed record PlanDetail(
        PlanRow Plan,
        IReadOnlyList<FeatureEntitlementRow> Entitlements,
        IReadOnlyList<QuotaLimitRow> QuotaLimits,
        IReadOnlyList<PlanBoundRow> Bounds);

    /// <summary>One subject subscription row.</summary>
    public sealed record SubscriptionRow(
        string SubjectId,
        string PlanId,
        string Status,
        string? ExpiresAtUtc,
        string? ExternalProvider,
        string? ExternalRef,
        long RowVersion,
        string UpdatedAtUtc);

    /// <summary>One upgrade-callback intent row.</summary>
    public sealed record UpgradeIntentRow(
        string IntentId,
        string SubjectId,
        string FeatureId,
        string? RequiredPlanId,
        string ActionKey,
        string Surface,
        string DecidingSoul,
        string CreatedAtUtc);

    /// <summary>Outcome of a row_version-guarded write.</summary>
    public enum WriteResult
    {
        /// <summary>Write committed.</summary>
        Ok,
        /// <summary>No row matched the key.</summary>
        NotFound,
        /// <summary>row_version mismatch — caller must re-read and retry.</summary>
        PreconditionFailed,
    }

    /// <summary>Lists every billing plan ordered by rank.</summary>
    public async Task<IReadOnlyList<PlanRow>> ListPlansAsync(CancellationToken cancellationToken = default)
    {
        var rows = new List<PlanRow>();
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT plan_id, display_name, rank, is_active, row_version, updated_at_utc
            FROM billing_plans ORDER BY rank ASC;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(ReadPlan(reader));
        }

        return rows;
    }

    /// <summary>Loads one plan with its entitlement/quota/bounds children.</summary>
    public async Task<PlanDetail?> GetPlanAsync(string planId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        PlanRow? plan = null;
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT plan_id, display_name, rank, is_active, row_version, updated_at_utc
                FROM billing_plans WHERE plan_id = $id;
                """;
            command.Parameters.AddWithValue("$id", planId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                plan = ReadPlan(reader);
            }
        }

        if (plan is null)
        {
            return null;
        }

        return new PlanDetail(
            plan,
            await ReadEntitlementsAsync(connection, planId, cancellationToken).ConfigureAwait(false),
            await ReadQuotaLimitsAsync(connection, planId, cancellationToken).ConfigureAwait(false),
            await ReadBoundsAsync(connection, planId, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Creates or updates a plan's scalar fields. <paramref name="expectedRowVersion"/>
    /// null = insert-or-unconditional-update; non-null = optimistic concurrency.
    /// </summary>
    public async Task<WriteResult> UpsertPlanAsync(
        string planId,
        string displayName,
        int rank,
        bool isActive,
        long? expectedRowVersion,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        var now = CanonicalNow();
        if (expectedRowVersion is null)
        {
            command.CommandText = """
                INSERT INTO billing_plans (plan_id, display_name, rank, is_active, row_version, updated_at_utc)
                VALUES ($id, $name, $rank, $active, 1, $now)
                ON CONFLICT(plan_id) DO UPDATE SET
                    display_name = excluded.display_name,
                    rank = excluded.rank,
                    is_active = excluded.is_active,
                    row_version = billing_plans.row_version + 1,
                    updated_at_utc = excluded.updated_at_utc;
                """;
        }
        else
        {
            command.CommandText = """
                UPDATE billing_plans SET
                    display_name = $name,
                    rank = $rank,
                    is_active = $active,
                    row_version = row_version + 1,
                    updated_at_utc = $now
                WHERE plan_id = $id AND row_version = $expected;
                """;
            command.Parameters.AddWithValue("$expected", expectedRowVersion.Value);
        }

        command.Parameters.AddWithValue("$id", planId);
        command.Parameters.AddWithValue("$name", displayName);
        command.Parameters.AddWithValue("$rank", rank);
        command.Parameters.AddWithValue("$active", isActive ? 1 : 0);
        command.Parameters.AddWithValue("$now", now);
        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return expectedRowVersion is null || affected > 0 ? WriteResult.Ok : WriteResult.PreconditionFailed;
    }

    /// <summary>Upserts one feature-entitlement row for a plan.</summary>
    public async Task<WriteResult> UpsertFeatureEntitlementAsync(
        string planId,
        string featureId,
        bool isIncluded,
        string presentationMode,
        string? upgradeActionKey,
        string? upgradeMessage,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO plan_feature_entitlements
                (plan_id, feature_id, is_included, presentation_mode, upgrade_action_key, upgrade_message)
            VALUES ($plan, $feature, $included, $mode, $action, $message)
            ON CONFLICT(plan_id, feature_id) DO UPDATE SET
                is_included = excluded.is_included,
                presentation_mode = excluded.presentation_mode,
                upgrade_action_key = excluded.upgrade_action_key,
                upgrade_message = excluded.upgrade_message;
            """;
        command.Parameters.AddWithValue("$plan", planId);
        command.Parameters.AddWithValue("$feature", featureId);
        command.Parameters.AddWithValue("$included", isIncluded ? 1 : 0);
        command.Parameters.AddWithValue("$mode", presentationMode);
        command.Parameters.AddWithValue("$action", (object?)upgradeActionKey ?? DBNull.Value);
        command.Parameters.AddWithValue("$message", (object?)upgradeMessage ?? DBNull.Value);
        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affected > 0 ? WriteResult.Ok : WriteResult.NotFound;
    }

    /// <summary>Deletes one feature-entitlement row; the feature becomes ungated-plan-wise absent.</summary>
    public async Task<bool> DeleteFeatureEntitlementAsync(
        string planId, string featureId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM plan_feature_entitlements WHERE plan_id = $plan AND feature_id = $feature;";
        command.Parameters.AddWithValue("$plan", planId);
        command.Parameters.AddWithValue("$feature", featureId);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    /// <summary>Upserts one quota-limit row for a plan.</summary>
    public async Task<WriteResult> UpsertQuotaLimitAsync(
        string planId,
        string metricId,
        int maxLimit,
        string windowKind,
        string? upgradeActionKey,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO plan_quota_limits (plan_id, metric_id, max_limit, window_kind, upgrade_action_key)
            VALUES ($plan, $metric, $max, $window, $action)
            ON CONFLICT(plan_id, metric_id) DO UPDATE SET
                max_limit = excluded.max_limit,
                window_kind = excluded.window_kind,
                upgrade_action_key = excluded.upgrade_action_key;
            """;
        command.Parameters.AddWithValue("$plan", planId);
        command.Parameters.AddWithValue("$metric", metricId);
        command.Parameters.AddWithValue("$max", maxLimit);
        command.Parameters.AddWithValue("$window", windowKind);
        command.Parameters.AddWithValue("$action", (object?)upgradeActionKey ?? DBNull.Value);
        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affected > 0 ? WriteResult.Ok : WriteResult.NotFound;
    }

    /// <summary>Upserts one plan config-bound row (NULL surface/source = plan-global).</summary>
    public async Task<WriteResult> UpsertPlanBoundAsync(
        string planId,
        string settingKey,
        string? surface,
        string? sourceId,
        int? minValue,
        int? maxValue,
        string? upgradeActionKey,
        string? upgradeMessage,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        // SQLite upsert cannot target the COALESCE expression index, so this is
        // update-then-insert on the same scope predicate (admin is single-writer).
        await using (var update = connection.CreateCommand())
        {
            update.CommandText = """
                UPDATE plan_config_bounds SET
                    min_value = $min,
                    max_value = $max,
                    upgrade_action_key = $action,
                    upgrade_message = $message
                WHERE plan_id = $plan AND setting_key = $key
                  AND IFNULL(surface, '') = IFNULL($surface, '')
                  AND IFNULL(source_id, '') = IFNULL($source, '');
                """;
            AddBoundParameters(update, planId, settingKey, surface, sourceId, minValue, maxValue, upgradeActionKey, upgradeMessage);
            if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0)
            {
                return WriteResult.Ok;
            }
        }

        await using var insert = connection.CreateCommand();
        insert.CommandText = """
            INSERT INTO plan_config_bounds
                (plan_id, setting_key, surface, source_id, min_value, max_value, upgrade_action_key, upgrade_message)
            VALUES ($plan, $key, $surface, $source, $min, $max, $action, $message);
            """;
        AddBoundParameters(insert, planId, settingKey, surface, sourceId, minValue, maxValue, upgradeActionKey, upgradeMessage);
        var inserted = await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return inserted > 0 ? WriteResult.Ok : WriteResult.NotFound;
    }

    private static void AddBoundParameters(
        SqliteCommand command, string planId, string settingKey, string? surface, string? sourceId,
        int? minValue, int? maxValue, string? upgradeActionKey, string? upgradeMessage)
    {
        command.Parameters.AddWithValue("$plan", planId);
        command.Parameters.AddWithValue("$key", settingKey);
        command.Parameters.AddWithValue("$surface", (object?)surface ?? DBNull.Value);
        command.Parameters.AddWithValue("$source", (object?)sourceId ?? DBNull.Value);
        command.Parameters.AddWithValue("$min", (object?)minValue ?? DBNull.Value);
        command.Parameters.AddWithValue("$max", (object?)maxValue ?? DBNull.Value);
        command.Parameters.AddWithValue("$action", (object?)upgradeActionKey ?? DBNull.Value);
        command.Parameters.AddWithValue("$message", (object?)upgradeMessage ?? DBNull.Value);
    }

    /// <summary>Deletes one plan quota-limit row.</summary>
    public async Task<bool> DeleteQuotaLimitAsync(string planId, string metricId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM plan_quota_limits WHERE plan_id = $plan AND metric_id = $metric;";
        command.Parameters.AddWithValue("$plan", planId);
        command.Parameters.AddWithValue("$metric", metricId);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    /// <summary>Deletes one plan config-bound row scoped to <paramref name="planId"/>.</summary>
    public async Task<bool> DeletePlanBoundAsync(string planId, long boundId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM plan_config_bounds WHERE plan_id = $plan AND bound_id = $id;";
        command.Parameters.AddWithValue("$plan", planId);
        command.Parameters.AddWithValue("$id", boundId);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    /// <summary>Reads one subject's subscription (null when none recorded).</summary>
    public async Task<SubscriptionRow?> GetSubscriptionAsync(string subjectId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT subject_id, plan_id, status, expires_at_utc, external_provider, external_ref,
                   row_version, updated_at_utc
            FROM subject_subscriptions WHERE subject_id = $id;
            """;
        command.Parameters.AddWithValue("$id", subjectId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadSubscription(reader) : null;
    }

    /// <summary>
    /// Creates or updates a subject's subscription. Publishes
    /// <see cref="SubjectSubscriptionChanged"/> on the authority bus so snapshot
    /// caches invalidate. <paramref name="expectedRowVersion"/> null = upsert;
    /// non-null = optimistic concurrency against the existing row.
    /// </summary>
    public async Task<WriteResult> UpsertSubscriptionAsync(
        string subjectId,
        string planId,
        string status,
        string? expiresAtUtc,
        string? externalProvider,
        string? externalRef,
        long? expectedRowVersion,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        var now = CanonicalNow();
        if (expectedRowVersion is null)
        {
            command.CommandText = """
                INSERT INTO subject_subscriptions
                    (subject_id, plan_id, status, expires_at_utc, external_provider, external_ref, row_version, updated_at_utc)
                VALUES ($id, $plan, $status, $expires, $provider, $ref, 1, $now)
                ON CONFLICT(subject_id) DO UPDATE SET
                    plan_id = excluded.plan_id,
                    status = excluded.status,
                    expires_at_utc = excluded.expires_at_utc,
                    external_provider = excluded.external_provider,
                    external_ref = excluded.external_ref,
                    row_version = subject_subscriptions.row_version + 1,
                    updated_at_utc = excluded.updated_at_utc;
                """;
        }
        else
        {
            command.CommandText = """
                UPDATE subject_subscriptions SET
                    plan_id = $plan,
                    status = $status,
                    expires_at_utc = $expires,
                    external_provider = $provider,
                    external_ref = $ref,
                    row_version = row_version + 1,
                    updated_at_utc = $now
                WHERE subject_id = $id AND row_version = $expected;
                """;
            command.Parameters.AddWithValue("$expected", expectedRowVersion.Value);
        }

        command.Parameters.AddWithValue("$id", subjectId);
        command.Parameters.AddWithValue("$plan", planId);
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$expires", (object?)expiresAtUtc ?? DBNull.Value);
        command.Parameters.AddWithValue("$provider", (object?)externalProvider ?? DBNull.Value);
        command.Parameters.AddWithValue("$ref", (object?)externalRef ?? DBNull.Value);
        command.Parameters.AddWithValue("$now", now);
        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (expectedRowVersion is not null && affected == 0)
        {
            return WriteResult.PreconditionFailed;
        }

        if (BucketSubjectKey.TryFrom(PlainString.From(subjectId), out var subject)
            && PlanTierId.TryFrom(PlainString.From(planId), out var plan))
        {
            authorityBus?.Publish(new SubjectSubscriptionChanged(
                subject, plan, NonEmptyString.From(PlainString.From(status))));
        }

        return WriteResult.Ok;
    }

    /// <summary>Records an upgrade-callback intent (idempotent on <paramref name="intentId"/>).</summary>
    public async Task<bool> RecordUpgradeIntentAsync(
        string intentId,
        string subjectId,
        string featureId,
        string? requiredPlanId,
        string actionKey,
        string surface,
        string decidingSoul,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO upgrade_callback_intents
                (intent_id, subject_id, feature_id, required_plan_id, action_key, surface, deciding_soul, created_at_utc)
            VALUES ($id, $subject, $feature, $plan, $action, $surface, $soul, $now);
            """;
        command.Parameters.AddWithValue("$id", intentId);
        command.Parameters.AddWithValue("$subject", subjectId);
        command.Parameters.AddWithValue("$feature", featureId);
        command.Parameters.AddWithValue("$plan", (object?)requiredPlanId ?? DBNull.Value);
        command.Parameters.AddWithValue("$action", actionKey);
        command.Parameters.AddWithValue("$surface", surface);
        command.Parameters.AddWithValue("$soul", decidingSoul);
        command.Parameters.AddWithValue("$now", CanonicalNow());
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    /// <summary>Lists upgrade intents, optionally filtered to one subject.</summary>
    public async Task<IReadOnlyList<UpgradeIntentRow>> ListUpgradeIntentsAsync(
        string? subjectId, int limit, CancellationToken cancellationToken = default)
    {
        var rows = new List<UpgradeIntentRow>();
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = subjectId is null
            ? "SELECT intent_id, subject_id, feature_id, required_plan_id, action_key, surface, deciding_soul, created_at_utc FROM upgrade_callback_intents ORDER BY created_at_utc DESC LIMIT $limit;"
            : "SELECT intent_id, subject_id, feature_id, required_plan_id, action_key, surface, deciding_soul, created_at_utc FROM upgrade_callback_intents WHERE subject_id = $subject ORDER BY created_at_utc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", limit);
        if (subjectId is not null)
        {
            command.Parameters.AddWithValue("$subject", subjectId);
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new UpgradeIntentRow(
                reader.GetString(0), reader.GetString(1), reader.GetString(2),
                await reader.IsDBNullAsync(3, cancellationToken) ? null : reader.GetString(3),
                reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetString(7)));
        }

        return rows;
    }

    // ---------- internals ----------

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private string CanonicalNow() =>
        UtcInstant.Now(_clock).ToIsoString();

    private static PlanRow ReadPlan(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetInt32(2),
        reader.GetInt32(3) != 0, reader.GetInt64(4), reader.GetString(5));

    private static SubscriptionRow ReadSubscription(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.IsDBNull(5) ? null : reader.GetString(5),
        reader.GetInt64(6), reader.GetString(7));

    /// <summary>Resolves the effective plan: active non-expired subscription, else <c>free</c>.</summary>
    private string ResolvePlanId(SqliteConnection connection, string subjectId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT p.plan_id
            FROM subject_subscriptions s
            JOIN billing_plans p ON p.plan_id = s.plan_id AND p.is_active = 1
            WHERE s.subject_id = $id
              AND s.status IN ('active', 'trialing')
              AND (s.expires_at_utc IS NULL OR s.expires_at_utc > $now);
            """;
        command.Parameters.AddWithValue("$id", subjectId);
        command.Parameters.AddWithValue("$now", CanonicalNow());
        var planId = command.ExecuteScalar() as string;
        return string.IsNullOrEmpty(planId) ? FreePlanId : planId;
    }

    private static HashSet<FeatureId> LoadFeatureGrants(SqliteConnection connection, string planId)
    {
        var grants = new HashSet<FeatureId>();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT feature_id FROM plan_feature_entitlements
            WHERE plan_id = $plan AND is_included = 1;
            """;
        command.Parameters.AddWithValue("$plan", planId);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (FeatureId.TryFrom(PlainString.From(reader.GetString(0)), out var feature))
            {
                grants.Add(feature);
            }
        }

        return grants;
    }

    /// <summary>
    /// Loads ALL plan config-bound rows (global and scoped) for <paramref name="planId"/>.
    /// Global rows (<c>surface IS NULL AND source_id IS NULL</c>) are intersected into
    /// <c>GlobalBounds</c> for backwards compatibility; every row (including surface/source
    /// scopes and upgrade metadata) is preserved in <c>ScopedBounds</c>.
    /// </summary>
    private static (Dictionary<SettingKey, NumericBound> GlobalBounds, List<PlanConfigBound> ScopedBounds) LoadConfigBounds(
        SqliteConnection connection, string planId)
    {
        var mins = new Dictionary<SettingKey, int>();
        var maxs = new Dictionary<SettingKey, int>();
        var scoped = new List<PlanConfigBound>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT setting_key, surface, source_id, min_value, max_value, upgrade_action_key, upgrade_message
                FROM plan_config_bounds
                WHERE plan_id = $plan;
                """;
            command.Parameters.AddWithValue("$plan", planId);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (!SettingKey.TryFrom(PlainString.From(reader.GetString(0)), out var key))
                {
                    continue;
                }

                var isSurfaceNull = reader.IsDBNull(1);
                var isSourceNull = reader.IsDBNull(2);
                FeatureSurface? surface = null;
                if (!isSurfaceNull)
                {
                    if (!EnumPrimitives.TryParse(PlainString.From(reader.GetString(1)), out FeatureSurface parsedSurface)
                        || !Enum.IsDefined(parsedSurface))
                    {
                        continue;
                    }

                    surface = parsedSurface;
                }

                SourceId? source = null;
                if (!isSourceNull)
                {
                    if (!SourceId.TryFrom(PlainString.From(reader.GetString(2)), out var parsedSource))
                    {
                        continue;
                    }

                    source = parsedSource;
                }

                var min = reader.IsDBNull(3) ? (int?)null : reader.GetInt32(3);
                var max = reader.IsDBNull(4) ? (int?)null : reader.GetInt32(4);
                var actionKey = !reader.IsDBNull(5)
                    && UpgradeActionKey.TryFrom(PlainString.From(reader.GetString(5)), out var parsedAction)
                    ? parsedAction
                    : (UpgradeActionKey?)null;
                var message = !reader.IsDBNull(6)
                    && NonEmptyString.TryFrom(PlainString.From(reader.GetString(6)), out var parsedMessage)
                    ? parsedMessage
                    : (NonEmptyString?)null;

                var bound = new NumericBound(
                    min.HasValue ? PlainInt.From(min.Value) : null,
                    max.HasValue ? PlainInt.From(max.Value) : null);

                scoped.Add(new PlanConfigBound(key, bound, surface, source, RequiredPlan: null, actionKey, message));

                if (surface is null && source is null)
                {
                    if (min.HasValue)
                    {
                        mins[key] = mins.TryGetValue(key, out var existing) ? Math.Max(existing, min.Value) : min.Value;
                    }

                    if (max.HasValue)
                    {
                        maxs[key] = maxs.TryGetValue(key, out var existing) ? Math.Min(existing, max.Value) : max.Value;
                    }
                }
            }
        }

        var bounds = new Dictionary<SettingKey, NumericBound>();
        foreach (var key in mins.Keys.Union(maxs.Keys))
        {
            bounds[key] = new NumericBound(
                mins.TryGetValue(key, out var min) ? PlainInt.From(min) : null,
                maxs.TryGetValue(key, out var max) ? PlainInt.From(max) : null);
        }

        return (bounds, scoped);
    }

    private static (Dictionary<QuotaMetricId, NonNegativeInt> Usage,
        Dictionary<QuotaMetricId, NonNegativeInt> Limits,
        DateTimeOffset WindowStart, DateTimeOffset ResetAt) LoadQuota(
        SqliteConnection connection, string subjectId, string planId, DateTimeOffset now)
    {
        // Metering windows are derived from each metric's window_kind; 'none'
        // rows are cumulative caps tracked under the 'all' window, 'rolling'
        // degrades to a daily tumbling window until event-log metering lands
        // (documented fidelity limit — counters are per-window, not per-event).
        var limits = new Dictionary<QuotaMetricId, NonNegativeInt>();
        var windowKinds = new Dictionary<QuotaMetricId, string>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT metric_id, max_limit, window_kind FROM plan_quota_limits
                WHERE plan_id = $plan;
                """;
            command.Parameters.AddWithValue("$plan", planId);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (QuotaMetricId.TryFrom(PlainString.From(reader.GetString(0)), out var metric))
                {
                    limits[metric] = NonNegativeInt.From(PlainInt.From(reader.GetInt32(1)));
                    windowKinds[metric] = reader.GetString(2);
                }
            }
        }

        var usage = new Dictionary<QuotaMetricId, NonNegativeInt>();
        var windowStart = DateTimeOffset.MaxValue;
        var resetAt = DateTimeOffset.MaxValue;
        foreach (var (metric, kind) in windowKinds)
        {
            var (key, start, reset) = WindowFor(kind, now);
            windowStart = start < windowStart ? start : windowStart;
            resetAt = reset < resetAt ? reset : resetAt;
            usage[metric] = ReadUsage(connection, subjectId, metric.ToString(), key);
        }

        if (windowKinds.Count == 0)
        {
            windowStart = now;
            resetAt = now.AddDays(1);
        }

        return (usage, limits, windowStart, resetAt);
    }

    private static NonNegativeInt ReadUsage(
        SqliteConnection connection, string subjectId, string metricId, string windowKey)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT used_count FROM subject_quota_usage
            WHERE subject_id = $subject AND metric_id = $metric AND window_key = $window;
            """;
        command.Parameters.AddWithValue("$subject", subjectId);
        command.Parameters.AddWithValue("$metric", metricId);
        command.Parameters.AddWithValue("$window", windowKey);
        var value = command.ExecuteScalar();
        return value is long count
            ? NonNegativeInt.From(PlainInt.From((int)Math.Min(count, int.MaxValue)))
            : NonNegativeInt.From(PlainInt.From(0));
    }

    /// <summary>Maps a window_kind to (window_key, window_start, reset_at) in UTC.</summary>
    private static (string Key, DateTimeOffset Start, DateTimeOffset Reset) WindowFor(string kind, DateTimeOffset now)
    {
        var utc = now.UtcDateTime;
        return kind switch
        {
            "weekly" => (
                $"w:{ISOWeek.GetYear(utc)}-W{ISOWeek.GetWeekOfYear(utc):00}",
                new DateTimeOffset(utc.Date.AddDays(-(int)utc.DayOfWeek + (utc.DayOfWeek == DayOfWeek.Sunday ? -6 : 1))),
                NextMonday(utc)),
            "monthly" => (
                $"m:{utc.Year:D4}-{utc.Month:D2}",
                new DateTimeOffset(utc.Year, utc.Month, 1, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(utc.Year, utc.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1)),
            "none" => ("all", DateTimeOffset.UnixEpoch, new DateTimeOffset(9999, 12, 31, 0, 0, 0, TimeSpan.Zero)),
            // 'rolling' degrades to a daily tumbling window (see LoadQuota note).
            _ => ($"d:{utc.Year:D4}-{utc.Month:D2}-{utc.Day:D2}",
                new DateTimeOffset(utc.Date, TimeSpan.Zero),
                new DateTimeOffset(utc.Date, TimeSpan.Zero).AddDays(1)),
        };
    }

    private static DateTimeOffset NextMonday(DateTime utc)
    {
        var daysUntilMonday = ((int)DayOfWeek.Monday - (int)utc.DayOfWeek + 7) % 7;
        if (daysUntilMonday == 0)
        {
            daysUntilMonday = 7;
        }

        return new DateTimeOffset(utc.Date.AddDays(daysUntilMonday), TimeSpan.Zero);
    }

    private static UpgradePresentationMode ParsePresentation(string raw) =>
        raw switch
        {
            "locked_badge" => UpgradePresentationMode.LockedBadge,
            "interactive_preview" => UpgradePresentationMode.InteractivePreview,
            "blurred_overlay" => UpgradePresentationMode.BlurredOverlay,
            "hard_redirect" => UpgradePresentationMode.HardRedirect,
            _ => UpgradePresentationMode.LockedBadge,
        };

    private static async Task<IReadOnlyList<FeatureEntitlementRow>> ReadEntitlementsAsync(
        SqliteConnection connection, string planId, CancellationToken cancellationToken)
    {
        var rows = new List<FeatureEntitlementRow>();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT feature_id, is_included, presentation_mode, upgrade_action_key, upgrade_message
            FROM plan_feature_entitlements WHERE plan_id = $plan ORDER BY feature_id;
            """;
        command.Parameters.AddWithValue("$plan", planId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new FeatureEntitlementRow(
                reader.GetString(0), reader.GetInt32(1) != 0, reader.GetString(2),
                await reader.IsDBNullAsync(3, cancellationToken) ? null : reader.GetString(3),
                await reader.IsDBNullAsync(4, cancellationToken) ? null : reader.GetString(4)));
        }

        return rows;
    }

    private static async Task<IReadOnlyList<QuotaLimitRow>> ReadQuotaLimitsAsync(
        SqliteConnection connection, string planId, CancellationToken cancellationToken)
    {
        var rows = new List<QuotaLimitRow>();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT metric_id, max_limit, window_kind, upgrade_action_key
            FROM plan_quota_limits WHERE plan_id = $plan ORDER BY metric_id;
            """;
        command.Parameters.AddWithValue("$plan", planId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new QuotaLimitRow(
                reader.GetString(0), reader.GetInt32(1), reader.GetString(2),
                await reader.IsDBNullAsync(3, cancellationToken) ? null : reader.GetString(3)));
        }

        return rows;
    }

    private static async Task<IReadOnlyList<PlanBoundRow>> ReadBoundsAsync(
        SqliteConnection connection, string planId, CancellationToken cancellationToken)
    {
        var rows = new List<PlanBoundRow>();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT bound_id, setting_key, surface, source_id, min_value, max_value,
                   upgrade_action_key, upgrade_message
            FROM plan_config_bounds WHERE plan_id = $plan ORDER BY setting_key, bound_id;
            """;
        command.Parameters.AddWithValue("$plan", planId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new PlanBoundRow(
                reader.GetInt64(0), reader.GetString(1),
                await reader.IsDBNullAsync(2, cancellationToken) ? null : reader.GetString(2),
                await reader.IsDBNullAsync(3, cancellationToken) ? null : reader.GetString(3),
                await reader.IsDBNullAsync(4, cancellationToken) ? null : reader.GetInt32(4),
                await reader.IsDBNullAsync(5, cancellationToken) ? null : reader.GetInt32(5),
                await reader.IsDBNullAsync(6, cancellationToken) ? null : reader.GetString(6),
                await reader.IsDBNullAsync(7, cancellationToken) ? null : reader.GetString(7)));
        }

        return rows;
    }
}
