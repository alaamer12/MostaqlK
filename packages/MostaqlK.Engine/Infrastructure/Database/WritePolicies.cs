namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Controls how <see cref="IProjectRepository.InsertSummaryAsync(Models.ProjectSummary, ProjectSummaryWritePolicy, DbWriteContext?, CancellationToken)"/>
/// handles a project row that already exists for <c>(source_id, site_project_id)</c>.
/// </summary>
public enum ProjectSummaryWritePolicy
{
    /// <summary>
    /// Write-once discovery semantics: ignore the insert when the project already exists.
    /// </summary>
    InsertIfMissing = 0,

    /// <summary>
    /// Refresh mutable listing-level fields on conflict while preserving an already-enriched
    /// description and retaining non-null stored scalar fields when incoming values are null.
    /// </summary>
    UpsertMutableFields = 1,
}

/// <summary>
/// Controls how <see cref="IProjectRepository.UpsertDetailsAsync(Models.ProjectDetails, ProjectDetailsWritePolicy, DbWriteContext?, CancellationToken)"/>
/// reconciles <c>project_status</c> when updating an existing project row.
/// </summary>
public enum ProjectDetailsWritePolicy
{
    /// <summary>
    /// Overwrite <c>project_status</c> unconditionally with the incoming details value.
    /// </summary>
    OverwriteStatus = 0,

    /// <summary>
    /// Preserve the existing <c>project_status</c> when the incoming details status is null.
    /// </summary>
    PreserveExistingStatus = 1,
}

/// <summary>
/// Controls how <see cref="IPerformerRepository.UpsertAsync(Models.Performer, PerformerUpsertPolicy, DbWriteContext?, CancellationToken)"/>
/// reconciles identity columns (<c>display_name</c>, <c>profile_url</c>, <c>avatar_url</c>) on conflict.
/// </summary>
public enum PerformerUpsertPolicy
{
    /// <summary>
    /// Preserve identity fields captured on first insert and refresh only stats and <c>last_seen_at</c>.
    /// </summary>
    PreserveDisplayName = 0,

    /// <summary>
    /// Prefer non-null incoming identity fields (<c>display_name</c>, <c>profile_url</c>, <c>avatar_url</c>)
    /// while falling back to the stored values when incoming values are null.
    /// </summary>
    PreferIncomingDisplayName = 1,
}
