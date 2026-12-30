using System.Globalization;
using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using static MostaqlK.Admin.Analytics.TypedArgs;

namespace MostaqlK.Admin.Analytics;

public sealed record ExportQueryDefinition(NonEmptyString Sql, IReadOnlyList<ColumnName> Columns);

public static class ExportQueryCatalog
{
    public static Result<ExportQueryDefinition> Build(AnalyticsScope scope)
    {
        var predicate = scope.ProjectPredicate(PS("p"));
        const string fixedBudgetFilter = "p.budget_shape IN ('exact', 'range') AND p.budget_mid IS NOT NULL";
        var scoreExpression = """
            (CASE WHEN p.description_word_count >= 100 THEN 20 ELSE 0 END) +
            (CASE WHEN p.budget_shape IN ('exact', 'range', 'hourly_range') AND p.budget_mid IS NOT NULL THEN 20 ELSE 0 END) +
            (CASE WHEN p.delivery_days IS NOT NULL THEN 15 ELSE 0 END) +
            (CASE WHEN p.skill_count >= 2 THEN 20 ELSE 0 END) +
            (CASE WHEN lower(p.enrichment_status) = 'enriched' THEN 15 ELSE 0 END) +
            (CASE WHEN p.owner_key IS NOT NULL THEN 10 ELSE 0 END)
            """;
        return scope.Page.ToString() switch
        {
            "overview" => Ok($"""
                SELECT p.source_id,
                       COALESCE(NULLIF(p.budget_currency_iso, ''), 'unknown') AS budget_currency_iso,
                       CAST(COUNT(*) AS BIGINT) AS projects,
                       CAST(COUNT(*) FILTER (WHERE {fixedBudgetFilter}) AS BIGINT) AS budget_known,
                       CAST(COUNT(*) FILTER (WHERE lower(p.enrichment_status) = 'enriched') AS BIGINT) AS enriched,
                       CAST(MEDIAN(p.budget_mid) FILTER (WHERE {fixedBudgetFilter}) AS DOUBLE) AS median_budget,
                       CAST(MEDIAN(p.proposal_count) AS DOUBLE) AS median_proposals
                FROM projection_projects p WHERE {predicate}
                GROUP BY p.source_id, budget_currency_iso ORDER BY p.source_id, budget_currency_iso
                """, "source_id", "budget_currency_iso", "projects", "budget_known", "enriched", "median_budget", "median_proposals"),
            "lifecycle" => Ok($"""
                SELECT o.source_id, o.project_key, o.observed_at, o.discovered_at, o.project_status,
                       o.proposal_count, o.budget_min, o.budget_max, o.budget_mid,
                       o.budget_shape, o.budget_currency_iso, o.budget_billing_unit, o.budget_quality_status,
                       o.delivery_days, o.enrichment_status, o.skill_count, o.asset_count, o.description_word_count
                FROM analytics_observations o WHERE {scope.ProjectPredicate(PS("o"))}
                ORDER BY o.observed_at, o.source_id, o.site_project_id
                """, "source_id", "project_key", "observed_at", "discovered_at", "project_status",
                "proposal_count", "budget_min", "budget_max", "budget_mid",
                "budget_shape", "budget_currency_iso", "budget_billing_unit", "budget_quality_status",
                "delivery_days", "enrichment_status", "skill_count", "asset_count", "description_word_count"),
            "economics" => Ok($"""
                SELECT p.source_id, p.project_key, p.title, p.discovered_at, p.budget_raw,
                       p.budget_min, p.budget_max, p.budget_mid, p.budget_band,
                       p.budget_shape, p.budget_currency_iso, p.budget_billing_unit, p.budget_quality_status,
                       p.delivery_days, p.project_status, p.proposal_count
                FROM projection_projects p WHERE {predicate}
                ORDER BY p.discovered_at, p.source_id, p.site_project_id
                """, "source_id", "project_key", "title", "discovered_at", "budget_raw", "budget_min",
                "budget_max", "budget_mid", "budget_band",
                "budget_shape", "budget_currency_iso", "budget_billing_unit", "budget_quality_status",
                "delivery_days", "project_status", "proposal_count"),
            "skills" => Ok($"""
                SELECT p.source_id, sk.skill_name,
                       COALESCE(NULLIF(p.budget_currency_iso, ''), 'unknown') AS budget_currency_iso,
                       CAST(COUNT(DISTINCT p.project_key) AS BIGINT) AS projects,
                       CAST(MEDIAN(p.budget_mid) FILTER (WHERE {fixedBudgetFilter}) AS DOUBLE) AS median_budget,
                       CAST(MEDIAN(p.proposal_count) AS DOUBLE) AS median_proposals
                FROM projection_projects p JOIN projection_project_skills sk ON sk.project_key = p.project_key
                WHERE {predicate}
                GROUP BY p.source_id, sk.skill_name, budget_currency_iso
                HAVING COUNT(DISTINCT p.project_key) >= $minimum
                ORDER BY projects DESC, p.source_id, sk.skill_name, budget_currency_iso
                """, "source_id", "skill_name", "budget_currency_iso", "projects", "median_budget", "median_proposals"),
            "clients" => Ok($"""
                SELECT p.source_id, p.owner_key,
                       COALESCE(NULLIF(p.budget_currency_iso, ''), 'unknown') AS budget_currency_iso,
                       CAST(COUNT(DISTINCT p.project_key) AS BIGINT) AS projects,
                       CAST(MEDIAN(p.budget_mid) FILTER (WHERE {fixedBudgetFilter}) AS DOUBLE) AS median_budget,
                       CAST(MAX(o.hiring_rate_percent) AS DOUBLE) AS hiring_rate_percent,
                       CAST(MAX(o.completed_projects_count) AS BIGINT) AS completed_projects
                FROM projection_projects p
                LEFT JOIN projection_owners o ON o.source_id = p.source_id AND o.owner_key = p.owner_key
                WHERE {predicate} AND p.owner_key IS NOT NULL
                GROUP BY p.source_id, p.owner_key, budget_currency_iso
                HAVING COUNT(DISTINCT p.project_key) >= $minimum
                ORDER BY projects DESC, p.source_id, p.owner_key, budget_currency_iso
                """, "source_id", "owner_key", "budget_currency_iso", "projects", "median_budget", "hiring_rate_percent", "completed_projects"),
            "freelancers" => Ok($"""
                SELECT b.source_id,
                       b.performer_key,
                       CAST(COUNT(*) AS BIGINT) AS bids,
                       CAST(MEDIAN(b.bid_amount) AS DOUBLE) AS median_bid,
                       CAST(MEDIAN(b.delivered_days) AS DOUBLE) AS median_days,
                       CAST(MAX(perf.rating) AS DOUBLE) AS rating,
                       CAST(MAX(perf.completed_projects_count) AS BIGINT) AS completed_projects
                FROM projection_bidders b
                JOIN projection_projects p ON p.source_id = b.source_id AND p.site_project_id = b.site_project_id
                LEFT JOIN projection_performers perf ON perf.source_id = b.source_id AND perf.performer_key = b.performer_key
                WHERE {predicate}
                GROUP BY b.source_id, b.performer_key
                ORDER BY bids DESC, b.source_id, b.performer_key
                """, "source_id", "performer_key", "bids", "median_bid", "median_days", "rating", "completed_projects"),
            "timing" => Ok($"""
                SELECT p.source_id,
                       CAST(date_part('dow', p.discovered_at) AS INTEGER) AS weekday_utc,
                       CAST(date_part('hour', p.discovered_at) AS INTEGER) AS hour_utc,
                       CAST(COUNT(*) AS BIGINT) AS projects
                FROM projection_projects p WHERE {predicate}
                GROUP BY p.source_id, weekday_utc, hour_utc
                ORDER BY p.source_id, weekday_utc, hour_utc
                """, "source_id", "weekday_utc", "hour_utc", "projects"),
            "content" => Ok($"""
                SELECT p.source_id, p.project_key, p.title, p.discovered_at,
                       p.description_word_count, p.has_list_markers, p.skill_count, p.asset_count,
                       CASE WHEN p.description_word_count IS NULL THEN 'unknown'
                            WHEN p.description_word_count < 30 THEN 'lt_30'
                            WHEN p.description_word_count < 100 THEN '30_99'
                            WHEN p.description_word_count < 300 THEN '100_299'
                            ELSE '300_plus' END AS brief_bucket
                FROM projection_projects p WHERE {predicate}
                ORDER BY p.discovered_at, p.source_id, p.site_project_id
                """, "source_id", "project_key", "title", "discovered_at", "description_word_count",
                "has_list_markers", "skill_count", "asset_count", "brief_bucket"),
            "scoring" => Ok($"""
                SELECT p.source_id, p.project_key, p.title, p.discovered_at, p.budget_mid,
                       p.proposal_count, {scoreExpression} AS evidence_score
                FROM projection_projects p WHERE {predicate}
                ORDER BY evidence_score DESC, p.discovered_at, p.source_id, p.site_project_id
                """, "source_id", "project_key", "title", "discovered_at", "budget_mid", "proposal_count", "evidence_score"),
            "telemetry" => Ok($"""
                SELECT 'backlog' AS kind, b.source_id, COALESCE(NULLIF(b.status, ''), 'unknown') AS status,
                       CAST(COUNT(*) AS BIGINT) AS items
                FROM projection_backlog b WHERE {scope.BacklogPredicate(PS("b"))}
                GROUP BY b.source_id, status
                UNION ALL
                SELECT 'enrichment' AS kind, p.source_id,
                       COALESCE(NULLIF(p.enrichment_status, ''), 'unknown') AS status,
                       CAST(COUNT(*) AS BIGINT) AS items
                FROM projection_projects p WHERE {predicate}
                GROUP BY p.source_id, p.enrichment_status
                """, "kind", "source_id", "status", "items"),
            "settings" => Ok("""
                SELECT * FROM (VALUES
                    ('authoritative_store', 'SQLite admin_live.db'),
                    ('analytics_engine', 'DuckDB rebuildable projection'),
                    ('duckdb_memory_limit', '128MB'),
                    ('duckdb_threads', '2'),
                    ('projection_batch_rows', '500'),
                    ('max_export_rows', '5000'),
                    ('max_export_bytes', '16777216'),
                    ('archive_retention_days', '90')
                ) AS settings(setting, value)
                """, "setting", "value"),
            _ => Result<ExportQueryDefinition>.Err(AnalyticsErrors.InvalidPage(scope.Page.AsPlain())),
        };

        static Result<ExportQueryDefinition> Ok(string sql, params string[] columns) =>
            Result<ExportQueryDefinition>.Ok(new ExportQueryDefinition(
                NonEmptyString.From(PlainString.From(sql)),
                columns.Select(column => ColumnName.From(PlainString.From(column))).ToArray()));
    }

    public static IReadOnlyList<AnalyticsParameter> AddThresholdParameters(
        AnalyticsScope scope,
        ExportQueryDefinition definition)
    {
        var parameters = scope.Parameters().ToList();
        if (scope.Page == AdminPageKey.Skills || scope.Page == AdminPageKey.Clients)
        {
            parameters.Add(new AnalyticsParameter(NonEmptyString.From(PlainString.From("$minimum")), AnalyticsLimits.MinimumProjectSample));
        }

        return parameters;
    }

    public static NonEmptyString SafeFileName(AdminPageKey page, NonEmptyString? source, ExportFormat format, UtcTimestamp nowUtc)
    {
        var sourcePart = source is null || string.IsNullOrWhiteSpace(source.Value.Value) || string.Equals(source.Value.Value, "all"
, StringComparison.Ordinal) ? "all-sources"
            : source.Value.Value;
        var safeSource = new string(sourcePart.Select(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' ? character : '_').ToArray());
        var extension = format.ToWire().Value;
        return NonEmptyString.From(PlainString.From($"mostaqlk-{page}-{safeSource}-{nowUtc.Primitive.Value.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.{extension}"));
    }
}
