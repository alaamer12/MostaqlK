using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database.Medallion;

/// <summary>
/// One Bronze row as read back for offline re-projection (ADR-0023). Carries the
/// source-owned native columns plus the shared T→T+1 attribute rows so the pure
/// projector can rebuild the canonical Silver model deterministically with zero
/// I/O. Each source defines its own derived record; the coordinator only needs
/// the identity members declared here.
/// </summary>
public abstract record BronzeProjectSnapshot
{
    /// <summary>Which source owns this Bronze row.</summary>
    public required SourceId Source { get; init; }

    /// <summary>The site-local project id (Bronze primary key component).</summary>
    public required SiteProjectId ProjectId { get; init; }
}

/// <summary>
/// Result of <see cref="ISourceToCanonicalProjector.Project"/>: the Silver
/// candidates derived from one Bronze snapshot. Either side may be null — a
/// summary-only snapshot yields no details, and a details snapshot yields both
/// (the summary fields are re-derivable but carried for atomicity).
/// </summary>
public sealed record CanonicalProjection(
    MostaqlK.Models.ProjectSummary? Summary,
    MostaqlK.Models.ProjectDetails? Details);
