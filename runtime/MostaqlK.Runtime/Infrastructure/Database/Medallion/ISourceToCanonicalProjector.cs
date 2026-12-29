using MostaqlK.Types.Brands;

namespace MostaqlK.Infrastructure.Database.Medallion;

/// <summary>
/// Pure, zero-I/O Bronze → Silver projector (ADR-0023). Maps one source's
/// <see cref="BronzeProjectSnapshot"/> to canonical <see cref="CanonicalProjection"/>
/// candidates — including the polymorphic shape metadata
/// (<c>budget_shape</c>, <c>duration_shape</c>, <c>client_identity_state</c>) —
/// deterministically, so <c>BronzeSilverCoordinator.ReprojectSourceAsync</c>
/// can regenerate Silver without any HTTP calls.
/// </summary>
public interface ISourceToCanonicalProjector
{
    /// <summary>The source this projector serves.</summary>
    public SourceId Source { get; }

    /// <summary>Projects one Bronze snapshot into Silver candidates.</summary>
    public CanonicalProjection Project(BronzeProjectSnapshot bronze);
}
