using System.Collections.Concurrent;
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
public sealed class TransportPluginRegistry : IDisposable
{
    private readonly ICffiHttpEngine _cffiEngine;
    private readonly IReadOnlyDictionary<TransportPluginKey, ISourceTransportContribution> _customContributions;
    private readonly Func<ISourceDescriptor, HttpMessageHandler>? _requestsHandlerFactory;
    private readonly ConcurrentDictionary<(SourceId, EffectiveTransportTier), Lazy<ITransportPlugin>> _requestsPlugins = new();
    private readonly ConcurrentDictionary<(SourceId, EffectiveTransportTier), Lazy<ITransportPlugin>> _cffiPlugins = new();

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
        ArgumentNullException.ThrowIfNull(descriptor);
        var key = (descriptor.Id, EffectiveTransportTier.Requests);
        return _requestsPlugins.GetOrAdd(
            key,
            _ => new Lazy<ITransportPlugin>(
                () => _requestsHandlerFactory is { } factory
                    ? new RequestsTransportPlugin(descriptor, factory(descriptor))
                    : new RequestsTransportPlugin(descriptor),
                LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    /// <summary>The Cffi rung plugin for <paramref name="descriptor"/> (shared with Auto ladders).</summary>
    public ITransportPlugin CffiPlugin(ISourceDescriptor descriptor, ImpersonationProfile? preferred = null)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var key = (descriptor.Id, EffectiveTransportTier.Cffi);
        return _cffiPlugins.GetOrAdd(
            key,
            _ => new Lazy<ITransportPlugin>(
                () => new CffiTransportPlugin(_cffiEngine, preferred),
                LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var lazy in _requestsPlugins.Values)
        {
            if (lazy.IsValueCreated && lazy.Value is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }

        foreach (var lazy in _cffiPlugins.Values)
        {
            if (lazy.IsValueCreated && lazy.Value is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }

        _requestsPlugins.Clear();
        _cffiPlugins.Clear();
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
