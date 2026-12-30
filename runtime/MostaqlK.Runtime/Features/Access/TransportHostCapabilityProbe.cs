using MostaqlK.Core.Access;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Runtime.Features.Access;

/// <summary>
/// Concrete Tier-30 <see cref="IHostCapabilityProbe"/> backed by the host's
/// <see cref="ICffiHttpEngine"/> and <see cref="SourceRegistry"/> (D2 / W6.1).
/// When a context targets a source whose transport requirement is mandatory
/// <see cref="TransportTier.Cffi"/> and this host reports
/// <see cref="ICffiHttpEngine.IsAvailable"/> == <see langword="false"/>, the probe
/// returns an unmet requirement description so <see cref="HostCapabilitySoul"/>
/// short-circuits with <see cref="AccessVerdict.AccessUnsupportedOnHost"/>.
/// </summary>
public sealed class TransportHostCapabilityProbe : IHostCapabilityProbe
{
    private readonly ICffiHttpEngine _cffiEngine;
    private readonly SourceRegistry _registry;

    /// <summary>Creates the probe over the host CFFI engine and source registry.</summary>
    public TransportHostCapabilityProbe(ICffiHttpEngine cffiEngine, SourceRegistry registry)
    {
        _cffiEngine = cffiEngine ?? throw new ArgumentNullException(nameof(cffiEngine));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    /// <inheritdoc />
    public NonEmptyString? Evaluate(AccessContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Source is not { } sourceId)
        {
            return null;
        }

        if (!_registry.TryGet(sourceId, out var descriptor).Value || descriptor is null)
        {
            return null;
        }

        if (descriptor.Transport.Tier == TransportTier.Cffi
            && !_cffiEngine.IsAvailable.Value)
        {
            return NonEmptyString.From(PlainString.From(
                $"يتطلب المصدر '{descriptor.DisplayNameAr.Value}' محرك نقل CFFI غير متوفر على هذا المضيف."));
        }

        return null;
    }
}
