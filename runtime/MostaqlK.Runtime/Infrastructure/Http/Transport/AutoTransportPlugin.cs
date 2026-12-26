using MostaqlK.Core.Sources;
using MostaqlK.Core.Transport;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http.Transport;

/// <summary>
/// The <see cref="TransportTier.Auto"/> rung sequencer: expands the pure
/// <see cref="AutoTransportLadderPolicy"/> start decision into the ordered plugin list the
/// pipeline iterates (cost-ascending <c>Requests</c> → <c>Cffi</c>, start index honoured so a
/// persisted <c>Cffi</c> state skips the doomed <c>Requests</c> probe until
/// <c>next_probe_at_utc</c> emits exactly one). Custom tiers never pass through here.
/// </summary>
public static class AutoTransportPlugin
{
    /// <summary>
    /// Builds the ordered rung list for an Auto ladder. <paramref name="start"/> comes from
    /// <see cref="AutoTransportLadderPolicy.DecideStart"/>; unavailable rungs are still returned —
    /// the pipeline records <see cref="RungOutcomeKind.SkippedUnavailable"/> witnesses for them
    /// rather than silently dropping tiers.
    /// </summary>
    public static IReadOnlyList<ITransportPlugin> BuildRungs(
        TransportPluginRegistry registry,
        ISourceDescriptor descriptor,
        AutoStartDecision start,
        ICffiHttpEngine cffiEngine)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(cffiEngine);

        var requests = registry.RequestsPlugin(descriptor);
        var cffi = registry.CffiPlugin(descriptor, descriptor.Transport.PreferredImpersonation);

        // Cost-ascending ladder; the start decision only moves the entry index.
        return start.Kind switch
        {
            AutoStartKind.Cffi => [cffi],
            AutoStartKind.RequestsProbe => [requests, cffi],
            AutoStartKind.Requests => [requests, cffi],
            _ => [requests, cffi],
        };
    }
}
