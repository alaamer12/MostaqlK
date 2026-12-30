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

namespace MostaqlK.Sources.Upwork.Persistence;

/// <summary>
/// Upwork Bronze store (ADR-0023): persists discovery summaries and enriched
/// details into the source-owned <c>upwork_*</c> tables inside the caller's
/// <see cref="DbWriteContext"/> transaction. Native Nuxt-payload facts that
/// have no canonical column (engagement type, budget bounds, activity
/// counters, buyer key) are recovered from the lossless
/// <see cref="ProjectDetails.Attributes"/> rows the parser emits — Bronze
/// never invents data the parser did not see.
/// </summary>
public sealed class UpworkBronzeStore : ISourceBronzeStore
{
    /// <inheritdoc />
    public SourceId Source => UpworkSource.Instance.Id;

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
                INSERT INTO upwork_jobs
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
                    client_name = COALESCE(NULLIF(excluded.client_name, ''), upwork_jobs.client_name),
                    client_meta = COALESCE(excluded.client_meta, upwork_jobs.client_meta),
                    publish_time_number = CASE WHEN excluded.publish_time_number = 0
                        THEN upwork_jobs.publish_time_number ELSE excluded.publish_time_number END,
                    publish_time_text = CASE WHEN excluded.publish_time_text = ''
                        THEN upwork_jobs.publish_time_text ELSE excluded.publish_time_text END,
                    proposal_count = CASE WHEN excluded.proposal_count = 0
                        THEN upwork_jobs.proposal_count ELSE excluded.proposal_count END,
                    proposal_count_text = CASE WHEN excluded.proposal_count_text = ''
                        THEN upwork_jobs.proposal_count_text ELSE excluded.proposal_count_text END,
                    budget = COALESCE(excluded.budget, upwork_jobs.budget),
                    delivery_days = COALESCE(excluded.delivery_days, upwork_jobs.delivery_days),
                    project_status = COALESCE(excluded.project_status, upwork_jobs.project_status),
                    enrichment_status = excluded.enrichment_status,
                    discovered_at_utc = upwork_jobs.discovered_at_utc;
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
                    INSERT INTO upwork_jobs
                        (site_project_id, title, url, description,
                         project_type, project_status, budget, delivery_days, renewal_period,
                         client_meta, executor_name, proposal_count, proposal_count_text,
                         publish_time_number, publish_time_text, client_name,
                         engagement_type_code, contractor_tier, positions_to_hire,
                         is_contract_to_hire, was_renewed, hiring_now, hide_budget,
                         duration_label, workload, category_name, category_slug, category_group,
                         budget_amount, currency_code, hourly_budget_min, hourly_budget_max,
                         hourly_budget_type, weekly_retainer_budget,
                         engagement_weeks, engagement_label,
                         deadline, start_date, delivery_date, posted_on, publish_time,
                         duration_id, job_access, last_buyer_activity,
                         total_applicants, total_hired, total_invited_to_interview,
                         unanswered_invites, invitations_sent,
                         buyer_key,
                         enrichment_status, discovered_at_utc, enriched_at_utc, payload_hash)
                    VALUES
                        (@site_project_id, @title, @url, @description,
                         @project_type, @project_status, @budget, @delivery_days, @renewal_period,
                         @client_meta, @executor_name, @proposal_count, @proposal_count_text,
                         @publish_time_number, @publish_time_text, @client_name,
                         @engagement_type_code, @contractor_tier, @positions_to_hire,
                         @is_contract_to_hire, @was_renewed, @hiring_now, @hide_budget,
                         @duration_label, @workload, @category_name, @category_slug, @category_group,
                         @budget_amount, @currency_code, @hourly_budget_min, @hourly_budget_max,
                         @hourly_budget_type, @weekly_retainer_budget,
                         @engagement_weeks, @engagement_label,
                         @deadline, @start_date, @delivery_date, @posted_on, @publish_time,
                         @duration_id, @job_access, @last_buyer_activity,
                         @total_applicants, @total_hired, @total_invited_to_interview,
                         @unanswered_invites, @invitations_sent,
                         @buyer_key,
                         @enrichment_status, @discovered_at_utc, @enriched_at_utc, @payload_hash)
                    ON CONFLICT(site_project_id) DO UPDATE SET
                        title = excluded.title,
                        url = excluded.url,
                        description = COALESCE(excluded.description, upwork_jobs.description),
                        project_type = excluded.project_type,
                        project_status = excluded.project_status,
                        budget = excluded.budget,
                        delivery_days = excluded.delivery_days,
                        renewal_period = excluded.renewal_period,
                        client_meta = excluded.client_meta,
                        executor_name = excluded.executor_name,
                        proposal_count = excluded.proposal_count,
                        proposal_count_text = excluded.proposal_count_text,
                        publish_time_number = excluded.publish_time_number,
                        publish_time_text = excluded.publish_time_text,
                        client_name = excluded.client_name,
                        engagement_type_code = excluded.engagement_type_code,
                        contractor_tier = excluded.contractor_tier,
                        positions_to_hire = excluded.positions_to_hire,
                        is_contract_to_hire = excluded.is_contract_to_hire,
                        was_renewed = excluded.was_renewed,
                        hiring_now = excluded.hiring_now,
                        hide_budget = excluded.hide_budget,
                        duration_label = excluded.duration_label,
                        workload = excluded.workload,
                        category_name = excluded.category_name,
                        category_slug = excluded.category_slug,
                        category_group = excluded.category_group,
                        budget_amount = excluded.budget_amount,
                        currency_code = excluded.currency_code,
                        hourly_budget_min = excluded.hourly_budget_min,
                        hourly_budget_max = excluded.hourly_budget_max,
                        hourly_budget_type = excluded.hourly_budget_type,
                        weekly_retainer_budget = excluded.weekly_retainer_budget,
                        engagement_weeks = excluded.engagement_weeks,
                        engagement_label = excluded.engagement_label,
                        deadline = excluded.deadline,
                        start_date = excluded.start_date,
                        delivery_date = excluded.delivery_date,
                        posted_on = excluded.posted_on,
                        publish_time = excluded.publish_time,
                        duration_id = excluded.duration_id,
                        job_access = excluded.job_access,
                        last_buyer_activity = excluded.last_buyer_activity,
                        total_applicants = excluded.total_applicants,
                        total_hired = excluded.total_hired,
                        total_invited_to_interview = excluded.total_invited_to_interview,
                        unanswered_invites = excluded.unanswered_invites,
                        invitations_sent = excluded.invitations_sent,
                        buyer_key = COALESCE(excluded.buyer_key, upwork_jobs.buyer_key),
                        enrichment_status = excluded.enrichment_status,
                        discovered_at_utc = upwork_jobs.discovered_at_utc,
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
                PlainString.From(nameof(UpworkBronzeStore.UpsertDetailsAsync)), ex));
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<BronzeProjectSnapshot> StreamAllAsync(
        SqliteConnection connection,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var rows = await connection.QueryAsync<UpworkProjectRow>(new CommandDefinition(
            "SELECT * FROM upwork_jobs ORDER BY site_project_id;",
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var details = string.Equals(row.enrichment_status, "Enriched", StringComparison.Ordinal) ? await LoadDetailsAsync(connection, row, cancellationToken).ConfigureAwait(false) : null;
            var summary = details is null ? LoadSummary(row) : null;
            yield return new UpworkBronzeSnapshot
            {
                Source = Source,
                ProjectId = SiteProjectId.From(PlainLong.From(row.site_project_id)),
                Details = details,
                Summary = summary,
                BudgetAmount = row.budget_amount is { } ba ? (decimal)ba : null,
                HourlyBudgetMin = row.hourly_budget_min is { } hm ? (decimal)hm : null,
                HourlyBudgetMax = row.hourly_budget_max is { } hx ? (decimal)hx : null,
                CurrencyCode = row.currency_code,
                EngagementWeeks = row.engagement_weeks is { } ew ? (decimal)ew : null,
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
        command.Parameters.AddWithValue("@title", details.Title.Primitive.Value);
        command.Parameters.AddWithValue("@url", details.Url.Primitive.Value);
        command.Parameters.AddWithValue("@description", details.Description.Value);
        command.Parameters.AddWithValue("@project_type", details.ProjectType is null ? DBNull.Value : details.ProjectType.Value.Primitive.Value);
        command.Parameters.AddWithValue("@project_status", details.ProjectStatus is null ? DBNull.Value : details.ProjectStatus.Value.Primitive.Value);
        command.Parameters.AddWithValue("@budget", details.Budget is null ? DBNull.Value : details.Budget.Value.Primitive.Value);
        command.Parameters.AddWithValue("@delivery_days", details.DeliveryDays is null ? DBNull.Value : details.DeliveryDays.Value.Primitive.Value);
        command.Parameters.AddWithValue("@renewal_period", details.RenewalPeriod is null ? DBNull.Value : details.RenewalPeriod.Value.Primitive.Value);
        command.Parameters.AddWithValue("@client_meta", details.ClientMeta is null ? DBNull.Value : details.ClientMeta.Value.Primitive.Value);
        command.Parameters.AddWithValue("@executor_name", details.ExecutorName is null ? DBNull.Value : details.ExecutorName.Value.Primitive.Value);
        command.Parameters.AddWithValue("@proposal_count", details.ProposalCount.Primitive.Value);
        command.Parameters.AddWithValue("@proposal_count_text", details.ProposalCountText.Value);
        command.Parameters.AddWithValue("@publish_time_number", details.PublishTimeNumber.Value);
        command.Parameters.AddWithValue("@publish_time_text", details.PublishTimeText.Value);
        command.Parameters.AddWithValue("@client_name", details.Owner.Name.IsNullOrWhiteSpace ? DBNull.Value : details.Owner.Name.Value);
        // Native payload facts (attributes are the lossless carrier).
        command.Parameters.AddWithValue("@engagement_type_code", Attr(details, "engagement_type_code") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@contractor_tier", IntAttr(details, "contractor_tier") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@positions_to_hire", IntAttr(details, "positions_to_hire") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@is_contract_to_hire", BoolAttr(details, "is_contract_to_hire") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@was_renewed", BoolAttr(details, "was_renewed") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@hiring_now", BoolAttr(details, "hiring_now") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@hide_budget", BoolAttr(details, "hide_budget") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@duration_label", Attr(details, "duration_label") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@workload", Attr(details, "workload") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@category_name", Attr(details, "category") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@category_slug", Attr(details, "category_slug") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@category_group", Attr(details, "category_group") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@budget_amount", DecimalAttr(details, "budget_amount") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@currency_code", Attr(details, "budget_currency") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@hourly_budget_min", DecimalAttr(details, "hourly_budget_min") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@hourly_budget_max", DecimalAttr(details, "hourly_budget_max") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@hourly_budget_type", Attr(details, "hourly_budget_type") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@weekly_retainer_budget", DecimalAttr(details, "weekly_retainer_budget") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@engagement_weeks", DecimalAttr(details, "engagement_duration_weeks") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@engagement_label", Attr(details, "engagement_duration_label") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@deadline", Attr(details, "deadline") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@start_date", Attr(details, "start_date") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@delivery_date", Attr(details, "delivery_date") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@posted_on", Attr(details, "posted_on") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@publish_time", Attr(details, "publish_time") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@duration_id", Attr(details, "duration_id") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@job_access", Attr(details, "job_access") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@last_buyer_activity", Attr(details, "last_buyer_activity") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@total_applicants", IntAttr(details, "total_applicants") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@total_hired", IntAttr(details, "total_hired") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@total_invited_to_interview", IntAttr(details, "total_invited_to_interview") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@unanswered_invites", IntAttr(details, "unanswered_invites") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@invitations_sent", IntAttr(details, "invitations_sent") ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("@buyer_key", Attr(details, "owner_key", owner: true) ?? (object)DBNull.Value);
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
        var buyerKey = Attr(details, "owner_key", owner: true) ?? string.Empty;
        foreach (var sql in new[]
        {
            "DELETE FROM upwork_job_skills WHERE site_project_id = @id;",
            "DELETE FROM upwork_project_attributes WHERE site_project_id = @id;",
            "DELETE FROM upwork_owner_attributes WHERE owner_key = @owner_key;",
        })
        {
            using var del = context.Connection.CreateCommand();
            del.Transaction = context.Transaction;
            del.CommandText = sql;
            del.Parameters.AddWithValue("@id", siteId);
            del.Parameters.AddWithValue("@owner_key", buyerKey);
            await del.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var ordinal = 0;
        foreach (var skill in details.Skills)
        {
            using var ins = context.Connection.CreateCommand();
            ins.Transaction = context.Transaction;
            ins.CommandText = """
                INSERT INTO upwork_job_skills (site_project_id, ordinal, name, url)
                VALUES (@id, @ordinal, @name, @url);
                """;
            ins.Parameters.AddWithValue("@id", siteId);
            ins.Parameters.AddWithValue("@ordinal", ordinal++);
            ins.Parameters.AddWithValue("@name", skill.Name.Primitive.Value);
            ins.Parameters.AddWithValue("@url", skill.Url is { } su ? su.Primitive.Value : DBNull.Value);
            await ins.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await InsertAttributesAsync(details.Attributes, siteId, context, cancellationToken).ConfigureAwait(false);
        if (buyerKey.Length > 0)
        {
            await InsertAttributesAsync(details.Owner.Attributes, buyerKey, context, cancellationToken, owner: true).ConfigureAwait(false);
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
              INSERT INTO upwork_owner_attributes
                  (owner_key, attribute_key, section, ordinal, raw_value, normalized_value, value_kind, unit)
              VALUES (@key, @attribute_key, @section, @ordinal, @raw_value, @normalized_value, @value_kind, @unit);
              """
            : """
              INSERT INTO upwork_project_attributes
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

    private static int? BoolAttr(ProjectDetails details, string key)
    {
        var raw = Attr(details, key);
        return raw is null ? null
            : raw.Equals("true", StringComparison.OrdinalIgnoreCase)
                || raw.Equals("1", StringComparison.Ordinal)
                || raw.Equals("yes", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private static string PayloadHash(ProjectDetails details, long siteId)
    {
        var skills = string.Join(",", details.Skills.Select(s => s.Name.Primitive.Value));
        var raw = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{siteId}|{details.Title.Primitive.Value}|{details.Url.Primitive.Value}|{details.Description.Value}|{details.Budget?.Primitive.Value}|{details.ProjectType?.Primitive.Value}|{details.ProjectStatus?.Primitive.Value}|{details.DeliveryDays?.Primitive.Value}|{details.RenewalPeriod?.Primitive.Value}|{details.ProposalCount.Primitive.Value}|{Attr(details, "budget_amount")}|{Attr(details, "hourly_budget_min")}|{Attr(details, "hourly_budget_max")}|{Attr(details, "budget_currency")}|{skills}");
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
    }

    // ── Row → snapshot rebuild ─────────────────────────────────────────────

    private static ProjectSummary LoadSummary(UpworkProjectRow row) => new()
    {
        Source = UpworkSource.Instance.Id,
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
        UpworkProjectRow row,
        CancellationToken cancellationToken)
    {
        var siteId = SiteProjectId.From(PlainLong.From(row.site_project_id));
        var details = new ProjectDetails
        {
            Source = UpworkSource.Instance.Id,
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
            "SELECT ordinal, name, url FROM upwork_job_skills WHERE site_project_id = @id ORDER BY ordinal;",
            new { id = siteId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(r => new ProjectSkill
        {
            Name = SkillName.From(PlainString.From(r.name)),
            Url = r.url is { } u && HttpUrl.TryFrom(PlainString.From(u), out var url) ? url : null,
        }).ToList();
    }

    private static async Task<List<ScrapedAttributeValue>> LoadAttributesAsync(
        SqliteConnection connection, long siteId, CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<AttributeRow>(new CommandDefinition(
            "SELECT attribute_key, section, ordinal, raw_value, normalized_value, value_kind, unit FROM upwork_project_attributes WHERE site_project_id = @id ORDER BY attribute_key, ordinal;",
            new { id = siteId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return LoadAttributeRows(rows);
    }

    private static List<ScrapedAttributeValue> LoadAttributeRows(IEnumerable<AttributeRow> rows)
    {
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
        SqliteConnection connection, UpworkProjectRow row, CancellationToken cancellationToken)
    {
        var owner = new Owner
        {
            Source = UpworkSource.Instance.Id,
            Name = row.client_name is { } n ? PlainString.From(n) : PlainString.Empty,
        };
        if (row.buyer_key is { } key && key.Length > 0)
        {
            owner.OwnerId = OwnerId.From(PlainLong.From(UpworkOwnerHash.Compute(key)));
            var rows = await connection.QueryAsync<AttributeRow>(new CommandDefinition(
                "SELECT attribute_key, section, ordinal, raw_value, normalized_value, value_kind, unit FROM upwork_owner_attributes WHERE owner_key = @key ORDER BY attribute_key, ordinal;",
                new { key }, cancellationToken: cancellationToken)).ConfigureAwait(false);
            owner.Attributes = LoadAttributeRows(rows);
        }

        return owner;
    }

    // ── Dapper row shapes ──────────────────────────────────────────────────

    private sealed class UpworkProjectRow
    {
        public long site_project_id { get; set; }
        public string title { get; set; } = string.Empty;
        public string url { get; set; } = string.Empty;
        public string? description { get; set; }
        public string? project_type { get; set; }
        public string? project_status { get; set; }
        public string? budget { get; set; }
        public int? delivery_days { get; set; }
        public string? renewal_period { get; set; }
        public string? client_meta { get; set; }
        public string? executor_name { get; set; }
        public int? proposal_count { get; set; }
        public string? proposal_count_text { get; set; }
        public int? publish_time_number { get; set; }
        public string? publish_time_text { get; set; }
        public string? client_name { get; set; }
        public string? engagement_type_code { get; set; }
        public int? contractor_tier { get; set; }
        public int? positions_to_hire { get; set; }
        public int? is_contract_to_hire { get; set; }
        public int? was_renewed { get; set; }
        public int? hiring_now { get; set; }
        public int? hide_budget { get; set; }
        public string? duration_label { get; set; }
        public string? workload { get; set; }
        public string? category_name { get; set; }
        public string? category_slug { get; set; }
        public string? category_group { get; set; }
        public double? budget_amount { get; set; }
        public string? currency_code { get; set; }
        public double? hourly_budget_min { get; set; }
        public double? hourly_budget_max { get; set; }
        public string? hourly_budget_type { get; set; }
        public double? weekly_retainer_budget { get; set; }
        public double? engagement_weeks { get; set; }
        public string? engagement_label { get; set; }
        public string? deadline { get; set; }
        public string? start_date { get; set; }
        public string? delivery_date { get; set; }
        public string? posted_on { get; set; }
        public string? publish_time { get; set; }
        public string? duration_id { get; set; }
        public string? job_access { get; set; }
        public string? last_buyer_activity { get; set; }
        public int? total_applicants { get; set; }
        public int? total_hired { get; set; }
        public int? total_invited_to_interview { get; set; }
        public int? unanswered_invites { get; set; }
        public int? invitations_sent { get; set; }
        public string? buyer_key { get; set; }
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
