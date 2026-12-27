using MostaqlK.Infrastructure.Database.Medallion;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Elharefa.Persistence;

/// <summary>
/// Pure, zero-I/O Elharefa Bronze → Silver projector (ADR-0023). Rebuilds the
/// canonical <see cref="ProjectDetails"/> from a snapshot and stamps the
/// polymorphic shape metadata via <see cref="ElharefaShapes.Derive"/> — the
/// same helper the live enrichment path uses, so live writes and offline
/// re-projection can never disagree.
/// </summary>
public sealed class ElharefaProjector : ISourceToCanonicalProjector
{
    /// <inheritdoc />
    public SourceId Source => ElharefaSource.Instance.Id;

    /// <inheritdoc />
    public CanonicalProjection Project(BronzeProjectSnapshot bronze)
    {
        if (bronze is not ElharefaBronzeSnapshot snapshot)
        {
            return new CanonicalProjection(null, null);
        }

        if (snapshot.Details is not { } details)
        {
            return new CanonicalProjection(snapshot.Summary, null);
        }

        var shapes = ElharefaShapes.Derive(
            snapshot.BudgetFrom,
            snapshot.BudgetTo,
            snapshot.CurrencyCode,
            snapshot.JobTypeCode,
            snapshot.DurationCode,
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
