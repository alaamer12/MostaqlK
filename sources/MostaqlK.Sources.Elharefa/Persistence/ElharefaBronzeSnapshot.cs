using MostaqlK.Infrastructure.Database.Medallion;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Elharefa.Persistence;

/// <summary>
/// One Elharefa Bronze row read back for re-projection (ADR-0023): the native
/// columns needed to derive canonical shape metadata plus the canonical
/// <see cref="ProjectDetails"/>/<see cref="ProjectSummary"/> payload rebuilt
/// from the same row. <see cref="Details"/> is null for summary-only rows.
/// </summary>
internal sealed record ElharefaBronzeSnapshot : BronzeProjectSnapshot
{
    /// <summary>Canonical detail payload rebuilt from Bronze columns (null on summary rows).</summary>
    public ProjectDetails? Details { get; init; }

    /// <summary>Canonical summary payload (always present; mirrors Details when enriched).</summary>
    public ProjectSummary? Summary { get; init; }

    // ── Native API facts that determine Silver shapes ──────────────────────
    public string? BudgetState { get; init; }
    public decimal? BudgetFrom { get; init; }
    public decimal? BudgetTo { get; init; }
    public int? CurrencyCode { get; init; }
    public int? JobTypeCode { get; init; }
    public int? DurationCode { get; init; }
    public int? StatusCode { get; init; }
    public string? PermaLink { get; init; }
    public string? OwnerKey { get; init; }
    public string? DeadlineAtUtc { get; init; }
    public string? CreatedAtUtc { get; init; }
    public string? PayloadHash { get; init; }
}
