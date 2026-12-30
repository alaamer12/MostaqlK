using MostaqlK.Infrastructure.Database.Medallion;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Nafezly.Persistence;

/// <summary>
/// Pure, zero-I/O Nafezly Bronze → Silver projector (ADR-0023). Rebuilds the
/// canonical <see cref="ProjectDetails"/> from a snapshot unchanged — HTML
/// sources carry no typed shape facts, so shape metadata stays
/// <c>unknown</c> and the legacy required-column contract applies.
/// </summary>
public sealed class NafezlyProjector : ISourceToCanonicalProjector
{
    /// <inheritdoc />
    public SourceId Source => NafezlySource.Instance.Id;

    /// <inheritdoc />
    public CanonicalProjection Project(BronzeProjectSnapshot bronze)
    {
        if (bronze is not NafezlyBronzeSnapshot snapshot)
        {
            return new CanonicalProjection(null, null);
        }

        if (snapshot.Details is { } details)
        {
            details.DurationShape ??= details.RenewalPeriod is not null
                ? DurationShapeKind.Recurring
                : details.DeliveryDays is not null
                    ? DurationShapeKind.ExactDays
                    : DurationShapeKind.Unset;
            details.ClientIdentityState ??= !details.Owner.Name.IsNullOrWhiteSpace
                ? ClientIdentityState.Named
                : ClientIdentityState.Unknown;
            details.BudgetShape ??= BudgetShapeKind.Unknown;
            return new CanonicalProjection(null, details);
        }

        return new CanonicalProjection(snapshot.Summary, null);
    }
}
