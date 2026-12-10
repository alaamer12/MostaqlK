namespace MostaqlK.Infrastructure.Database.Schema;

/// <summary>
/// Single-origin structural description of the shared <c>core</c> SQLite schema so downstream
/// modules (Admin snapshots, outbox triggers, DuckDB projections, and drift gates) derive
/// column lists and aggregate expressions from one authoritative definition.
/// </summary>
public static class CoreSchemaCatalog
{
    public const string CoreModuleId = "core";

    public static readonly IReadOnlyList<string> ProjectsColumns =
    [
        "project_id",
        "source_id",
        "site_project_id",
        "title",
        "url",
        "client_name",
        "client_meta",
        "publish_time_number",
        "publish_time_text",
        "proposal_count",
        "proposal_count_text",
        "description",
        "budget",
        "project_type",
        "renewal_period",
        "delivery_days",
        "project_status",
        "executor_name",
        "owner_id",
        "is_unread",
        "enrichment_status",
        "enrichment_error",
        "enrichment_error_at",
        "discovered_at",
        "enriched_at",
    ];

    public static readonly IReadOnlyList<string> OwnersPrimaryKeyColumns =
    [
        "source_id",
        "owner_id",
    ];

    public static string SkillsAggregateSql(string projectIdExpr) =>
        $"COALESCE((SELECT group_concat(name, '|') FROM (SELECT name FROM project_skills WHERE project_id = {projectIdExpr} ORDER BY name)), '')";

    public static string AssetsAggregateSql(string projectIdExpr) =>
        $"COALESCE((SELECT group_concat(extension || ':' || COALESCE(CAST(size_bytes AS TEXT), '') || ':' || requires_auth, '|') FROM (SELECT extension, size_bytes, requires_auth FROM assets WHERE project_id = {projectIdExpr} ORDER BY extension, size_bytes, requires_auth)), '')";
}
