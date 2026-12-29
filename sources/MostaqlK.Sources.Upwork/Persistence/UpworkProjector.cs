using MostaqlK.Infrastructure.Database.Medallion;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork.Persistence;

/// <summary>
/// Pure, zero-I/O Upwork Bronze → Silver projector (ADR-0023). Rebuilds the
/// canonical <see cref="ProjectDetails"/> from a snapshot and stamps the
/// polymorphic shape metadata via <see cref="UpworkShapes.Derive"/> — the
/// same helper the live enrichment path uses, so live writes and offline
/// re-projection can never disagree.
/// </summary>
public sealed class UpworkProjector : ISourceToCanonicalProjector
{
    /// <inheritdoc />
    public SourceId Source => UpworkSource.Instance.Id;

    /// <inheritdoc />
    public CanonicalProjection Project(BronzeProjectSnapshot bronze)
    {
        if (bronze is not UpworkBronzeSnapshot snapshot)
        {
            return new CanonicalProjection(null, null);
        }

        if (snapshot.Details is not { } details)
        {
            return new CanonicalProjection(snapshot.Summary, null);
        }

        var shapes = UpworkShapes.Derive(
            snapshot.BudgetAmount,
            snapshot.HourlyBudgetMin,
            snapshot.HourlyBudgetMax,
            snapshot.CurrencyCode,
            hasBudgetText: details.Budget is not null,
            snapshot.EngagementWeeks,
            hasClientName: !details.Owner.Name.IsNullOrWhiteSpace);

        details.BudgetShape = shapes.BudgetShape;
        details.BudgetMin = shapes.BudgetMin;
        details.BudgetMax = shapes.BudgetMax;
        details.BudgetCurrency = shapes.BudgetCurrency;
        details.DurationShape = shapes.DurationShape;
        details.ClientIdentityState = shapes.ClientIdentity;
        return new CanonicalProjection(null, details);
    }
}
