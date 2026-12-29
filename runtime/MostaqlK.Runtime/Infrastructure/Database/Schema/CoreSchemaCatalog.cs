using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database.Schema;

/// <summary>
/// Single-origin structural description of the shared <c>core</c> SQLite schema so downstream
/// modules (Admin snapshots, outbox triggers, DuckDB projections, and drift gates) derive
/// column lists and aggregate expressions from one authoritative definition.
/// </summary>
public static class CoreSchemaCatalog
{
    public static readonly SchemaModuleId CoreModuleId = SchemaModuleId.From(PlainString.From("core"));

    private static ColumnName Col(string name) => ColumnName.From(PlainString.From(name));

    public static readonly IReadOnlyList<ColumnName> ProjectsColumns =
    [
        Col("project_id"),
        Col("source_id"),
        Col("site_project_id"),
        Col("title"),
        Col("url"),
        Col("client_name"),
        Col("client_meta"),
        Col("publish_time_number"),
        Col("publish_time_text"),
        Col("proposal_count"),
        Col("proposal_count_text"),
        Col("description"),
        Col("budget"),
        Col("project_type"),
        Col("renewal_period"),
        Col("delivery_days"),
        Col("project_status"),
        Col("executor_name"),
        Col("owner_id"),
        Col("enrichment_status"),
        Col("enrichment_error"),
        Col("enrichment_error_at"),
        Col("discovered_at"),
        Col("enriched_at"),
        // v16 (ADR-0023): polymorphic canonical shape columns.
        Col("budget_shape"),
        Col("budget_min"),
        Col("budget_max"),
        Col("budget_currency"),
        Col("duration_shape"),
        Col("client_identity_state"),
        Col("bronze_synced_at_utc"),
    ];

    public static readonly IReadOnlyList<ColumnName> OwnersPrimaryKeyColumns =
    [
        Col("source_id"),
        Col("owner_id"),
    ];

    public static NonEmptyString SkillsAggregateSql(NonEmptyString projectIdExpr) =>
        NonEmptyString.From(PlainString.From(
            $"COALESCE((SELECT group_concat(name, '|') FROM (SELECT name FROM project_skills WHERE project_id = {projectIdExpr.Value} ORDER BY name)), '')"));

    public static NonEmptyString AssetsAggregateSql(NonEmptyString projectIdExpr) =>
        NonEmptyString.From(PlainString.From(
            $"COALESCE((SELECT group_concat(extension || ':' || COALESCE(CAST(size_bytes AS TEXT), '') || ':' || requires_auth, '|') FROM (SELECT extension, size_bytes, requires_auth FROM assets WHERE project_id = {projectIdExpr.Value} ORDER BY extension, size_bytes, requires_auth)), '')"));
}
