using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Persists saved-project bookmarks in the <c>saved_projects</c> table (schema v13).
/// Identity is composite (<see cref="SourceProjectId"/>) — the same numeric site id may be
/// bookmarked on several sources. Summaries are joined live against <c>projects</c>, so a
/// bookmark whose project was purged simply disappears instead of resurrecting stale rows.
/// </summary>
public interface ISavedProjectRepository
{
    /// <summary>All bookmarked composite ids, optionally scoped to one source.</summary>
    public Task<Result<IReadOnlySet<SourceProjectId>>> GetSavedIdsAsync(SourceId? source = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Bookmarked projects as full summaries, newest bookmark first. Rows whose project no
    /// longer exists are excluded by the INNER JOIN — no recency cutoff, no orphans.
    /// </summary>
    public Task<Result<IReadOnlyList<ProjectSummary>>> GetSavedSummariesAsync(SourceId? source = null, CancellationToken cancellationToken = default);

    /// <summary>Sets or clears the bookmark; <paramref name="isSaved"/> true upserts.</summary>
    public Task<Result<PlainBool>> SetSavedAsync(SourceProjectId projectId, PlainBool isSaved, CancellationToken cancellationToken = default);

    /// <summary>Bookmark count matching existing projects only (INNER JOIN) — badge == visible rows.</summary>
    public Task<Result<NonNegativeInt>> CountSavedAsync(SourceId? source = null, CancellationToken cancellationToken = default);

    /// <summary>Removes every bookmark, optionally scoped to one source.</summary>
    public Task<Result<PlainBool>> ClearAllSavedAsync(SourceId? source = null, CancellationToken cancellationToken = default);
}
