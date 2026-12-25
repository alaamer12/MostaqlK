namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Single-origin SQL fragments for the v14 <c>project_read_state</c> table. Every query that
/// projects <c>is_unread</c> joins <c>project_read_state prs</c> on the projects alias
/// <c>p</c> and selects the computed column — the physical column no longer exists on
/// <c>projects</c> (core v14 3NF: personal UI state lives outside the shared market entity).
/// Admin's DuckDB projection reuses the same fragments so the unread semantics have exactly
/// one definition across both stores.
/// </summary>
public static class ProjectReadStateSql
{
    /// <summary>LEFT JOIN clause; requires the projects table aliased as <c>p</c>.</summary>
    public const string Join =
        "LEFT JOIN project_read_state prs ON prs.source_id = p.source_id AND prs.site_project_id = p.site_project_id";

    /// <summary>Computed unread expression (no alias); requires <see cref="Join"/> in the same query.</summary>
    public const string IsUnreadExpression =
        "CASE WHEN prs.site_project_id IS NULL THEN 1 ELSE 0 END";

    /// <summary>Computed unread flag aliased <c>is_unread</c>; requires <see cref="Join"/> in the same query.</summary>
    public const string IsUnreadColumn = IsUnreadExpression + " AS is_unread";
}
