using System.Runtime.CompilerServices;
using Dapper;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Medallion;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Elharefa.Persistence;

/// <summary>
/// Elharefa Bronze store (ADR-0023): persists discovery summaries and enriched
/// details into the source-owned <c>elharefa_*</c> tables inside the caller's
/// <see cref="DbWriteContext"/> transaction. Native API facts that have no
/// canonical column (enum codes, raw currency code, permalink, payload hash)
/// are recovered from the lossless <see cref="ProjectDetails.Attributes"/>
/// rows the parser emits — Bronze never invents data the parser did not see.
/// </summary>
public sealed class ElharefaBronzeStore : ISourceBronzeStore
{
    /// <inheritdoc />
    public SourceId Source => ElharefaSource.Instance.Id;

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Bronze summary upsert failure surfaced as Result.Err")]
    public async Task<Result<PlainBool>> UpsertSummaryAsync(
        ProjectSummary summary,
        DbWriteContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var command = context.Connection.CreateCommand();
            command.Transaction = context.Transaction;
            command.CommandText = """
                INSERT INTO elharefa_projects
                    (site_project_id, title, url, client_name, client_meta,
                     publish_time_number, publish_time_text, proposal_count, proposal_count_text,
                     budget, delivery_days, project_status,
                     enrichment_status, discovered_at_utc)
                VALUES
                    (@site_project_id, @title, @url, @client_name, @client_meta,
                     @publish_time_number, @publish_time_text, @proposal_count, @proposal_count_text,
                     @budget, @delivery_days, @project_status,
                     @enrichment_status, @discovered_at_utc)
                ON CONFLICT(site_project_id) DO UPDATE SET
                    title = excluded.title,
                    url = excluded.url,
                    client_name = COALESCE(NULLIF(excluded.client_name, ''), elharefa_projects.client_name),
                    client_meta = COALESCE(excluded.client_meta, elharefa_projects.client_meta),
                    publish_time_number = CASE WHEN excluded.publish_time_number = 0
                        THEN elharefa_projects.publish_time_number ELSE excluded.publish_time_number END,
                    publish_time_text = CASE WHEN excluded.publish_time_text = ''
                        THEN elharefa_projects.publish_time_text ELSE excluded.publish_time_text END,
                    proposal_count = CASE WHEN excluded.proposal_count = 0
                        THEN elharefa_projects.proposal_count ELSE excluded.proposal_count END,
                    proposal_count_text = CASE WHEN excluded.proposal_count_text = ''
                        THEN elharefa_projects.proposal_count_text ELSE excluded.proposal_count_text END,
                    budget = COALESCE(excluded.budget, elharefa_projects.budget),
                    delivery_days = COALESCE(excluded.delivery_days, elharefa_projects.delivery_days),
                    project_status = COALESCE(excluded.project_status, elharefa_projects.project_status),
                    enrichment_status = excluded.enrichment_status,
                    discovered_at_utc = elharefa_projects.discovered_at_utc;
                """;
            AddSummaryParameters(command, summary);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(
                PlainString.From(nameof(UpsertSummaryAsync)), ex));
        }
    }

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Bronze details upsert failure surfaced as Result.Err")]
    public async Task<Result<PlainBool>> UpsertDetailsAsync(
        ProjectDetails details,
        DbWriteContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using (var command = context.Connection.CreateCommand())
            {
                command.Transaction = context.Transaction;
                command.CommandText = """
                    INSERT INTO elharefa_projects
                        (site_project_id, perma_link, title, url, description,
                         budget_state, budget_from, budget_to, currency_code,
                         job_type_code, category_code, experience_code, commitment_code,
                         duration_code, status_code, total_proposals,
                         deadline_at_utc, created_at_utc, last_modified_at_utc,
                         owner_key, owner_name, owner_country, owner_total_rating,
                         owner_total_reviews, owner_completed_projects,
                         delivery_days, project_type, renewal_period, project_status,
                         client_meta, executor_name, proposal_count, proposal_count_text,
                         publish_time_number, publish_time_text, client_name, budget,
                         enrichment_status, discovered_at_utc, enriched_at_utc, payload_hash)
                    VALUES
                        (@site_project_id, @perma_link, @title, @url, @description,
                         @budget_state, @budget_from, @budget_to, @currency_code,
                         @job_type_code, @category_code, @experience_code, @commitment_code,
                         @duration_code, @status_code, @total_proposals,
                         @deadline_at_utc, @created_at_utc, @last_modified_at_utc,
                         @owner_key, @owner_name, @owner_country, @owner_total_rating,
                         @owner_total_reviews, @owner_completed_projects,
                         @delivery_days, @project_type, @renewal_period, @project_status,
                         @client_meta, @executor_name, @proposal_count, @proposal_count_text,
                         @publish_time_number, @publish_time_text, @client_name, @budget,
                         @enrichment_status, @discovered_at_utc, @enriched_at_utc, @payload_hash)
                    ON CONFLICT(site_project_id) DO UPDATE SET
                        perma_link = COALESCE(excluded.perma_link, elharefa_projects.perma_link),
                        title = excluded.title,
                        url = excluded.url,
                        description = COALESCE(excluded.description, elharefa_projects.description),
                        budget_state = excluded.budget_state,
                        budget_from = excluded.budget_from,
                        budget_to = excluded.budget_to,
                        currency_code = excluded.currency_code,
                        job_type_code = excluded.job_type_code,
                        category_code = excluded.category_code,
                        experience_code = excluded.experience_code,
                        commitment_code = excluded.commitment_code,
                        duration_code = excluded.duration_code,
                        status_code = excluded.status_code,
                        total_proposals = excluded.total_proposals,
                        deadline_at_utc = excluded.deadline_at_utc,
                        created_at_utc = excluded.created_at_utc,
                        last_modified_at_utc = excluded.last_modified_at_utc,
                        owner_key = COALESCE(excluded.owner_key, elharefa_projects.owner_key),
                        owner_name = COALESCE(excluded.owner_name, elharefa_projects.owner_name),
                        owner_country = COALESCE(excluded.owner_country, elharefa_projects.owner_country),
                        owner_total_rating = excluded.owner_total_rating,
                        owner_total_reviews = excluded.owner_total_reviews,
                        owner_completed_projects = excluded.owner_completed_projects,
                        delivery_days = excluded.delivery_days,
                        project_type = excluded.project_type,
                        renewal_period = excluded.renewal_period,
                        project_status = excluded.project_status,
                        client_meta = excluded.client_meta,
                        executor_name = excluded.executor_name,
                        proposal_count = excluded.proposal_count,
                        proposal_count_text = excluded.proposal_count_text,
                        publish_time_number = excluded.publish_time_number,
                        publish_time_text = excluded.publish_time_text,
                        client_name = excluded.client_name,
                        budget = excluded.budget,
                        enrichment_status = excluded.enrichment_status,
                        discovered_at_utc = elharefa_projects.discovered_at_utc,
                        enriched_at_utc = excluded.enriched_at_utc,
                        payload_hash = excluded.payload_hash;
                    """;
                AddDetailsParameters(command, details);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await ReplaceChildrenAsync(details, context, cancellationToken).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(
                PlainString.From(nameof(UpsertDetailsAsync)), ex));
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<BronzeProjectSnapshot> StreamAllAsync(
        SqliteConnection connection,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var rows = await connection.QueryAsync<ElharefaProjectRow>(new CommandDefinition(
            "SELECT * FROM elharefa_projects ORDER BY site_project_id;",
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var details = string.Equals(row.enrichment_status, "Enriched", StringComparison.Ordinal) ? await LoadDetailsAsync(connection, row, cancellationToken).ConfigureAwait(false) : null;
            var summary = details is null ? LoadSummary(row) : null;
            yield return new ElharefaBronzeSnapshot
            {
                Source = Source,
                ProjectId = SiteProjectId.From(PlainLong.From(row.site_project_id)),
                Details = details,
                Summary = summary,
                BudgetState = row.budget_state,
                BudgetFrom = row.budget_from,
                BudgetTo = row.budget_to,
                CurrencyCode = row.currency_code,
                JobTypeCode = row.job_type_code,
                DurationCode = row.duration_code,
                StatusCode = row.status_code,
                PermaLink = row.perma_link,
                OwnerKey = row.owner_key,
                DeadlineAtUtc = row.deadline_at_utc,
                CreatedAtUtc = row.created_at_utc,
                PayloadHash = row.payload_hash,
            };
        }
    }

    // ── Parameter mapping ──────────────────────────────────────────────────

    private static void AddSummaryParameters(SqliteCommand command, ProjectSummary summary)
    {
        command.Parameters.AddWithValue("@site_project_id", summary.ProjectId.Primitive.Value);
        command.Parameters.AddWithValue("@title", summary.Title.Primitive.Value);
        command.Parameters.AddWithValue("@url", summary.Url.Primitive.Value);
        command.Parameters.AddWithValue("@client_name", summary.ClientName.IsNullOrWhiteSpace ? DBNull.Value : summary.ClientName.Value);
        command.Parameters.AddWithValue("@client_meta", summary.ClientMeta is null ? DBNull.Value : summary.ClientMeta.Value.Primitive.Value);
        command.Parameters.AddWithValue("@publish_time_number", summary.PublishTimeNumber.Value);
        command.Parameters.AddWithValue("@publish_time_text", summary.PublishTimeText.Value);
        command.Parameters.AddWithValue("@proposal_count", summary.ProposalCount.Primitive.Value);
        command.Parameters.AddWithValue("@proposal_count_text", summary.ProposalCountText.Value);
        command.Parameters.AddWithValue("@budget", summary.Budget is null ? DBNull.Value : summary.Budget.Value.Primitive.Value);
        command.Parameters.AddWithValue("@delivery_days", summary.DeliveryDays is null ? DBNull.Value : summary.DeliveryDays.Value.Primitive.Value);
        command.Parameters.AddWithValue("@project_status", summary.ProjectStatus is null ? DBNull.Value : summary.ProjectStatus.Value.Primitive.Value);
        command.Parameters.AddWithValue("@enrichment_status", summary.EnrichmentStatus.ToString());
        command.Parameters.AddWithValue("@discovered_at_utc", summary.DiscoveredAt != default
            ? CanonicalTimestamp.FormatUtc(summary.DiscoveredAt.Primitive)
            : CanonicalTimestamp.NowUtcIso());
    }

    private static void AddDetailsParameters(SqliteCommand command, ProjectDetails details)
    {
        var siteId = details.ProjectId.Primitive.Value;
        command.Parameters.AddWithValue("@site_project_id", siteId);
        command.Parameters.AddWithValue("@perma_link", Attr(details, "perma_link") ?? Attr(details, "job_slug") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@title", details.Title.Primitive.Value);
        command.Parameters.AddWithValue("@url", details.Url.Primitive.Value);
        command.Parameters.AddWithValue("@description", details.Description.Value);
        command.Parameters.AddWithValue("@budget_state", details.BudgetShape?.ToWire().Value ?? "unknown");
        command.Parameters.AddWithValue("@budget_from", details.BudgetMin is null ? DBNull.Value : details.BudgetMin.Value.Value);
        command.Parameters.AddWithValue("@budget_to", details.BudgetMax is null ? DBNull.Value : details.BudgetMax.Value.Value);
        // Bronze preserves raw upstream currency_code losslessly even when Silver
        // BudgetCurrency is NULL (e.g. 0/0 unset budgets).
        int? rawCurrencyCode = IntAttr(details, "currency")
            ?? (details.BudgetCurrency is { } bc ? CurrencyCodeFor(bc) : null);
        command.Parameters.AddWithValue("@currency_code", rawCurrencyCode ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@job_type_code", IntAttr(details, "job_type") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@category_code", IntAttr(details, "category") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@experience_code", IntAttr(details, "experience") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@commitment_code", IntAttr(details, "commitment") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@duration_code", IntAttr(details, "duration") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@status_code", IntAttr(details, "status") ?? (object)DBNull.Value);
        // Prefer explicit attribute when present; otherwise mirror canonical ProposalCount
        // when the API reported a value (ProposalCountText is non-empty).
        int? rawTotalProposals = IntAttr(details, "total_proposals")
            ?? (details.ProposalCountText.IsNullOrWhiteSpace ? null : details.ProposalCount.Primitive.Value);
        command.Parameters.AddWithValue("@total_proposals", rawTotalProposals ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@deadline_at_utc", Attr(details, "deadline") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@created_at_utc", Attr(details, "created") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@last_modified_at_utc", Attr(details, "last_modified") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@owner_key", Attr(details, "owner_key") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@owner_name", OwnerName(details) ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@owner_country", Attr(details, "owner_country") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@owner_total_rating", DecimalAttr(details, "total_rating", owner: true) ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@owner_total_reviews", IntAttr(details, "total_reviews", owner: true) ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@owner_completed_projects", IntAttr(details, "completed_projects", owner: true) ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@delivery_days", details.DeliveryDays is null ? DBNull.Value : details.DeliveryDays.Value.Primitive.Value);
        command.Parameters.AddWithValue("@project_type", details.ProjectType is null ? DBNull.Value : details.ProjectType.Value.Primitive.Value);
        command.Parameters.AddWithValue("@renewal_period", details.RenewalPeriod is null ? DBNull.Value : details.RenewalPeriod.Value.Primitive.Value);
        command.Parameters.AddWithValue("@project_status", details.ProjectStatus is null ? DBNull.Value : details.ProjectStatus.Value.Primitive.Value);
        command.Parameters.AddWithValue("@client_meta", details.ClientMeta is null ? DBNull.Value : details.ClientMeta.Value.Primitive.Value);
        command.Parameters.AddWithValue("@executor_name", details.ExecutorName is null ? DBNull.Value : details.ExecutorName.Value.Primitive.Value);
        command.Parameters.AddWithValue("@proposal_count", details.ProposalCount.Primitive.Value);
        command.Parameters.AddWithValue("@proposal_count_text", details.ProposalCountText.Value);
        command.Parameters.AddWithValue("@publish_time_number", details.PublishTimeNumber.Value);
        command.Parameters.AddWithValue("@publish_time_text", details.PublishTimeText.Value);
        command.Parameters.AddWithValue("@client_name", details.Owner.Name.IsNullOrWhiteSpace ? DBNull.Value : details.Owner.Name.Value);
        command.Parameters.AddWithValue("@budget", details.Budget is null ? DBNull.Value : details.Budget.Value.Primitive.Value);
        command.Parameters.AddWithValue("@enrichment_status", details.EnrichmentStatus.ToString());
        command.Parameters.AddWithValue("@discovered_at_utc", details.DiscoveredAt != default
            ? CanonicalTimestamp.FormatUtc(details.DiscoveredAt.Primitive)
            : CanonicalTimestamp.NowUtcIso());
        command.Parameters.AddWithValue("@enriched_at_utc", details.EnrichedAt is null ? DBNull.Value : CanonicalTimestamp.FormatUtc(details.EnrichedAt.Value.Primitive));
        command.Parameters.AddWithValue("@payload_hash", PayloadHash(details, siteId));
    }

    private static async Task ReplaceChildrenAsync(
        ProjectDetails details,
        DbWriteContext context,
        CancellationToken cancellationToken)
    {
        var siteId = details.ProjectId.Primitive.Value;
        foreach (var sql in new[]
        {
            "DELETE FROM elharefa_project_skills WHERE site_project_id = @id;",
            "DELETE FROM elharefa_project_attachments WHERE site_project_id = @id;",
            "DELETE FROM elharefa_project_attributes WHERE site_project_id = @id;",
            "DELETE FROM elharefa_owner_attributes WHERE owner_key = @owner_key;",
        })
        {
            using var del = context.Connection.CreateCommand();
            del.Transaction = context.Transaction;
            del.CommandText = sql;
            del.Parameters.AddWithValue("@id", siteId);
            del.Parameters.AddWithValue("@owner_key", Attr(details, "owner_key") ?? string.Empty);
            await del.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var ordinal = 0;
        foreach (var skill in details.Skills)
        {
            using var ins = context.Connection.CreateCommand();
            ins.Transaction = context.Transaction;
            ins.CommandText = """
                INSERT INTO elharefa_project_skills (site_project_id, ordinal, name, url)
                VALUES (@id, @ordinal, @name, @url);
                """;
            ins.Parameters.AddWithValue("@id", siteId);
            ins.Parameters.AddWithValue("@ordinal", ordinal++);
            ins.Parameters.AddWithValue("@name", skill.Name.Primitive.Value);
            ins.Parameters.AddWithValue("@url", skill.Url is { } su ? su.Primitive.Value : DBNull.Value);
            await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        ordinal = 0;
        foreach (var asset in details.Attachments)
        {
            using var ins = context.Connection.CreateCommand();
            ins.Transaction = context.Transaction;
            ins.CommandText = """
                INSERT INTO elharefa_project_attachments
                    (site_project_id, ordinal, file_name, url, raw_url, requires_auth, size_text)
                VALUES (@id, @ordinal, @file_name, @url, @raw_url, @requires_auth, @size_text);
                """;
            ins.Parameters.AddWithValue("@id", siteId);
            ins.Parameters.AddWithValue("@ordinal", ordinal++);
            ins.Parameters.AddWithValue("@file_name", asset.FileName.Value);
            ins.Parameters.AddWithValue("@url", asset.Url is { } au ? au.Primitive.Value : DBNull.Value);
            ins.Parameters.AddWithValue("@raw_url", asset.RawUrl is { } ar ? ar.Value : DBNull.Value);
            ins.Parameters.AddWithValue("@requires_auth", asset.RequiresAuth.Value ? 1 : 0);
            ins.Parameters.AddWithValue("@size_text", asset.SizeText is { } st ? st.Value : DBNull.Value);
            await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await InsertAttributesAsync(details.Attributes, siteId, context, cancellationToken).ConfigureAwait(false);
        var ownerKey = Attr(details, "owner_key");
        if (ownerKey is not null)
        {
            await InsertAttributesAsync(details.Owner.Attributes, ownerKey, context, cancellationToken, owner: true).ConfigureAwait(false);
        }
    }

    private static async Task InsertAttributesAsync(
        IReadOnlyList<ScrapedAttributeValue> attributes,
        object keyValue,
        DbWriteContext context,
        CancellationToken cancellationToken,
        bool owner = false)
    {
        var insertSql = owner
            ? """
              INSERT INTO elharefa_owner_attributes
                  (owner_key, attribute_key, section, ordinal, raw_value, normalized_value, value_kind, unit)
              VALUES (@key, @attribute_key, @section, @ordinal, @raw_value, @normalized_value, @value_kind, @unit);
              """
            : """
              INSERT INTO elharefa_project_attributes
                  (site_project_id, attribute_key, section, ordinal, raw_value, normalized_value, value_kind, unit)
              VALUES (@key, @attribute_key, @section, @ordinal, @raw_value, @normalized_value, @value_kind, @unit);
              """;
        foreach (var attribute in attributes)
        {
            using var ins = context.Connection.CreateCommand();
            ins.Transaction = context.Transaction;
            ins.CommandText = insertSql;
            ins.Parameters.AddWithValue("@key", keyValue);
            ins.Parameters.AddWithValue("@attribute_key", attribute.Key.ToString());
            ins.Parameters.AddWithValue("@section", attribute.Section.ToWire().Value);
            ins.Parameters.AddWithValue("@ordinal", attribute.Ordinal.Value);
            ins.Parameters.AddWithValue("@raw_value", attribute.RawValue is null ? DBNull.Value : attribute.RawValue.Value.Value);
            ins.Parameters.AddWithValue("@normalized_value", attribute.NormalizedValue is null ? DBNull.Value : attribute.NormalizedValue.Value.Value);
            ins.Parameters.AddWithValue("@value_kind", attribute.ValueKind.ToWire().Value);
            ins.Parameters.AddWithValue("@unit", attribute.Unit is null ? DBNull.Value : attribute.Unit.Value.Value);
            await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    // ── Attribute extraction helpers (native facts live in Attributes) ─────

    private static string? Attr(ProjectDetails details, string key, bool owner = false) =>
        (owner ? details.Owner.Attributes : details.Attributes)
            .FirstOrDefault(a => string.Equals(a.Key.ToString(), key, StringComparison.Ordinal))
            is { } a
            ? a.NormalizedValue?.Value ?? a.RawValue?.Value
            : null;

    private static int? IntAttr(ProjectDetails details, string key, bool owner = false) =>
        int.TryParse(Attr(details, key, owner), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    private static decimal? DecimalAttr(ProjectDetails details, string key, bool owner = false) =>
        decimal.TryParse(Attr(details, key, owner), System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    private static string? OwnerName(ProjectDetails details) =>
        details.Owner.Name.IsNullOrWhiteSpace ? null : details.Owner.Name.Value;

    private static int? CurrencyCodeFor(CurrencyIso currency) => currency.AsPlain().Value switch
    {
        "EGP" => 1,
        "USD" => 2,
        "SAR" => 3,
        "AED" => 4,
        _ => null,
    };

    private static string PayloadHash(ProjectDetails details, long siteId)
    {
        var skills = string.Join(",", details.Skills.Select(s => s.Name.Primitive.Value));
        var attachments = string.Join(",", details.Attachments.Select(a => a.FileName.Value));
        var raw = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{siteId}|{details.Title.Primitive.Value}|{details.Url.Primitive.Value}|{details.Description.Value}|{details.Budget?.Primitive.Value}|{details.ProjectType?.Primitive.Value}|{details.ProjectStatus?.Primitive.Value}|{details.DeliveryDays?.Primitive.Value}|{details.RenewalPeriod?.Primitive.Value}|{details.ProposalCount.Primitive.Value}|{Attr(details, "currency")}|{skills}|{attachments}");
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
    }

    // ── Row → snapshot rebuild ─────────────────────────────────────────────

    private static ProjectSummary LoadSummary(ElharefaProjectRow row) => new()
    {
        Source = ElharefaSource.Instance.Id,
        ProjectId = SiteProjectId.From(PlainLong.From(row.site_project_id)),
        Title = ProjectTitle.From(PlainString.From(row.title)),
        Url = ProjectUrl.From(PlainString.From(row.url)),
        ClientName = row.client_name is { } cn ? PlainString.From(cn) : PlainString.Empty,
        ClientMeta = row.client_meta is { } cm ? ClientMetaText.From(PlainString.From(cm)) : null,
        PublishTimeNumber = row.publish_time_number is { } ptn ? NonNegativeInt.From(PlainInt.From(ptn)) : default,
        PublishTimeText = row.publish_time_text is { } pts ? PlainString.From(pts) : PlainString.Empty,
        ProposalCount = row.proposal_count is { } pc ? ProposalCount.From(PlainInt.From(pc)) : default,
        ProposalCountText = row.proposal_count_text is { } pct ? PlainString.From(pct) : PlainString.Empty,
        Budget = row.budget is { } b ? BudgetText.From(PlainString.From(b)) : null,
        DeliveryDays = row.delivery_days is { } dd ? DurationDays.From(PlainInt.From(dd)) : null,
        ProjectStatus = row.project_status is { } ps ? ProjectStatusText.From(PlainString.From(ps)) : null,
        EnrichmentStatus = EnumPrimitives.TryParseOrDefault(PlainString.From(row.enrichment_status), EnrichmentStatus.Pending),
        DiscoveredAt = ParseUtc(row.discovered_at_utc) ?? UtcTimestamp.Now(),
    };

    private static async Task<ProjectDetails> LoadDetailsAsync(
        SqliteConnection connection,
        ElharefaProjectRow row,
        CancellationToken cancellationToken)
    {
        var siteId = SiteProjectId.From(PlainLong.From(row.site_project_id));
        var details = new ProjectDetails
        {
            Source = ElharefaSource.Instance.Id,
            ProjectId = siteId,
            Title = ProjectTitle.From(PlainString.From(row.title)),
            Url = ProjectUrl.From(PlainString.From(row.url)),
            Description = row.description is { } d ? PlainString.From(d) : PlainString.Empty,
            Budget = row.budget is { } b ? BudgetText.From(PlainString.From(b)) : null,
            ProjectType = row.project_type is { } pt ? ProjectTypeText.From(PlainString.From(pt)) : null,
            RenewalPeriod = row.renewal_period is { } rp ? RenewalPeriodText.From(PlainString.From(rp)) : null,
            DeliveryDays = row.delivery_days is { } dd ? DurationDays.From(PlainInt.From(dd)) : null,
            ProjectStatus = row.project_status is { } ps ? ProjectStatusText.From(PlainString.From(ps)) : null,
            ClientMeta = row.client_meta is { } cm ? ClientMetaText.From(PlainString.From(cm)) : null,
            ExecutorName = row.executor_name is { } ex ? PersonName.From(PlainString.From(ex)) : null,
            PublishTimeNumber = row.publish_time_number is { } ptn ? NonNegativeInt.From(PlainInt.From(ptn)) : default,
            PublishTimeText = row.publish_time_text is { } pts ? PlainString.From(pts) : PlainString.Empty,
            ProposalCount = row.proposal_count is { } pc ? ProposalCount.From(PlainInt.From(pc)) : default,
            ProposalCountText = row.proposal_count_text is { } pct ? PlainString.From(pct) : PlainString.Empty,
            Skills = await LoadSkillsAsync(connection, row.site_project_id, cancellationToken).ConfigureAwait(false),
            Attachments = await LoadAttachmentsAsync(connection, row.site_project_id, cancellationToken).ConfigureAwait(false),
            Attributes = await LoadAttributesAsync(connection, row.site_project_id, cancellationToken).ConfigureAwait(false),
            Owner = await LoadOwnerAsync(connection, row, cancellationToken).ConfigureAwait(false),
            EnrichmentStatus = EnumPrimitives.TryParseOrDefault(PlainString.From(row.enrichment_status), EnrichmentStatus.Enriched),
            DiscoveredAt = ParseUtc(row.discovered_at_utc) ?? UtcTimestamp.Now(),
            EnrichedAt = ParseUtc(row.enriched_at_utc),
        };
        return details;
    }

    private static UtcTimestamp? ParseUtc(string? value) =>
        value is { } v && UtcTimestamp.TryParse(PlainString.From(v), out var ts) ? ts : null;

    private static async Task<List<ProjectSkill>> LoadSkillsAsync(
        SqliteConnection connection, long siteId, CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<SkillRow>(new CommandDefinition(
            "SELECT ordinal, name, url FROM elharefa_project_skills WHERE site_project_id = @id ORDER BY ordinal;",
            new { id = siteId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(r => new ProjectSkill
        {
            Name = SkillName.From(PlainString.From(r.name)),
            Url = r.url is { } u && HttpUrl.TryFrom(PlainString.From(u), out var url) ? url : null,
        }).ToList();
    }

    private static async Task<List<Asset>> LoadAttachmentsAsync(
        SqliteConnection connection, long siteId, CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<AttachmentRow>(new CommandDefinition(
            "SELECT ordinal, file_name, url, raw_url, requires_auth, size_text FROM elharefa_project_attachments WHERE site_project_id = @id ORDER BY ordinal;",
            new { id = siteId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(r => new Asset
        {
            FileName = PlainString.From(r.file_name),
            Url = r.url is { } u && HttpUrl.TryFrom(PlainString.From(u), out var url) ? url : null,
            RawUrl = r.raw_url is { } ru ? NonEmptyString.From(PlainString.From(ru)) : null,
            RequiresAuth = PlainBool.From(r.requires_auth != 0),
            SizeText = r.size_text is { } st ? NonEmptyString.From(PlainString.From(st)) : null,
        }).ToList();
    }

    private static async Task<List<ScrapedAttributeValue>> LoadAttributesAsync(
        SqliteConnection connection, long siteId, CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<AttributeRow>(new CommandDefinition(
            "SELECT attribute_key, section, ordinal, raw_value, normalized_value, value_kind, unit FROM elharefa_project_attributes WHERE site_project_id = @id ORDER BY attribute_key, ordinal;",
            new { id = siteId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        var result = new List<ScrapedAttributeValue>();
        foreach (var r in rows)
        {
            if (AttributeKey.TryFrom(PlainString.From(r.attribute_key), out var key)
                && AttributeSectionKindExtensions.TryParseWire(PlainString.From(r.section), out var section)
                && AttributeValueKindExtensions.TryParseWire(PlainString.From(r.value_kind), out var kind))
            {
                result.Add(new ScrapedAttributeValue(
                    key, section, kind,
                    NonNegativeInt.From(PlainInt.From(Math.Max(0, r.ordinal))),
                    r.raw_value is { } rv ? PlainString.From(rv) : null,
                    r.normalized_value is { } nv ? PlainString.From(nv) : null,
                    r.unit is { } un ? PlainString.From(un) : null));
            }
        }

        return result;
    }

    private static async Task<Owner> LoadOwnerAsync(
        SqliteConnection connection, ElharefaProjectRow row, CancellationToken cancellationToken)
    {
        var owner = new Owner
        {
            Source = ElharefaSource.Instance.Id,
            Name = row.owner_name is { } n ? PlainString.From(n) : PlainString.Empty,
            Rating = row.owner_total_rating is { } rating ? RatingScore.From(PlainDouble.From(rating)) : null,
        };
        if (row.owner_key is { } key && ElharefaSource.TryOwnerIdFromOwnerKey(PlainString.From(key), out var ownerId))
        {
            owner.OwnerId = ownerId;
            owner.Attributes = await LoadOwnerAttributesAsync(connection, key, cancellationToken).ConfigureAwait(false);
        }

        return owner;
    }

    private static async Task<List<ScrapedAttributeValue>> LoadOwnerAttributesAsync(
        SqliteConnection connection, string ownerKey, CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<AttributeRow>(new CommandDefinition(
            "SELECT attribute_key, section, ordinal, raw_value, normalized_value, value_kind, unit FROM elharefa_owner_attributes WHERE owner_key = @key ORDER BY attribute_key, ordinal;",
            new { key = ownerKey }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        var result = new List<ScrapedAttributeValue>();
        foreach (var r in rows)
        {
            if (AttributeKey.TryFrom(PlainString.From(r.attribute_key), out var key)
                && AttributeSectionKindExtensions.TryParseWire(PlainString.From(r.section), out var section)
                && AttributeValueKindExtensions.TryParseWire(PlainString.From(r.value_kind), out var kind))
            {
                result.Add(new ScrapedAttributeValue(
                    key, section, kind,
                    NonNegativeInt.From(PlainInt.From(Math.Max(0, r.ordinal))),
                    r.raw_value is { } rv ? PlainString.From(rv) : null,
                    r.normalized_value is { } nv ? PlainString.From(nv) : null,
                    r.unit is { } un ? PlainString.From(un) : null));
            }
        }

        return result;
    }

    // ── Dapper row shapes ──────────────────────────────────────────────────

    private sealed class ElharefaProjectRow
    {
        public long site_project_id { get; set; }
        public string? perma_link { get; set; }
        public string title { get; set; } = string.Empty;
        public string url { get; set; } = string.Empty;
        public string? description { get; set; }
        public string budget_state { get; set; } = "unknown";
        public decimal? budget_from { get; set; }
        public decimal? budget_to { get; set; }
        public int? currency_code { get; set; }
        public int? job_type_code { get; set; }
        public int? category_code { get; set; }
        public int? experience_code { get; set; }
        public int? commitment_code { get; set; }
        public int? duration_code { get; set; }
        public int? status_code { get; set; }
        public int? total_proposals { get; set; }
        public string? deadline_at_utc { get; set; }
        public string? created_at_utc { get; set; }
        public string? last_modified_at_utc { get; set; }
        public string? owner_key { get; set; }
        public string? owner_name { get; set; }
        public string? owner_country { get; set; }
        public double? owner_total_rating { get; set; }
        public int? owner_total_reviews { get; set; }
        public int? owner_completed_projects { get; set; }
        public int? delivery_days { get; set; }
        public string? project_type { get; set; }
        public string? renewal_period { get; set; }
        public string? project_status { get; set; }
        public string? client_meta { get; set; }
        public string? executor_name { get; set; }
        public int? proposal_count { get; set; }
        public string? proposal_count_text { get; set; }
        public int? publish_time_number { get; set; }
        public string? publish_time_text { get; set; }
        public string? client_name { get; set; }
        public string? budget { get; set; }
        public string enrichment_status { get; set; } = "Pending";
        public string discovered_at_utc { get; set; } = string.Empty;
        public string? enriched_at_utc { get; set; }
        public string? payload_hash { get; set; }
    }

    private sealed class SkillRow
    {
        public int ordinal { get; set; }
        public string name { get; set; } = string.Empty;
        public string? url { get; set; }
    }

    private sealed class AttachmentRow
    {
        public int ordinal { get; set; }
        public string file_name { get; set; } = string.Empty;
        public string? url { get; set; }
        public string? raw_url { get; set; }
        public int requires_auth { get; set; }
        public string? size_text { get; set; }
    }

    private sealed class AttributeRow
    {
        public string attribute_key { get; set; } = string.Empty;
        public string section { get; set; } = string.Empty;
        public int ordinal { get; set; }
        public string? raw_value { get; set; }
        public string? normalized_value { get; set; }
        public string value_kind { get; set; } = string.Empty;
        public string? unit { get; set; }
    }
}
