using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Outcome of <see cref="SourceCapabilityManifest.Resolve"/>: the effective availability for a
/// requested capability after the ancestor walk, plus provenance of where the verdict came from.
/// </summary>
/// <param name="RequestedId">Capability id the caller asked for.</param>
/// <param name="EffectiveAvailability">Resolved availability (fail-closed <c>Unsupported</c> when undeclared).</param>
/// <param name="Declaration">The declaration that produced the verdict; <see langword="null"/> when undeclared anywhere.</param>
/// <param name="ResolvedFromId">Nearest declared ancestor id that supplied the verdict; equals <paramref name="RequestedId"/> on exact match.</param>
/// <param name="IsExactMatch"><see langword="true"/> when the requested id itself is declared.</param>
/// <param name="IsInherited"><see langword="true"/> when the verdict came from a declared ancestor.</param>
public sealed record CapabilityResolution(
    CapabilityId RequestedId,
    CapabilityAvailability EffectiveAvailability,
    CapabilityDeclaration? Declaration,
    CapabilityId? ResolvedFromId,
    PlainBool IsExactMatch,
    PlainBool IsInherited)
{
    /// <summary><see langword="true"/> when the capability is usable (supported availability).</summary>
    public PlainBool IsSupported =>
        PlainBool.From(SourceCapabilityManifest.IsSupportedAvailability(EffectiveAvailability).Value);
}
