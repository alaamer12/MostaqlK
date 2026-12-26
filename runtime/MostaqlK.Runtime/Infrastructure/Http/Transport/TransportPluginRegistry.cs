using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Infrastructure.Http.Transport;

/// <summary>
/// Resolves a source's declared <see cref="TransportRequirement"/> to concrete
/// <see cref="ITransportPlugin"/> instances. Requests/Cffi plugins are built per descriptor and
/// cached; Custom plugins come from <see cref="ISourceTransportContribution"/> registrations.
/// Duplicate custom keys fail loudly at construction (TR-002); a Custom requirement without a
/// valid key fails loudly at resolve (TR-001) — both are Throw-class contract violations.
/// </summary>
public sealed class TransportPluginRegistry
{
    private readonly ICffiHttpEngine _cffiEngine;
    private readonly IReadOnlyDictionary<TransportPluginKey, ISourceTransportContribution> _customContributions;
    private readonly Func<ISourceDescriptor, HttpMessageHandler>? _requestsHandlerFactory;
    private readonly Dictionary<(SourceId, EffectiveTransportTier), ITransportPlugin> _requestsPlugins = new();
    private readonly Dictionary<(SourceId, EffectiveTransportTier), ITransportPlugin> _cffiPlugins = new();

    public TransportPluginRegistry(
        ICffiHttpEngine cffiEngine,
        IEnumerable<ISourceTransportContribution>? customContributions = null)
        : this(cffiEngine, customContributions, null)
    {
    }

    /// <summary>
    /// Test seam (InternalsVisibleTo): <paramref name="requestsHandlerFactory"/> lets contract
    /// tests script the Requests wire without loopback sockets. Production uses the public ctor.
    /// </summary>
    internal TransportPluginRegistry(
        ICffiHttpEngine cffiEngine,
        IEnumerable<ISourceTransportContribution>? customContributions,
        Func<ISourceDescriptor, HttpMessageHandler>? requestsHandlerFactory)
    {
        _cffiEngine = cffiEngine ?? throw new ArgumentNullException(nameof(cffiEngine));
        _requestsHandlerFactory = requestsHandlerFactory;

        var map = new Dictionary<TransportPluginKey, ISourceTransportContribution>();
        foreach (var contribution in customContributions ?? [])
        {
            ArgumentNullException.ThrowIfNull(contribution);
            if (!map.TryAdd(contribution.Key, contribution))
            {
                throw new TransportContractException(TransportErrors.DuplicateCustomPluginKey(contribution.Key));
            }
        }

        _customContributions = map;
    }

    /// <summary>All registered custom contribution keys (diagnostics/tests).</summary>
    public IEnumerable<TransportPluginKey> CustomKeys => _customContributions.Keys;

    /// <summary>
    /// Resolves the plugin serving <paramref name="requirement"/> for
    /// <paramref name="descriptor"/>. <see cref="TransportTier.Auto"/> never reaches this method —
    /// the pipeline expands it into its Requests/Cffi rungs first.
    /// </summary>
    public ITransportPlugin Resolve(ISourceDescriptor descriptor, TransportRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(requirement);

        return requirement.Tier switch
        {
            TransportTier.Requests => RequestsPlugin(descriptor),
            TransportTier.Cffi => CffiPlugin(descriptor, requirement.PreferredImpersonation),
            TransportTier.Custom => ResolveCustom(descriptor, requirement),
            TransportTier.Auto => throw new InvalidOperationException(
                "TransportTier.Auto must be expanded by the pipeline before plugin resolution."),
            _ => throw new ArgumentOutOfRangeException(nameof(requirement), requirement.Tier, "Unknown TransportTier value."),
        };
    }

    /// <summary>The Requests rung plugin for <paramref name="descriptor"/> (shared with Auto ladders).</summary>
    public ITransportPlugin RequestsPlugin(ISourceDescriptor descriptor)
    {
        var key = (descriptor.Id, EffectiveTransportTier.Requests);
        if (!_requestsPlugins.TryGetValue(key, out var plugin))
        {
            plugin = _requestsHandlerFactory is { } factory
                ? new RequestsTransportPlugin(descriptor, factory(descriptor))
                : new RequestsTransportPlugin(descriptor);
            _requestsPlugins[key] = plugin;
        }

        return plugin;
    }

    /// <summary>The Cffi rung plugin for <paramref name="descriptor"/> (shared with Auto ladders).</summary>
    public ITransportPlugin CffiPlugin(ISourceDescriptor descriptor, ImpersonationProfile? preferred = null)
    {
        var key = (descriptor.Id, EffectiveTransportTier.Cffi);
        if (!_cffiPlugins.TryGetValue(key, out var plugin))
        {
            plugin = new CffiTransportPlugin(_cffiEngine, preferred);
            _cffiPlugins[key] = plugin;
        }

        return plugin;
    }

    private ITransportPlugin ResolveCustom(ISourceDescriptor descriptor, TransportRequirement requirement)
    {
        if (requirement.CustomPluginKey is not { } key)
        {
            throw new TransportContractException(TransportErrors.MissingCustomPluginKey(requirement));
        }

        if (!_customContributions.TryGetValue(key, out var contribution))
        {
            throw new TransportContractException(TransportErrors.MissingCustomPluginKey(requirement));
        }

        return contribution.CreatePlugin(descriptor);
    }
}
