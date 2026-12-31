using Dapper;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <inheritdoc cref="IProjectRepository"/>
public sealed class ProjectRepository : IProjectRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly SourceRegistry _registry;

    public ProjectRepository(SqliteConnectionFactory connectionFactory, SourceRegistry registry)
    {
        _connectionFactory = connectionFactory;
        _registry = registry;
    }

    private long InternalId(SourceProjectId key) => _registry.ToInternalProjectId(key).Primitive.Value;

    private SourceProjectId KeyFromRow(string sourceId, long internalId) =>
        _registry.FromInternalProjectId(SourceId.From(PlainString.From(sourceId)), InternalProjectId.From(PlainLong.From(internalId)));

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<PlainBool>.Err")]
    public Task<Result<PlainBool>> InsertSummaryAsync(ProjectSummary project, CancellationToken cancellationToken = default) =>
        InsertSummaryAsync(project, ProjectSummaryWritePolicy.InsertIfMissing, context: null, cancellationToken);

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> InsertSummaryAsync(
        ProjectSummary project,
        ProjectSummaryWritePolicy policy,
        DbWriteContext? context = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (project.EnrichmentStatus == EnrichmentStatus.Enriched
                && EnrichedContractViolation(project) is { } summaryMissing)
            {
                return Result<PlainBool>.Err(DatabaseErrors.ContractViolation(
                    PlainString.From(nameof(InsertSummaryAsync)), PlainString.From(summaryMissing)));
            }

            if (context is null)
            {
                return await _connectionFactory.GetWriteBarrier()
                    .ExecuteImmediateAsync(
                        (writeContext, ct) => InsertSummaryAsync(project, policy, writeContext, ct),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            SqliteConnection connection = context.Value.Connection;
            SqliteTransaction? transaction = context.Value.Transaction;

            long internalId = InternalId(new SourceProjectId(project.Source, project.ProjectId));
            string discoveredAt = project.DiscoveredAt != default
                ? CanonicalTimestamp.FormatUtc(project.DiscoveredAt.Primitive)
                : CanonicalTimestamp.NowUtcIso();

            int rowsAffected;
            if (policy == ProjectSummaryWritePolicy.InsertIfMissing)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                // Write-once: a project row is never overwritten once it exists (no-update policy).
                command.CommandText = """
                    INSERT OR IGNORE INTO projects
                        (project_id, source_id, site_project_id, title, url, client_name, client_meta,
                         publish_time_number, publish_time_text,
                         proposal_count, proposal_count_text, description,
                         budget, delivery_days, project_status,
                         enrichment_status, discovered_at, enriched_at)
                    VALUES
                        (@project_id, @source_id, @site_project_id, @title, @url, @client_name, @client_meta,
                         @publish_time_number, @publish_time_text,
                         @proposal_count, @proposal_count_text, @description,
                         @budget, @delivery_days, @project_status,
                         @enrichment_status, @discovered_at, @enriched_at);
                    """;
                AddSummaryCommonParameters(command, project, internalId, discoveredAt);
                AddSummaryContractParameters(command, project);
                rowsAffected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

                if (rowsAffected > 0)
                {
                    // Keep `projects_fts` live: without this, a newly discovered "Pending" project
                    // is invisible to search until it gets enriched (`UpsertDetailsAsync` re-syncs
                    // the fts row) or the process restarts (one-time backfill in
                    // `SqliteConnectionFactory`). Description/skills are filled in on enrichment.
                    using var insertFtsCommand = connection.CreateCommand();
                    insertFtsCommand.Transaction = transaction;
                    insertFtsCommand.CommandText = """
                        INSERT INTO projects_fts (project_id, title, description, skills)
                        VALUES (@project_id, fts_normalize(@title), fts_normalize(@description), '');
                        """;
                    insertFtsCommand.Parameters.AddWithValue("@project_id", internalId);
                    insertFtsCommand.Parameters.AddWithValue("@title", project.Title.Primitive.Value);
                    insertFtsCommand.Parameters.AddWithValue("@description", project.Description.Value);
                    await insertFtsCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            else if (policy == ProjectSummaryWritePolicy.UpsertMutableFields)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO projects
                        (project_id, source_id, site_project_id, title, url, client_name, client_meta,
                         publish_time_number, publish_time_text,
                         proposal_count, proposal_count_text, description,
                         budget, delivery_days, project_status, enriched_at,
                         enrichment_status, discovered_at)
                    VALUES
                        (@project_id, @source_id, @site_project_id, @title, @url, @client_name, @client_meta,
                         @publish_time_number, @publish_time_text,
                         @proposal_count, @proposal_count_text, @description,
                         @budget, @delivery_days, @project_status, @enriched_at,
                         @enrichment_status, @discovered_at)
                    ON CONFLICT(source_id, site_project_id) DO UPDATE SET
                        title = excluded.title,
                        url = excluded.url,
                        -- Same degraded-parse rule as the details upsert: an empty listing
                        -- client name or absent client_meta must not erase stored values
                        -- (client_meta may have been filled later by detail enrichment).
                        -- Do not clobber withheld client identities ('anonymous'/'auth_gated').
                        client_name = CASE
                            WHEN projects.client_identity_state IN ('anonymous', 'auth_gated') THEN NULL
                            WHEN excluded.client_name IS NULL OR excluded.client_name = ''
                            THEN projects.client_name
                            ELSE excluded.client_name
                        END,
                        client_meta = COALESCE(excluded.client_meta, projects.client_meta),
                        publish_time_number = excluded.publish_time_number,
                        publish_time_text = excluded.publish_time_text,
                        proposal_count = excluded.proposal_count,
                        proposal_count_text = excluded.proposal_count_text,
                        description = CASE
                            WHEN projects.enrichment_status = 'Enriched' AND projects.description <> '' THEN projects.description
                            WHEN excluded.description = '' THEN projects.description
                            ELSE excluded.description
                        END,
                        budget = COALESCE(excluded.budget, projects.budget),
                        delivery_days = COALESCE(excluded.delivery_days, projects.delivery_days),
                        project_status = COALESCE(excluded.project_status, projects.project_status);
                    """;
                AddSummaryCommonParameters(command, project, internalId, discoveredAt);
                AddSummaryContractParameters(command, project);
                rowsAffected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

                using var refreshFtsCommand = connection.CreateCommand();
                refreshFtsCommand.Transaction = transaction;
                refreshFtsCommand.CommandText = """
                    DELETE FROM projects_fts WHERE project_id = @project_id;
                    INSERT INTO projects_fts (project_id, title, description, skills)
                    SELECT p.project_id,
                           fts_normalize(p.title),
                           fts_normalize(COALESCE(p.description, '')),
                           fts_normalize(COALESCE((SELECT group_concat(s.name, ' ') FROM project_skills s WHERE s.project_id = p.project_id), ''))
                    FROM projects p
                    WHERE p.project_id = @project_id;
                    """;
                refreshFtsCommand.Parameters.AddWithValue("@project_id", internalId);
                await refreshFtsCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(policy), policy, null);
            }

            return Result<PlainBool>.Ok(PlainBool.From(rowsAffected > 0));
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(InsertSummaryAsync)), ex));
        }
    }

    /// <summary>
    /// The fields an <c>Enriched</c> details row must carry — mirrors the database contract
    /// enforced by the migration-0011 triggers so a bad parse is rejected here with a typed
    /// error instead of surfacing as a SQLite abort. <c>delivery_days</c> is satisfied by
    /// <c>renewal_period</c> because mostaql recurring contracts have no «مدة التنفيذ» row.
    /// </summary>
    private static string? EnrichedContractViolation(ProjectDetails details)
    {
        // Shape-aware contract (ADR-0023, core v16): honest absences satisfy the
        // requirement — 'unset' budget, withheld client identity, and bucket/
        // recurring/unset duration are first-class states, not missing data.
        if (details.Budget is null && details.BudgetShape != BudgetShapeKind.Unset) return "budget";
        if (details.ProjectStatus is null) return "project_status";
        var identityWithheld = details.ClientIdentityState is ClientIdentityState.Anonymous or ClientIdentityState.AuthGated;
        if (details.Owner.Name.IsNullOrWhiteSpace && !identityWithheld) return "client_name";
        if (details.EnrichedAt is null) return "enriched_at";
        var durationHonest = details.DeliveryDays is not null || details.RenewalPeriod is not null
            || details.DurationShape is DurationShapeKind.Recurring or DurationShapeKind.Bucket or DurationShapeKind.Unset;
        if (!durationHonest) return "delivery_days";
        return null;
    }

    /// <summary>
    /// Summary-path variant of <see cref="EnrichedContractViolation(ProjectDetails)"/>.
    /// <see cref="ProjectSummary"/> cannot express <c>renewal_period</c>, so the recurring
    /// exemption is unavailable here — an Enriched claim on this path must carry
    /// <c>delivery_days</c> (production Enriched rows are written by the details upsert).
    /// </summary>
    private static string? EnrichedContractViolation(ProjectSummary project)
    {
        if (project.Budget is null) return "budget";
        if (project.ProjectStatus is null) return "project_status";
        if (project.ClientName.IsNullOrWhiteSpace) return "client_name";
        if (project.EnrichedAt is null) return "enriched_at";
        if (project.DeliveryDays is null) return "delivery_days";
        return null;
    }

    private static void AddSummaryCommonParameters(
        SqliteCommand command,
        ProjectSummary project,
        long internalId,
        string discoveredAt)
    {
        command.Parameters.AddWithValue("@project_id", internalId);
        command.Parameters.AddWithValue("@source_id", project.Source.ToString());
        command.Parameters.AddWithValue("@site_project_id", project.ProjectId.Primitive.Value);
        command.Parameters.AddWithValue("@title", project.Title.Primitive.Value);
        command.Parameters.AddWithValue("@url", project.Url.Primitive.Value);
        command.Parameters.AddWithValue("@client_name", project.ClientName.Value);
        command.Parameters.AddWithValue("@client_meta", (object?)project.ClientMeta?.Primitive.Value ?? DBNull.Value);
        command.Parameters.AddWithValue("@publish_time_number", project.PublishTimeNumber.Value);
        command.Parameters.AddWithValue("@publish_time_text", project.PublishTimeText.Value);
        command.Parameters.AddWithValue("@proposal_count", project.ProposalCount.Primitive.Value);
        command.Parameters.AddWithValue("@proposal_count_text", project.ProposalCountText.Value);
        command.Parameters.AddWithValue("@description", project.Description.Value);
        command.Parameters.AddWithValue("@enrichment_status", project.EnrichmentStatus.ToString());
        command.Parameters.AddWithValue("@discovered_at", discoveredAt);
        command.Parameters.AddWithValue("@enriched_at", project.EnrichedAt is null ? DBNull.Value : CanonicalTimestamp.FormatUtc(project.EnrichedAt.Value.Primitive));
    }

    /// <summary>Contract-field parameters shared by both summary write policies.</summary>
    private static void AddSummaryContractParameters(SqliteCommand command, ProjectSummary project)
    {
        command.Parameters.AddWithValue("@budget", (object?)project.Budget?.Primitive.Value ?? DBNull.Value);
        command.Parameters.AddWithValue("@delivery_days", (object?)project.DeliveryDays?.Primitive.Value ?? DBNull.Value);
        command.Parameters.AddWithValue("@project_status", (object?)project.ProjectStatus?.Primitive.Value ?? DBNull.Value);
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<PlainBool>.Err")]
    public Task<Result<PlainBool>> UpsertDetailsAsync(ProjectDetails details, CancellationToken cancellationToken = default) =>
        UpsertDetailsAsync(details, context: null, cancellationToken);

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> UpsertDetailsAsync(
        ProjectDetails details,
        DbWriteContext? context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (details.EnrichmentStatus == EnrichmentStatus.Enriched
                && EnrichedContractViolation(details) is { } detailsMissing)
            {
                return Result<PlainBool>.Err(DatabaseErrors.ContractViolation(
                    PlainString.From(nameof(UpsertDetailsAsync)), PlainString.From(detailsMissing)));
            }

            if (context is null)
            {
                return await _connectionFactory.GetWriteBarrier()
                    .ExecuteImmediateAsync(
                        (writeContext, ct) => UpsertDetailsAsync(details, writeContext, ct),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            SqliteConnection connection = context.Value.Connection;
            SqliteTransaction? transaction = context.Value.Transaction;

            long internalId = InternalId(new SourceProjectId(details.Source, details.ProjectId));
            // Owner ids are per-source too (some are username hashes); store the internal form.
            long? internalOwnerId = details.Owner.OwnerId == default
                ? null
                : InternalId(new SourceProjectId(details.Owner.Source, SiteProjectId.From(details.Owner.OwnerId.Primitive)));

            // The one exception to the write-once policy: completing a previously
            // "Pending" row with the enriched fields fetched from the detail page.
            // Fields not yet known at discovery time (description/budget/etc.) are
            // filled in here; the project_id itself is never duplicated.
            using (var upsertCommand = connection.CreateCommand())
            {
                upsertCommand.Transaction = transaction;
                upsertCommand.CommandText = """
                    INSERT INTO projects
                        (project_id, source_id, site_project_id, title, url, client_name, client_meta,
                         publish_time_number, publish_time_text,
                         proposal_count, proposal_count_text, description, budget, project_type,
                         renewal_period, delivery_days,
                         project_status, executor_name, owner_id, enrichment_status, discovered_at, enriched_at,
                         budget_shape, budget_min, budget_max, budget_currency,
                         duration_shape, client_identity_state, bronze_synced_at_utc)
                    VALUES
                        (@project_id, @source_id, @site_project_id, @title, @url, @client_name, @client_meta,
                         @publish_time_number, @publish_time_text,
                         @proposal_count, @proposal_count_text, @description, @budget, @project_type,
                         @renewal_period, @delivery_days,
                         @project_status, @executor_name, @owner_id, @enrichment_status, @discovered_at, @enriched_at,
                         COALESCE(@budget_shape, 'unknown'), @budget_min, @budget_max, @budget_currency,
                         COALESCE(@duration_shape, 'unknown'), COALESCE(@client_identity_state, 'unknown'), @bronze_synced_at_utc)
                    ON CONFLICT(source_id, site_project_id) DO UPDATE SET
                        title = excluded.title,
                        url = excluded.url,
                        -- A degraded re-parse must never erase known-good data: empty client
                        -- names and NULL detail fields keep the stored value (same rule the
                        -- summary upsert already applies via COALESCE).
                        client_name = CASE
                            WHEN @client_identity_state IN ('anonymous', 'auth_gated') THEN NULL
                            WHEN excluded.client_name IS NULL OR excluded.client_name = ''
                            THEN projects.client_name
                            ELSE excluded.client_name
                        END,
                        client_meta = COALESCE(excluded.client_meta, projects.client_meta),
                        publish_time_number = CASE
                            WHEN excluded.publish_time_number = 0
                            THEN projects.publish_time_number
                            ELSE excluded.publish_time_number
                        END,
                        publish_time_text = CASE
                            WHEN excluded.publish_time_text = ''
                            THEN projects.publish_time_text
                            ELSE excluded.publish_time_text
                        END,
                        -- The listing is the authoritative source for proposal counts. Some
                        -- sources' detail pages have no proposal-count row, which the parser
                        -- represents as 0. Do not erase a nonzero listing snapshot in that case.
                        proposal_count = CASE
                            WHEN excluded.proposal_count = 0
                            THEN projects.proposal_count
                            ELSE excluded.proposal_count
                        END,
                        proposal_count_text = CASE
                            WHEN excluded.proposal_count_text = ''
                            THEN projects.proposal_count_text
                            ELSE excluded.proposal_count_text
                        END,
                        description = CASE
                            WHEN excluded.description = '' THEN projects.description
                            ELSE excluded.description
                        END,
                        budget = CASE WHEN @budget_shape = 'unset' THEN NULL
                            ELSE COALESCE(excluded.budget, projects.budget) END,
                        project_type = COALESCE(excluded.project_type, projects.project_type),
                        renewal_period = COALESCE(excluded.renewal_period, projects.renewal_period),
                        delivery_days = CASE WHEN @duration_shape IN ('bucket', 'unset') THEN NULL
                            ELSE COALESCE(excluded.delivery_days, projects.delivery_days) END,
                        project_status = COALESCE(excluded.project_status, projects.project_status),
                        executor_name = COALESCE(excluded.executor_name, projects.executor_name),
                        owner_id = COALESCE(excluded.owner_id, projects.owner_id),
                        enrichment_status = excluded.enrichment_status,
                        enrichment_error = NULL,
                        enrichment_error_at = NULL,
                        enriched_at = COALESCE(excluded.enriched_at, projects.enriched_at),
                        -- Medallion shape columns (ADR-0023): the raw parameter is
                        -- NULL when the projector did not set it, so COALESCE keeps
                        -- the stored shape instead of overwriting with 'unknown'.
                        budget_shape = COALESCE(@budget_shape, projects.budget_shape),
                        -- Non-numeric shapes clear stale bounds/currency so a
                        -- re-projection can never leave numeric residue behind
                        -- (enforced by trg_projects_budget_bounds_upd).
                        budget_min = CASE WHEN @budget_shape IN ('unset', 'qualitative', 'unknown') THEN NULL
                            ELSE COALESCE(@budget_min, projects.budget_min) END,
                        budget_max = CASE WHEN @budget_shape IN ('unset', 'qualitative', 'unknown') THEN NULL
                            ELSE COALESCE(@budget_max, projects.budget_max) END,
                        budget_currency = CASE WHEN @budget_shape IN ('unset', 'qualitative', 'unknown') THEN NULL
                            ELSE COALESCE(@budget_currency, projects.budget_currency) END,
                        duration_shape = COALESCE(@duration_shape, projects.duration_shape),
                        client_identity_state = COALESCE(@client_identity_state, projects.client_identity_state),
                        bronze_synced_at_utc = COALESCE(@bronze_synced_at_utc, projects.bronze_synced_at_utc);
                    """;
                upsertCommand.Parameters.AddWithValue("@project_id", internalId);
                upsertCommand.Parameters.AddWithValue("@source_id", details.Source.ToString());
                upsertCommand.Parameters.AddWithValue("@site_project_id", details.ProjectId.Primitive.Value);
                upsertCommand.Parameters.AddWithValue("@title", details.Title.Primitive.Value);
                upsertCommand.Parameters.AddWithValue("@url", details.Url.Primitive.Value);
                // Withheld client identity (anonymous/auth_gated) or an empty name
                // stores NULL — the display layer renders the honest label.
                upsertCommand.Parameters.AddWithValue("@client_name",
                    details.Owner.Name.IsNullOrWhiteSpace
                    || details.ClientIdentityState is ClientIdentityState.Anonymous or ClientIdentityState.AuthGated
                        ? DBNull.Value
                        : details.Owner.Name.Value);
                upsertCommand.Parameters.AddWithValue("@client_meta", details.ClientMeta is null ? DBNull.Value : details.ClientMeta.Value.Primitive.Value);
                upsertCommand.Parameters.AddWithValue("@publish_time_number", details.PublishTimeNumber.Value);
                upsertCommand.Parameters.AddWithValue("@publish_time_text", details.PublishTimeText.Value);
                upsertCommand.Parameters.AddWithValue("@proposal_count", details.ProposalCount.Primitive.Value);
                upsertCommand.Parameters.AddWithValue("@proposal_count_text", details.ProposalCountText.Value);
                upsertCommand.Parameters.AddWithValue("@description", details.Description.Value);
                upsertCommand.Parameters.AddWithValue("@budget", details.Budget is null ? DBNull.Value : details.Budget.Value.Primitive.Value);
                upsertCommand.Parameters.AddWithValue("@project_type", details.ProjectType is null ? DBNull.Value : details.ProjectType.Value.Primitive.Value);
                upsertCommand.Parameters.AddWithValue("@renewal_period", details.RenewalPeriod is null ? DBNull.Value : details.RenewalPeriod.Value.Primitive.Value);
                upsertCommand.Parameters.AddWithValue("@delivery_days", details.DeliveryDays is null ? DBNull.Value : details.DeliveryDays.Value.Primitive.Value);
                upsertCommand.Parameters.AddWithValue("@project_status", details.ProjectStatus is null ? DBNull.Value : details.ProjectStatus.Value.Primitive.Value);
                upsertCommand.Parameters.AddWithValue("@executor_name", details.ExecutorName is null ? DBNull.Value : details.ExecutorName.Value.Primitive.Value);
                upsertCommand.Parameters.AddWithValue("@owner_id", internalOwnerId is null ? DBNull.Value : internalOwnerId);
                upsertCommand.Parameters.AddWithValue("@enrichment_status", details.EnrichmentStatus.ToString());
                upsertCommand.Parameters.AddWithValue("@discovered_at", details.DiscoveredAt != default ? CanonicalTimestamp.FormatUtc(details.DiscoveredAt.Primitive) : CanonicalTimestamp.NowUtcIso());
                upsertCommand.Parameters.AddWithValue("@enriched_at", details.EnrichedAt is null ? DBNull.Value : CanonicalTimestamp.FormatUtc(details.EnrichedAt.Value.Primitive));
                upsertCommand.Parameters.AddWithValue("@budget_shape", details.BudgetShape is null ? DBNull.Value : details.BudgetShape.Value.ToWire().Value);
                upsertCommand.Parameters.AddWithValue("@budget_min", details.BudgetMin is null ? DBNull.Value : details.BudgetMin.Value.Value);
                upsertCommand.Parameters.AddWithValue("@budget_max", details.BudgetMax is null ? DBNull.Value : details.BudgetMax.Value.Value);
                upsertCommand.Parameters.AddWithValue("@budget_currency", details.BudgetCurrency is null ? DBNull.Value : details.BudgetCurrency.Value.ToString());
                upsertCommand.Parameters.AddWithValue("@duration_shape", details.DurationShape is null ? DBNull.Value : details.DurationShape.Value.ToWire().Value);
                upsertCommand.Parameters.AddWithValue("@client_identity_state", details.ClientIdentityState is null ? DBNull.Value : details.ClientIdentityState.Value.ToWire().Value);
                upsertCommand.Parameters.AddWithValue("@bronze_synced_at_utc", details.BronzeSyncedAtUtc is null ? DBNull.Value : CanonicalTimestamp.FormatUtc(details.BronzeSyncedAtUtc.Value.Primitive));
                await upsertCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await ReplaceSkillsAndAssetsCoreAsync(
                connection,
                transaction,
                internalId,
                details.Skills,
                details.Attachments,
                cancellationToken).ConfigureAwait(false);

            await ReplaceAttributesCoreAsync(
                connection,
                transaction,
                internalId,
                internalOwnerId,
                details,
                cancellationToken).ConfigureAwait(false);

            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            InteractionLogger.Failure(PlainString.From(nameof(UpsertDetailsAsync)), DatabaseErrors.QueryFailed(PlainString.From(nameof(UpsertDetailsAsync)), ex), new { details.ProjectId, ex.Message, ex.StackTrace });
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(UpsertDetailsAsync)), ex));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From(nameof(UpsertDetailsAsync)), ex, new { details.ProjectId });
            throw;
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Command failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> MarkEnrichmentFailedAsync(
        SourceProjectId projectId,
        DomainError error,
        FailureDisposition disposition = FailureDisposition.Terminal,
        DbWriteContext? context = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (context is null)
            {
                return await _connectionFactory.GetWriteBarrier()
                    .ExecuteImmediateAsync(
                        (writeContext, ct) => MarkEnrichmentFailedAsync(projectId, error, disposition, writeContext, ct),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            SqliteConnection connection = context.Value.Connection;
            using var command = connection.CreateCommand();
            command.Transaction = context.Value.Transaction;
            command.CommandText = """
                UPDATE projects
                SET enrichment_status = CASE WHEN @terminal = 1 THEN 'Failed' ELSE enrichment_status END,
                    enrichment_error = @error_detail,
                    enrichment_error_at = @error_at
                WHERE source_id = @source_id AND site_project_id = @site_project_id;
                """;
            command.Parameters.AddWithValue("@terminal", disposition.IsTerminal().Value ? 1 : 0);
            command.Parameters.AddWithValue("@error_detail", error.PersistenceDetail().Value);
            command.Parameters.AddWithValue("@error_at", CanonicalTimestamp.NowUtcIso());
            command.Parameters.AddWithValue("@source_id", projectId.Source.ToString());
            command.Parameters.AddWithValue("@site_project_id", projectId.ProjectId.Primitive.Value);

            int rowsAffected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.From(rowsAffected > 0));
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.CommandFailed(PlainString.From(nameof(MarkEnrichmentFailedAsync)), ex));
        }
    }

    private static async Task ReplaceSkillsAndAssetsCoreAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        long internalId,
        IReadOnlyList<ProjectSkill> skills,
        IReadOnlyList<Asset> attachments,
        CancellationToken cancellationToken)
    {
        using (var deleteSkillsCommand = connection.CreateCommand())
        {
            deleteSkillsCommand.Transaction = transaction;
            deleteSkillsCommand.CommandText = "DELETE FROM project_skills WHERE project_id = @project_id;";
            deleteSkillsCommand.Parameters.AddWithValue("@project_id", internalId);
            await deleteSkillsCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (ProjectSkill skill in skills)
        {
            using var skillCommand = connection.CreateCommand();
            skillCommand.Transaction = transaction;
            skillCommand.CommandText = """
                INSERT INTO project_skills (project_id, name, url)
                VALUES (@project_id, @name, @url);
                """;
            skillCommand.Parameters.AddWithValue("@project_id", internalId);
            skillCommand.Parameters.AddWithValue("@name", skill.Name.Primitive.Value);
            skillCommand.Parameters.AddWithValue("@url", skill.Url is null ? DBNull.Value : skill.Url.Value.ToString());
            await skillCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        using (var deleteAssetsCommand = connection.CreateCommand())
        {
            deleteAssetsCommand.Transaction = transaction;
            deleteAssetsCommand.CommandText = "DELETE FROM assets WHERE project_id = @project_id;";
            deleteAssetsCommand.Parameters.AddWithValue("@project_id", internalId);
            await deleteAssetsCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (Asset asset in attachments)
        {
            using var assetCommand = connection.CreateCommand();
            assetCommand.Transaction = transaction;
            // Metadata only - no binary content is ever stored in the DB itself.
            assetCommand.CommandText = """
                INSERT INTO assets
                    (project_id, file_name, url, raw_url, local_path, size_bytes, extension, requires_auth, size_text)
                VALUES
                    (@project_id, @file_name, @url, @raw_url, @local_path, @size_bytes, @extension, @requires_auth, @size_text);
                """;
            assetCommand.Parameters.AddWithValue("@project_id", internalId);
            assetCommand.Parameters.AddWithValue("@file_name", asset.FileName.Value);
            assetCommand.Parameters.AddWithValue("@url", asset.Url is null ? DBNull.Value : asset.Url.Value.ToString());
            assetCommand.Parameters.AddWithValue("@raw_url", asset.RawUrl is null ? DBNull.Value : asset.RawUrl.Value.Value);
            assetCommand.Parameters.AddWithValue("@local_path", asset.LocalPath is null ? DBNull.Value : asset.LocalPath.Value.ToString());
            assetCommand.Parameters.AddWithValue("@size_bytes", asset.SizeBytes is null ? DBNull.Value : asset.SizeBytes.Value.Primitive.Value);
            assetCommand.Parameters.AddWithValue("@extension", asset.Extension is null ? DBNull.Value : asset.Extension.Value.ToString());
            assetCommand.Parameters.AddWithValue("@requires_auth", asset.RequiresAuth.Value ? 1 : 0);
            assetCommand.Parameters.AddWithValue("@size_text", asset.SizeText is null ? DBNull.Value : asset.SizeText.Value.Value);
            await assetCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        string skillsText = string.Join(" ", skills.Select(s => s.Name.Primitive.Value));
        using (var deleteFtsCommand = connection.CreateCommand())
        {
            deleteFtsCommand.Transaction = transaction;
            deleteFtsCommand.CommandText = "DELETE FROM projects_fts WHERE project_id = @project_id;";
            deleteFtsCommand.Parameters.AddWithValue("@project_id", internalId);
            await deleteFtsCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        using (var insertFtsCommand = connection.CreateCommand())
        {
            insertFtsCommand.Transaction = transaction;
            insertFtsCommand.CommandText = """
                INSERT INTO projects_fts (project_id, title, description, skills)
                SELECT project_id, fts_normalize(title), fts_normalize(COALESCE(description, '')), fts_normalize(@skills)
                FROM projects
                WHERE project_id = @project_id;
                """;
            insertFtsCommand.Parameters.AddWithValue("@project_id", internalId);
            insertFtsCommand.Parameters.AddWithValue("@skills", skillsText);
            await insertFtsCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Replaces the project's and owner's v15 attribute rows (ADR-0022) inside the
    /// caller's transaction. Definitions self-heal via <c>INSERT OR IGNORE</c>;
    /// value rows are delete-then-insert so a degraded re-parse that observes
    /// fewer facts never leaves stale attributes behind. Owner attributes are
    /// only written when the owners row already exists (EnrichmentWorker upserts
    /// the owner first; direct repository callers may not have).
    /// </summary>
    private static async Task ReplaceAttributesCoreAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        long internalProjectId,
        long? internalOwnerId,
        ProjectDetails details,
        CancellationToken cancellationToken)
    {
        string capturedAt = CanonicalTimestamp.NowUtcIso();
        string sourceId = details.Source.ToString();

        using (var deleteCommand = connection.CreateCommand())
        {
            deleteCommand.Transaction = transaction;
            deleteCommand.CommandText = "DELETE FROM project_attributes WHERE project_id = @project_id;";
            deleteCommand.Parameters.AddWithValue("@project_id", internalProjectId);
            await deleteCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (ScrapedAttributeValue attribute in details.Attributes)
        {
            await UpsertAttributeDefinitionAsync(connection, transaction, sourceId, attribute, cancellationToken).ConfigureAwait(false);
            await InsertProjectAttributeAsync(connection, transaction, internalProjectId, attribute, capturedAt, cancellationToken).ConfigureAwait(false);
        }

        if (internalOwnerId is null || details.Owner.Attributes.Count == 0)
        {
            return;
        }

        using (var existsCommand = connection.CreateCommand())
        {
            existsCommand.Transaction = transaction;
            existsCommand.CommandText = "SELECT 1 FROM owners WHERE source_id = @source_id AND owner_id = @owner_id LIMIT 1;";
            existsCommand.Parameters.AddWithValue("@source_id", details.Owner.Source.ToString());
            existsCommand.Parameters.AddWithValue("@owner_id", internalOwnerId.Value);
            if (await existsCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
            {
                return;
            }
        }

        using (var deleteOwnerCommand = connection.CreateCommand())
        {
            deleteOwnerCommand.Transaction = transaction;
            deleteOwnerCommand.CommandText = "DELETE FROM owner_attributes WHERE source_id = @source_id AND owner_id = @owner_id;";
            deleteOwnerCommand.Parameters.AddWithValue("@source_id", details.Owner.Source.ToString());
            deleteOwnerCommand.Parameters.AddWithValue("@owner_id", internalOwnerId.Value);
            await deleteOwnerCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (ScrapedAttributeValue attribute in details.Owner.Attributes)
        {
            await UpsertAttributeDefinitionAsync(connection, transaction, details.Owner.Source.ToString(), attribute, cancellationToken).ConfigureAwait(false);
            using var insertCommand = connection.CreateCommand();
            insertCommand.Transaction = transaction;
            insertCommand.CommandText = """
                INSERT INTO owner_attributes
                    (source_id, owner_id, attribute_key, section, ordinal, raw_value, normalized_value, value_kind, unit, captured_at_utc)
                VALUES
                    (@source_id, @owner_id, @attribute_key, @section, @ordinal, @raw_value, @normalized_value, @value_kind, @unit, @captured_at_utc);
                """;
            insertCommand.Parameters.AddWithValue("@source_id", details.Owner.Source.ToString());
            insertCommand.Parameters.AddWithValue("@owner_id", internalOwnerId.Value);
            AddAttributeParameters(insertCommand, attribute, capturedAt);
            await insertCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task UpsertAttributeDefinitionAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string sourceId,
        ScrapedAttributeValue attribute,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO source_attribute_definitions
                (source_id, attribute_key, section, label, value_kind, unit)
            VALUES
                (@source_id, @attribute_key, @section, @label, @value_kind, @unit)
            ON CONFLICT(source_id, attribute_key) DO UPDATE SET
                label = COALESCE(source_attribute_definitions.label, excluded.label);
            """;
        var keyText = attribute.Key.ToString();
        command.Parameters.AddWithValue("@source_id", sourceId);
        command.Parameters.AddWithValue("@attribute_key", keyText);
        command.Parameters.AddWithValue("@section", attribute.Section.ToWire().Value);
        command.Parameters.AddWithValue("@label", HumanizeAttributeKey(keyText));
        command.Parameters.AddWithValue("@value_kind", attribute.ValueKind.ToWire().Value);
        command.Parameters.AddWithValue("@unit", attribute.Unit is null ? DBNull.Value : attribute.Unit.Value.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string HumanizeAttributeKey(string key)
    {
        var spaced = key.Replace('_', ' ').Trim();
        return spaced.Length == 0
            ? key
            : char.ToUpperInvariant(spaced[0]) + spaced[1..];
    }

    private static async Task InsertProjectAttributeAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        long internalProjectId,
        ScrapedAttributeValue attribute,
        string capturedAt,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO project_attributes
                (project_id, attribute_key, section, ordinal, raw_value, normalized_value, value_kind, unit, captured_at_utc)
            VALUES
                (@project_id, @attribute_key, @section, @ordinal, @raw_value, @normalized_value, @value_kind, @unit, @captured_at_utc);
            """;
        command.Parameters.AddWithValue("@project_id", internalProjectId);
        AddAttributeParameters(command, attribute, capturedAt);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void AddAttributeParameters(
        SqliteCommand command,
        ScrapedAttributeValue attribute,
        string capturedAt)
    {
        command.Parameters.AddWithValue("@attribute_key", attribute.Key.ToString());
        command.Parameters.AddWithValue("@section", attribute.Section.ToWire().Value);
        command.Parameters.AddWithValue("@ordinal", attribute.Ordinal.Value);
        command.Parameters.AddWithValue("@raw_value", attribute.RawValue is null ? DBNull.Value : attribute.RawValue.Value.Value);
        command.Parameters.AddWithValue("@normalized_value", attribute.NormalizedValue is null ? DBNull.Value : attribute.NormalizedValue.Value.Value);
        command.Parameters.AddWithValue("@value_kind", attribute.ValueKind.ToWire().Value);
        command.Parameters.AddWithValue("@unit", attribute.Unit is null ? DBNull.Value : attribute.Unit.Value.Value);
        command.Parameters.AddWithValue("@captured_at_utc", capturedAt);
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Set-based known-state query failure surfaced as Result.Err")]
    public async Task<Result<IReadOnlySet<SourceProjectId>>> GetKnownProjectIdsAsync(
        SourceId source,
        IReadOnlyCollection<SiteProjectId> siteProjectIds,
        CancellationToken cancellationToken = default)
    {
        if (siteProjectIds.Count == 0)
        {
            return Result<IReadOnlySet<SourceProjectId>>.Ok(new HashSet<SourceProjectId>());
        }

        try
        {
            using var connection = _connectionFactory.CreateConnection();
            var known = new HashSet<SourceProjectId>();
            const string sql = """
                SELECT site_project_id
                FROM projects
                WHERE source_id = @source_id AND site_project_id IN @siteProjectIds;
                """;

            foreach (var chunk in siteProjectIds.Select(id => id.Primitive.Value).Distinct().Chunk(500))
            {
                var rows = await connection.QueryAsync<long>(new CommandDefinition(
                    sql,
                    new { source_id = source.ToString(), siteProjectIds = chunk },
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
                foreach (var siteProjectId in rows)
                {
                    known.Add(new SourceProjectId(source, SiteProjectId.From(PlainLong.From(siteProjectId))));
                }
            }

            return Result<IReadOnlySet<SourceProjectId>>.Ok(known);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlySet<SourceProjectId>>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetKnownProjectIdsAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<IReadOnlyList<ProjectSummary>>> GetRecentAsync(SourceId source, PositiveInt limit, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            var sql = $"""
                SELECT p.project_id, p.source_id, p.title, p.url, p.client_name, p.client_meta,
                       p.publish_time_number, p.publish_time_text,
                       p.proposal_count, p.proposal_count_text,
                       p.description, p.budget, p.delivery_days,
                       {ProjectReadStateSql.IsUnreadColumn}, p.enrichment_status, p.discovered_at, p.project_status,
                       COALESCE((SELECT group_concat(name, ', ') FROM project_skills s WHERE s.project_id = p.project_id), '') AS skills_text,
                       p.enriched_at
                FROM projects p
                {ProjectReadStateSql.Join}
                WHERE p.source_id = @source_id
                -- Sort by enrichment *completion*, not discovery time: the most recently fully
                -- enriched project must land at the top, while projects still pending/being
                -- enriched (enriched_at IS NULL) stay below every completed one, ordered among
                -- themselves by discovery recency. Two rows completing at the "same" instant are
                -- simply ordered by their (distinct, high-precision "O"-formatted) enriched_at
                -- values - no special tie-break is needed, and neither completion blocks or
                -- overwrites the other since each is an independent UPDATE.
                ORDER BY (p.enriched_at IS NULL) ASC, p.enriched_at DESC, p.discovered_at DESC
                LIMIT @limit;
                """;
            var rows = await connection.QueryAsync<RowMaps.ProjectSummaryRow>(
                new CommandDefinition(sql, new { source_id = source.ToString(), limit = limit.Value }, cancellationToken: cancellationToken)).ConfigureAwait(false);

            var results = new List<ProjectSummary>();
            foreach (var row in rows)
            {
                results.Add(row.ToSummary(_registry));
            }

            return Result<IReadOnlyList<ProjectSummary>>.Ok(results);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<ProjectSummary>>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetRecentAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<SourceProjectId?>> GetNewestProjectIdAsync(SourceId source, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            // The details page is the only caller: it needs a row that actually has a description,
            // budget, skills and attachments, so enriched rows win over a newer-but-bare discovery,
            // and among those the most recently enriched one is shown.
            const string sql = """
                SELECT source_id, project_id
                FROM projects
                WHERE source_id = @source_id
                ORDER BY (enrichment_status = 'Enriched') DESC,
                         COALESCE(enriched_at, discovered_at) DESC
                LIMIT 1;
                """;
            var row = await connection.QueryFirstOrDefaultAsync<RowMaps.ProjectKeyRow>(
                new CommandDefinition(sql, new { source_id = source.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (row is null)
            {
                return Result<SourceProjectId?>.Ok(null);
            }

            return Result<SourceProjectId?>.Ok(KeyFromRow(row.source_id, row.project_id));
        }
        catch (SqliteException ex)
        {
            return Result<SourceProjectId?>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetNewestProjectIdAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<ProjectDetails?>> GetDetailsAsync(SourceProjectId projectId, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            var internalId = InternalId(projectId);

            const string detailsSql = """
                    SELECT p.project_id, p.source_id, p.title, p.url, p.description, p.budget, p.project_type,
                           p.renewal_period, p.delivery_days,
                           p.enrichment_status, p.enriched_at, p.enrichment_error, p.enrichment_error_at, p.project_status,
                           p.publish_time_number, p.publish_time_text,
                           p.proposal_count, p.proposal_count_text, p.discovered_at, p.executor_name,
                           p.client_meta,
                           p.budget_shape, p.budget_min, p.budget_max, p.budget_currency,
                           p.duration_shape, p.client_identity_state, p.bronze_synced_at_utc,
                           o.owner_id, o.name, o.profile_url, o.avatar_url, o.rating,
                           o.completed_projects_count, o.hiring_rate_percent,
                           o.registered_at, o.open_projects_count, o.in_progress_projects_count,
                           o.ongoing_communications_count
                    FROM projects p
                    LEFT JOIN owners o ON o.owner_id = p.owner_id AND o.source_id = p.source_id
                    WHERE p.project_id = @project_id;
                    """;
            var detailsRow = await connection.QueryFirstOrDefaultAsync<RowMaps.ProjectDetailsRow>(
                new CommandDefinition(detailsSql, new { project_id = internalId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            ProjectDetails? details = detailsRow?.ToDetails(_registry);

            if (details is null)
            {
                return Result<ProjectDetails?>.Ok(null);
            }

            var skillRows = await connection.QueryAsync<RowMaps.SkillRow>(
                new CommandDefinition("SELECT name, url FROM project_skills WHERE project_id = @project_id;",
                    new { project_id = internalId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            foreach (var skillRow in skillRows)
            {
                details.Skills.Add(new ProjectSkill
                {
                    Name = SkillName.From(PlainString.From(skillRow.name)),
                    Url = HttpUrl.TryFrom(PlainString.From(skillRow.url), out var skillUrl) ? skillUrl : null,
                });
            }

            var assetRows = await connection.QueryAsync<RowMaps.AssetRow>(
                new CommandDefinition("""
                    SELECT asset_id, project_id, file_name, url, raw_url, local_path, size_bytes,
                           extension, requires_auth, size_text
                    FROM assets
                    WHERE project_id = @project_id;
                    """,
                    new { project_id = internalId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            foreach (var assetRow in assetRows)
            {
                details.Attachments.Add(assetRow.ToAsset());
            }

            // v15 attribute layer (ADR-0022): project facts plus the owner's, resolved
            // through the internal owner id the projects row already carries.
            var attributeRows = await connection.QueryAsync<RowMaps.AttributeValueRow>(
                new CommandDefinition("""
                    SELECT attribute_key, section, ordinal, raw_value, normalized_value, value_kind, unit
                    FROM project_attributes
                    WHERE project_id = @project_id
                    ORDER BY attribute_key, ordinal;
                    """,
                    new { project_id = internalId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            foreach (var attributeRow in attributeRows)
            {
                if (attributeRow.ToAttribute() is { } attribute)
                {
                    details.Attributes.Add(attribute);
                }
            }

            if (detailsRow?.owner_id is > 0)
            {
                var ownerAttributeRows = await connection.QueryAsync<RowMaps.AttributeValueRow>(
                    new CommandDefinition("""
                        SELECT attribute_key, section, ordinal, raw_value, normalized_value, value_kind, unit
                        FROM owner_attributes
                        WHERE source_id = @source_id AND owner_id = @owner_id
                        ORDER BY attribute_key, ordinal;
                        """,
                        new { source_id = detailsRow.source_id, owner_id = detailsRow.owner_id.Value },
                        cancellationToken: cancellationToken)).ConfigureAwait(false);
                foreach (var attributeRow in ownerAttributeRows)
                {
                    if (attributeRow.ToAttribute() is { } attribute)
                    {
                        details.Owner.Attributes.Add(attribute);
                    }
                }
            }

            return Result<ProjectDetails?>.Ok(details);
        }
        catch (SqliteException ex)
        {
            return Result<ProjectDetails?>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetDetailsAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<NonNegativeInt>.Err")]
    public async Task<Result<NonNegativeInt>> CountAddedTodayAsync(SourceId source, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            const string sql = "SELECT COUNT(*) FROM projects WHERE source_id = @source_id AND date(discovered_at) = date('now');";

            var result = await connection.ExecuteScalarAsync<object>(
                new CommandDefinition(sql, new { source_id = source.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            var count = result is null || result is DBNull ? 0 : Convert.ToInt32(result, System.Globalization.CultureInfo.InvariantCulture);
            return Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(Math.Max(0, count))));
        }
        catch (SqliteException ex)
        {
            return Result<NonNegativeInt>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(CountAddedTodayAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Command failure surfaced as Result.Err")]
    public async Task<Result<PlainBool>> AddToBacklogAsync(SourceProjectId projectId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(
                    (context, ct) => AddToBacklogInContextAsync(projectId, context, ct),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.CommandFailed(PlainString.From(nameof(AddToBacklogAsync)), ex));
        }
    }

    internal async Task<Result<PlainBool>> AddToBacklogInContextAsync(
        SourceProjectId projectId,
        DbWriteContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var command = context.Connection.CreateCommand();
            command.Transaction = context.Transaction;
            command.CommandText = "INSERT OR IGNORE INTO discovery_backlog (project_id, source_id) VALUES (@projectId, @source_id);";
            command.Parameters.AddWithValue("@projectId", InternalId(projectId));
            command.Parameters.AddWithValue("@source_id", projectId.Source.ToString());

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.CommandFailed(PlainString.From(nameof(AddToBacklogAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Command failure surfaced as Result.Err")]
    public async Task<Result<PlainBool>> RemoveFromBacklogAsync(SourceProjectId projectId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    using var command = context.Connection.CreateCommand();
                    command.Transaction = context.Transaction;
                    command.CommandText = "DELETE FROM discovery_backlog WHERE source_id = @source_id AND project_id = @projectId;";
                    command.Parameters.AddWithValue("@source_id", projectId.Source.ToString());
                    command.Parameters.AddWithValue("@projectId", InternalId(projectId));

                    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    return Result<PlainBool>.Ok(PlainBool.True);
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.CommandFailed(PlainString.From(nameof(RemoveFromBacklogAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<IProjectRepository.BacklogPage>> GetBacklogPageAsync(
        SourceId source,
        IProjectRepository.BacklogCursor? after,
        PositiveInt limit,
        CancellationToken cancellationToken = default)
    {
        try
        {
            int pageLimit = limit.Value;
            using var connection = _connectionFactory.CreateConnection();
            const string firstPageSql = """
                SELECT source_id, project_id, discovered_at
                FROM discovery_backlog
                WHERE source_id = @source_id AND status IN ('pending', 'retryable')
                ORDER BY discovered_at ASC, project_id ASC
                LIMIT @limit;
                """;
            const string nextPageSql = """
                SELECT source_id, project_id, discovered_at
                FROM discovery_backlog
                WHERE source_id = @source_id AND status IN ('pending', 'retryable')
                  AND (datetime(discovered_at) > datetime(@after_discovered_at)
                       OR (datetime(discovered_at) = datetime(@after_discovered_at) AND project_id > @after_project_id))
                ORDER BY discovered_at ASC, project_id ASC
                LIMIT @limit;
                """;

            var rows = (await connection.QueryAsync<RowMaps.BacklogRow>(new CommandDefinition(
                after is null ? firstPageSql : nextPageSql,
                new
                {
                    source_id = source.ToString(),
                    limit = pageLimit,
                    after_discovered_at = after is { } c ? CanonicalTimestamp.FormatUtc(c.DiscoveredAt.Primitive) : null,
                    after_project_id = after is { } c2 ? InternalId(new SourceProjectId(source, c2.ProjectId)) : 0,
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false)).ToList();

            var items = rows.Select(row => KeyFromRow(row.source_id, row.project_id)).ToList();
            var last = rows.LastOrDefault();
            var nextCursor = last is not null && rows.Count == pageLimit
                ? new IProjectRepository.BacklogCursor(
                    UtcTimestamp.From(CanonicalTimestamp.ParseUtcOrDefault(PlainString.From(last.discovered_at), UtcInstant.Now())),
                    KeyFromRow(last.source_id, last.project_id).ProjectId)
                : (IProjectRepository.BacklogCursor?)null;
            return Result<IProjectRepository.BacklogPage>.Ok(new(items, nextCursor));
        }
        catch (SqliteException ex)
        {
            return Result<IProjectRepository.BacklogPage>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetBacklogPageAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Command failure surfaced as Result.Err")]
    public async Task<Result<PlainBool>> MarkBacklogFailedAsync(
        SourceProjectId projectId,
        DomainError error,
        FailureDisposition disposition,
        CancellationToken cancellationToken = default)
    {
        try
        {
            bool terminal = disposition.IsTerminal().Value;
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    using var command = context.Connection.CreateCommand();
                    command.Transaction = context.Transaction;
                    command.CommandText = """
                        UPDATE discovery_backlog
                        SET status = @status,
                            retry_count = retry_count + 1,
                            last_error_code = @error_code,
                            last_error_at = @error_at
                        WHERE source_id = @source_id AND project_id = @projectId;

                        -- The projects row gets the diagnosable half of the failure: the bounded
                        -- "CODE: message" detail plus its timestamp on every attempt, and the Failed
                        -- status only once the outcome is terminal (retryable work stays Pending).
                        -- A later successful UpsertDetailsAsync clears both columns again.
                        UPDATE projects
                        SET enrichment_status = CASE WHEN @terminal = 1 THEN 'Failed' ELSE enrichment_status END,
                            enrichment_error = @error_detail,
                            enrichment_error_at = @error_at
                        WHERE source_id = @source_id AND site_project_id = @site_project_id;
                        """;
                    command.Parameters.AddWithValue("@status", terminal ? "failed" : "retryable");
                    command.Parameters.AddWithValue("@error_code", error.Code.Value);
                    command.Parameters.AddWithValue("@error_at", CanonicalTimestamp.NowUtcIso());
                    command.Parameters.AddWithValue("@source_id", projectId.Source.ToString());
                    command.Parameters.AddWithValue("@projectId", InternalId(projectId));
                    command.Parameters.AddWithValue("@terminal", terminal ? 1 : 0);
                    command.Parameters.AddWithValue("@error_detail", error.PersistenceDetail().Value);
                    command.Parameters.AddWithValue("@site_project_id", projectId.ProjectId.Primitive.Value);

                    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    return Result<PlainBool>.Ok(PlainBool.True);
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.CommandFailed(PlainString.From(nameof(MarkBacklogFailedAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Command failure surfaced as Result.Err")]
    public async Task<Result<NonNegativeInt>> CleanOldBacklogAsync(PositiveInt days, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    using var command = context.Connection.CreateCommand();
                    command.Transaction = context.Transaction;
                    command.CommandText = "DELETE FROM discovery_backlog WHERE discovered_at < datetime('now', '-' || @days || ' days');";
                    command.Parameters.AddWithValue("@days", days.Value);

                    var count = await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    return Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(Math.Max(0, count))));
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<NonNegativeInt>.Err(DatabaseErrors.CommandFailed(PlainString.From(nameof(CleanOldBacklogAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<(NonNegativeInt Tracked, NonNegativeInt Unread)>> CountTrackedAsync(SourceId source, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            // Aliases exist purely so Dapper can bind the two unnamed aggregates by name;
            // the returned values/order are unchanged.
            var sql = $"""
                SELECT COUNT(*) AS tracked,
                       COALESCE(SUM(CASE WHEN prs.site_project_id IS NULL THEN 1 ELSE 0 END), 0) AS unread
                FROM projects p
                {ProjectReadStateSql.Join}
                WHERE p.source_id = @source_id;
                """;

            var row = await connection.QueryFirstOrDefaultAsync<RowMaps.CountersRow>(
                new CommandDefinition(sql, new { source_id = source.ToString() }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (row is null)
            {
                return Result<(NonNegativeInt, NonNegativeInt)>.Ok((NonNegativeInt.Zero, NonNegativeInt.Zero));
            }

            return Result<(NonNegativeInt, NonNegativeInt)>.Ok((
                NonNegativeInt.From(PlainInt.From(Math.Max(0, row.tracked))),
                NonNegativeInt.From(PlainInt.From(Math.Max(0, row.unread)))));
        }
        catch (SqliteException ex)
        {
            return Result<(NonNegativeInt, NonNegativeInt)>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(CountTrackedAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Command failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> MarkAsReadAsync(SourceProjectId projectId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    using var command = context.Connection.CreateCommand();
                    command.Transaction = context.Transaction;
                    // Local read-state, not scraped content - updating it does not violate the
                    // no-update/store-and-forget policy that governs the scraped project fields.
                    // v14: read state lives in project_read_state; a row marks the project read.
                    command.CommandText = """
                        INSERT OR IGNORE INTO project_read_state (source_id, site_project_id, read_at_utc)
                        SELECT source_id, site_project_id, @read_at
                        FROM projects
                        WHERE project_id = @project_id;
                        """;
                    command.Parameters.AddWithValue("@project_id", InternalId(projectId));
                    command.Parameters.AddWithValue("@read_at", CanonicalTimestamp.NowUtcIso());

                    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    return Result<PlainBool>.Ok(PlainBool.True);
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.CommandFailed(PlainString.From(nameof(MarkAsReadAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Command failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> MarkAllAsReadAsync(SourceId source, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    using var command = context.Connection.CreateCommand();
                    command.Transaction = context.Transaction;
                    command.CommandText = """
                        INSERT OR IGNORE INTO project_read_state (source_id, site_project_id, read_at_utc)
                        SELECT source_id, site_project_id, @read_at
                        FROM projects
                        WHERE source_id = @source_id;
                        """;
                    command.Parameters.AddWithValue("@source_id", source.ToString());
                    command.Parameters.AddWithValue("@read_at", CanonicalTimestamp.NowUtcIso());

                    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    return Result<PlainBool>.Ok(PlainBool.True);
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.CommandFailed(PlainString.From(nameof(MarkAllAsReadAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> ClearAllAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    using var command = context.Connection.CreateCommand();
                    command.Transaction = context.Transaction;
                    command.CommandText = """
                        DELETE FROM assets;
                        DELETE FROM project_skills;
                        DELETE FROM projects_fts;
                        DELETE FROM saved_projects;
                        DELETE FROM discovery_backlog;
                        DELETE FROM project_bidders;
                        DELETE FROM project_read_state;
                        DELETE FROM projects;
                        DELETE FROM owners;
                        DELETE FROM performers;
                        """;
                    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    return Result<PlainBool>.Ok(PlainBool.True);
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(ClearAllAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Command failure surfaced as Result.Err")]
    public async Task<Result<PlainBool>> ResetEnrichmentToPendingAsync(SourceProjectId projectId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    using var command = context.Connection.CreateCommand();
                    command.Transaction = context.Transaction;
                    command.CommandText = """
                        UPDATE projects
                        SET enrichment_status = 'Pending', enrichment_error = NULL, enrichment_error_at = NULL
                        WHERE source_id = @source_id AND site_project_id = @site_project_id;

                        UPDATE discovery_backlog
                        SET status = 'pending', retry_count = 0
                        WHERE source_id = @source_id AND project_id = @internal_id;
                        """;
                    command.Parameters.AddWithValue("@source_id", projectId.Source.ToString());
                    command.Parameters.AddWithValue("@site_project_id", projectId.ProjectId.Primitive.Value);
                    command.Parameters.AddWithValue("@internal_id", InternalId(projectId));
                    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    return Result<PlainBool>.Ok(PlainBool.True);
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.CommandFailed(PlainString.From(nameof(ResetEnrichmentToPendingAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Command failure surfaced as Result.Err")]
    public async Task<Result<PlainBool>> MarkAsUnreadAsync(SourceProjectId projectId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    using var command = context.Connection.CreateCommand();
                    command.Transaction = context.Transaction;
                    command.CommandText = "DELETE FROM project_read_state WHERE source_id = @source_id AND site_project_id = @site_project_id;";
                    command.Parameters.AddWithValue("@source_id", projectId.Source.ToString());
                    command.Parameters.AddWithValue("@site_project_id", projectId.ProjectId.Primitive.Value);
                    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    return Result<PlainBool>.Ok(PlainBool.True);
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.CommandFailed(PlainString.From(nameof(MarkAsUnreadAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<NonNegativeInt>> CountDiscoveredSinceAsync(SourceId source, UtcTimestamp sinceUtc, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM projects WHERE source_id = @source_id AND discovered_at >= @since;";
            command.Parameters.AddWithValue("@source_id", source.ToString());
            command.Parameters.AddWithValue("@since", CanonicalTimestamp.FormatUtc(sinceUtc.Primitive));
            var count = (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? 0L);
            return Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From((int)Math.Min(count, int.MaxValue))));
        }
        catch (SqliteException ex)
        {
            return Result<NonNegativeInt>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(CountDiscoveredSinceAsync)), ex));
        }
    }

    private static readonly string SummarySelectColumns = $"""
        p.project_id, p.source_id, p.title, p.url, p.client_name, p.client_meta,
        p.publish_time_number, p.publish_time_text,
        p.proposal_count, p.proposal_count_text,
        p.description, p.budget, p.delivery_days,
        {ProjectReadStateSql.IsUnreadColumn}, p.enrichment_status, p.discovered_at, p.project_status,
        COALESCE((SELECT group_concat(name, ', ') FROM project_skills s WHERE s.project_id = p.project_id), '') AS skills_text,
        p.enriched_at
        """;

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<IReadOnlyList<ProjectSummary>>> GetByOwnerAsync(SourceId source, OwnerId ownerId, PositiveInt limit, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
#pragma warning disable S2077 // SQL interpolation splices only generated column lists and constant join fragments; every value stays a bound parameter.
            var sql = $"""
                SELECT {SummarySelectColumns}
                FROM projects p
                {ProjectReadStateSql.Join}
                WHERE p.source_id = @source_id AND p.owner_id = @owner_id
                ORDER BY p.discovered_at DESC
                LIMIT @limit;
                """;
            var internalOwnerId = _registry.ToInternalProjectId(
                new SourceProjectId(source, SiteProjectId.From(ownerId.Primitive))).Primitive.Value;
            var rows = await connection.QueryAsync<RowMaps.ProjectSummaryRow>(
                new CommandDefinition(sql, new { source_id = source.ToString(), owner_id = internalOwnerId, limit = limit.Value }, cancellationToken: cancellationToken)).ConfigureAwait(false);
#pragma warning restore S2077
            return Result<IReadOnlyList<ProjectSummary>>.Ok(rows.Select(row => row.ToSummary(_registry)).ToList());
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<ProjectSummary>>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetByOwnerAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<IReadOnlyList<ProjectSummary>>> GetRecentPageAsync(SourceId source, PositiveInt limit, NonNegativeInt offset, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
#pragma warning disable S2077 // SQL interpolation splices only generated column lists and constant join fragments; every value stays a bound parameter.
            var sql = $"""
                SELECT {SummarySelectColumns}
                FROM projects p
                {ProjectReadStateSql.Join}
                WHERE p.source_id = @source_id
                ORDER BY (p.enriched_at IS NULL) ASC, p.enriched_at DESC, p.discovered_at DESC
                LIMIT @limit OFFSET @offset;
                """;
            var rows = await connection.QueryAsync<RowMaps.ProjectSummaryRow>(
                new CommandDefinition(sql, new { source_id = source.ToString(), limit = limit.Value, offset = offset.Value }, cancellationToken: cancellationToken)).ConfigureAwait(false);
#pragma warning restore S2077
            return Result<IReadOnlyList<ProjectSummary>>.Ok(rows.Select(row => row.ToSummary(_registry)).ToList());
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<ProjectSummary>>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetRecentPageAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<NonNegativeInt>.Err")]
    public async Task<Result<NonNegativeInt>> DeleteByProjectIdRangeAsync(SourceId source, SiteProjectId minSiteProjectId, SiteProjectId maxSiteProjectId, CancellationToken cancellationToken = default)
    {
        try
        {
            long minId = minSiteProjectId.Primitive.Value;
            long maxId = maxSiteProjectId.Primitive.Value;
            return await _connectionFactory.GetWriteBarrier()
                .ExecuteImmediateAsync(async (context, ct) =>
                {
                    SqliteConnection connection = context.Connection;
                    SqliteTransaction? transaction = context.Transaction;

                    using (var deleteAssetsCommand = connection.CreateCommand())
                    {
                        deleteAssetsCommand.Transaction = transaction;
                        deleteAssetsCommand.CommandText = """
                            DELETE FROM assets
                            WHERE project_id IN (SELECT project_id FROM projects WHERE source_id = @source AND site_project_id BETWEEN @min_id AND @max_id);
                            """;
                        deleteAssetsCommand.Parameters.AddWithValue("@source", source.ToString());
                        deleteAssetsCommand.Parameters.AddWithValue("@min_id", minId);
                        deleteAssetsCommand.Parameters.AddWithValue("@max_id", maxId);
                        await deleteAssetsCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    using (var deleteSkillsCommand = connection.CreateCommand())
                    {
                        deleteSkillsCommand.Transaction = transaction;
                        deleteSkillsCommand.CommandText = """
                            DELETE FROM project_skills
                            WHERE project_id IN (SELECT project_id FROM projects WHERE source_id = @source AND site_project_id BETWEEN @min_id AND @max_id);
                            """;
                        deleteSkillsCommand.Parameters.AddWithValue("@source", source.ToString());
                        deleteSkillsCommand.Parameters.AddWithValue("@min_id", minId);
                        deleteSkillsCommand.Parameters.AddWithValue("@max_id", maxId);
                        await deleteSkillsCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    using (var deleteFtsCommand = connection.CreateCommand())
                    {
                        deleteFtsCommand.Transaction = transaction;
                        deleteFtsCommand.CommandText = """
                            DELETE FROM projects_fts
                            WHERE project_id IN (SELECT project_id FROM projects WHERE source_id = @source AND site_project_id BETWEEN @min_id AND @max_id);
                            """;
                        deleteFtsCommand.Parameters.AddWithValue("@source", source.ToString());
                        deleteFtsCommand.Parameters.AddWithValue("@min_id", minId);
                        deleteFtsCommand.Parameters.AddWithValue("@max_id", maxId);
                        await deleteFtsCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    using (var deleteReadStateCommand = connection.CreateCommand())
                    {
                        deleteReadStateCommand.Transaction = transaction;
                        deleteReadStateCommand.CommandText = """
                            DELETE FROM project_read_state
                            WHERE source_id = @source AND site_project_id BETWEEN @min_id AND @max_id;
                            """;
                        deleteReadStateCommand.Parameters.AddWithValue("@source", source.ToString());
                        deleteReadStateCommand.Parameters.AddWithValue("@min_id", minId);
                        deleteReadStateCommand.Parameters.AddWithValue("@max_id", maxId);
                        await deleteReadStateCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    int rowsAffected;
                    using (var deleteProjectsCommand = connection.CreateCommand())
                    {
                        deleteProjectsCommand.Transaction = transaction;
                        deleteProjectsCommand.CommandText = "DELETE FROM projects WHERE source_id = @source AND site_project_id BETWEEN @min_id AND @max_id;";
                        deleteProjectsCommand.Parameters.AddWithValue("@source", source.ToString());
                        deleteProjectsCommand.Parameters.AddWithValue("@min_id", minId);
                        deleteProjectsCommand.Parameters.AddWithValue("@max_id", maxId);
                        rowsAffected = await deleteProjectsCommand.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                    }

                    return Result<NonNegativeInt>.Ok(NonNegativeInt.From(PlainInt.From(Math.Max(0, rowsAffected))));
                }, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            return Result<NonNegativeInt>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(DeleteByProjectIdRangeAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<IReadOnlyList<ProjectDetails>>> GetAllDetailsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            var results = new List<ProjectDetails>();
            var projectMap = new Dictionary<long, ProjectDetails>();

            const string detailsSql = """
                    SELECT p.project_id, p.source_id, p.title, p.url, p.description, p.budget, p.project_type,
                           p.renewal_period, p.delivery_days,
                           p.enrichment_status, p.enriched_at, p.enrichment_error, p.enrichment_error_at, p.project_status,
                           p.publish_time_number, p.publish_time_text,
                           p.proposal_count, p.proposal_count_text, p.discovered_at, p.executor_name,
                           p.client_meta,
                           p.budget_shape, p.budget_min, p.budget_max, p.budget_currency,
                           p.duration_shape, p.client_identity_state, p.bronze_synced_at_utc,
                           o.owner_id, o.name, o.profile_url, o.avatar_url, o.rating,
                           o.completed_projects_count, o.hiring_rate_percent,
                           o.registered_at, o.open_projects_count, o.in_progress_projects_count,
                           o.ongoing_communications_count
                    FROM projects p
                    LEFT JOIN owners o ON o.owner_id = p.owner_id AND o.source_id = p.source_id;
                    """;

            var rows = await connection.QueryAsync<RowMaps.ProjectDetailsRow>(
                new CommandDefinition(detailsSql, cancellationToken: cancellationToken)).ConfigureAwait(false);
            foreach (var row in rows)
            {
                var details = row.ToDetails(_registry);
                results.Add(details);
                // Batch fetches below join on the internal row id, which is what child tables store.
                projectMap[row.project_id] = details;
            }

            if (results.Count > 0)
            {
                // Batch fetch skills and attachments in single queries to avoid N+1 queries
                var skillRows = await connection.QueryAsync<RowMaps.SkillRow>(
                    new CommandDefinition("SELECT project_id, name, url FROM project_skills;",
                        cancellationToken: cancellationToken)).ConfigureAwait(false);
                foreach (var skillRow in skillRows)
                {
                    if (projectMap.TryGetValue(skillRow.project_id, out var details))
                    {
                        details.Skills.Add(new ProjectSkill
                        {
                            Name = SkillName.From(PlainString.From(skillRow.name)),
                            Url = HttpUrl.TryFrom(PlainString.From(skillRow.url), out var skillUrl) ? skillUrl : null,
                        });
                    }
                }

                var assetRows = await connection.QueryAsync<RowMaps.AssetRow>(
                    new CommandDefinition("""
                        SELECT asset_id, project_id, file_name, url, raw_url, local_path, size_bytes,
                               extension, requires_auth, size_text
                        FROM assets;
                        """, cancellationToken: cancellationToken)).ConfigureAwait(false);
                foreach (var assetRow in assetRows)
                {
                    var asset = assetRow.ToAsset();
                    if (projectMap.TryGetValue(asset.ProjectId.Primitive.Value, out var details))
                    {
                        details.Attachments.Add(asset);
                    }
                }

                // v15 attribute layer (ADR-0022), batch-loaded: project rows key on
                // project_id directly; owner rows resolve through each project's
                // (source_id, owner_id) pair, so an owner's attributes land on every
                // project that owner posted.
                var attributeRows = await connection.QueryAsync<RowMaps.AttributeValueRow>(
                    new CommandDefinition("""
                        SELECT project_id, attribute_key, section, ordinal, raw_value, normalized_value, value_kind, unit
                        FROM project_attributes
                        ORDER BY project_id, attribute_key, ordinal;
                        """, cancellationToken: cancellationToken)).ConfigureAwait(false);
                foreach (var attributeRow in attributeRows)
                {
                    if (attributeRow.ToAttribute() is { } attribute
                        && projectMap.TryGetValue(attributeRow.project_id, out var details))
                    {
                        details.Attributes.Add(attribute);
                    }
                }

                var ownerAttributeRows = await connection.QueryAsync<RowMaps.AttributeValueRow>(
                    new CommandDefinition("""
                        SELECT p.project_id, a.attribute_key, a.section, a.ordinal,
                               a.raw_value, a.normalized_value, a.value_kind, a.unit
                        FROM owner_attributes a
                        JOIN projects p ON p.owner_id = a.owner_id AND p.source_id = a.source_id
                        ORDER BY p.project_id, a.attribute_key, a.ordinal;
                        """, cancellationToken: cancellationToken)).ConfigureAwait(false);
                var seenOwnerAttributes = new HashSet<(long ProjectId, string Key, int Ordinal)>();
                foreach (var attributeRow in ownerAttributeRows)
                {
                    if (attributeRow.ToAttribute() is { } attribute
                        && projectMap.TryGetValue(attributeRow.project_id, out var details)
                        && seenOwnerAttributes.Add((attributeRow.project_id, attributeRow.attribute_key, attributeRow.ordinal)))
                    {
                        details.Owner.Attributes.Add(attribute);
                    }
                }
            }

            return Result<IReadOnlyList<ProjectDetails>>.Ok(results);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<ProjectDetails>>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetAllDetailsAsync)), ex));
        }
    }

}
