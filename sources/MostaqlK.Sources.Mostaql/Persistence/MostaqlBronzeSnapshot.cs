using MostaqlK.Infrastructure.Database.Medallion;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql.Persistence;

/// <summary>
/// One Mostaql Bronze row read back for re-projection (ADR-0023): the canonical
/// <see cref="ProjectDetails"/>/<see cref="ProjectSummary"/> payload rebuilt
/// from the same row plus the payload hash. <see cref="Details"/> is null for
/// summary-only rows. HTML sources carry no typed budget/duration facts —
/// shape metadata stays <c>unknown</c> and the legacy required-column
/// contract applies unchanged.
/// </summary>
internal sealed record MostaqlBronzeSnapshot : BronzeProjectSnapshot
{
    /// <summary>Canonical detail payload rebuilt from Bronze columns (null on summary rows).</summary>
    public ProjectDetails? Details { get; init; }

    /// <summary>Canonical summary payload (always present; mirrors Details when enriched).</summary>
    public ProjectSummary? Summary { get; init; }

    /// <summary>Payload fingerprint stamped at write time.</summary>
    public string? PayloadHash { get; init; }
}
