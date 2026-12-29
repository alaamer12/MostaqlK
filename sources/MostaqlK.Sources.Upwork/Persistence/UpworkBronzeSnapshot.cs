using MostaqlK.Infrastructure.Database.Medallion;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork.Persistence;

/// <summary>
/// One Upwork Bronze row read back for re-projection (ADR-0023): the native
/// columns needed to derive canonical shape metadata plus the canonical
/// <see cref="ProjectDetails"/>/<see cref="ProjectSummary"/> payload rebuilt
/// from the same row. <see cref="Details"/> is null for summary-only rows.
/// </summary>
internal sealed record UpworkBronzeSnapshot : BronzeProjectSnapshot
{
    /// <summary>Canonical detail payload rebuilt from Bronze columns (null on summary rows).</summary>
    public ProjectDetails? Details { get; init; }

    /// <summary>Canonical summary payload (always present; mirrors Details when enriched).</summary>
    public ProjectSummary? Summary { get; init; }

    // ── Native payload facts that determine Silver shapes ─────────────────
    public decimal? BudgetAmount { get; init; }
    public decimal? HourlyBudgetMin { get; init; }
    public decimal? HourlyBudgetMax { get; init; }
    public string? CurrencyCode { get; init; }
    public decimal? EngagementWeeks { get; init; }
    public string? PayloadHash { get; init; }
}
