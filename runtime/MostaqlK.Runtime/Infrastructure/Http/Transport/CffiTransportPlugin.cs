using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http.Transport;

/// <summary>
/// The browser-TLS rung: delegates every exchange to the host's <see cref="ICffiHttpEngine"/>
/// with the requirement's <see cref="ImpersonationProfile"/> (falling back to the engine's first
/// supported profile when none is preferred). Availability mirrors the engine — when the host
/// ships <see cref="UnavailableCffiHttpEngine"/> this rung reports unavailable and the ladder
/// skips or fails per the decider (TR-003/TR-004), never crashes.
/// </summary>
public sealed class CffiTransportPlugin : ITransportPlugin
{
    private readonly ICffiHttpEngine _engine;
    private readonly ImpersonationProfile _profile;

    public CffiTransportPlugin(ICffiHttpEngine engine, ImpersonationProfile? preferredProfile = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _profile = preferredProfile
            ?? (engine.SupportedProfiles.Count > 0 ? engine.SupportedProfiles[0] : ImpersonationProfile.ChromeLatest);
    }

    /// <inheritdoc />
    public EffectiveTransportTier Tier => EffectiveTransportTier.Cffi;

    /// <inheritdoc />
    public TransportCostUnits CostUnits { get; } = TransportCostUnits.From(PlainInt.From(3));

    /// <inheritdoc />
    public PlainBool IsAvailable => _engine.IsAvailable;

    /// <inheritdoc />
    public NonNegativeInt MaxRetries { get; } = NonNegativeInt.From(PlainInt.From(1));

    /// <inheritdoc />
    public Task<Result<TransportSendResponse>> SendAsync(
        ISourceDescriptor descriptor,
        TransportSendRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_engine.IsAvailable.Value)
        {
            return Task.FromResult(Result<TransportSendResponse>.Err(
                TransportErrors.CffiEngineFailure(
                    new InvalidOperationException("ICffiHttpEngine reported unavailable."),
                    descriptor.DisplayNameLatin)));
        }

        return _engine.SendAsync(descriptor, request, _profile, cancellationToken);
    }
}
