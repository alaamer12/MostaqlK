using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Stores the bidder rows captured with a project's detail page (v4 R3.4/R3.5). Reads and writes are
/// scoped to one source and one site project id; the site's own numeric id is used, never the banded
/// internal id, so the row stays meaningful if the banding ever changes (§1 I2).
/// </summary>
public interface IProjectBidderRepository
{
    public Task<Result<IReadOnlyList<ProjectBidder>>> GetForProjectAsync(
        SourceId source, SiteProjectId siteProjectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces this project's bidder set inside ONE transaction belonging to ONE source: a re-crawl
    /// that found fewer rows cannot leave stale ones behind, and a failed write leaves the previous
    /// set intact and touches no other source's rows (§1 I3, R2.8's "a failed attempt never replaces
    /// good evidence" applied to bidders).
    /// </summary>
    public Task<Result<NonNegativeInt>> ReplaceForProjectAsync(
        SourceId source, SiteProjectId siteProjectId, IReadOnlyList<ProjectBidder> bidders,
        CancellationToken cancellationToken);

    /// <summary>
    /// Replaces this project's bidder set inside ONE transaction belonging to ONE source, using
    /// an explicit <paramref name="observedAtUtc"/> timestamp and optional ambient <paramref name="context"/>.
    /// </summary>
    public Task<Result<NonNegativeInt>> ReplaceForProjectAsync(
        SourceId source, SiteProjectId siteProjectId, IReadOnlyList<ProjectBidder> bidders,
        UtcTimestamp? observedAtUtc = null, DbWriteContext? context = null,
        CancellationToken cancellationToken = default);
}
