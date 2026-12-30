using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http.Transport;

/// <summary>
/// Bridges the per-source <see cref="Core.Sources.IWafTokenProvider"/> contracts (capabilities
/// tier, one provider per source, returning an <see cref="AuthToken"/>) onto the pipeline's
/// transport-tier <see cref="IWafTokenProvider"/> seam (one call per ladder, returning a ready
/// <c>name=value</c> cookie fragment). The bridge resolves the provider by
/// <see cref="ISourceDescriptor.Id"/> so a Mostaql mint can never answer a Nafezly challenge,
/// and returns null — the honest "no token" answer — for sources with no provider or a disabled
/// kill switch.
/// </summary>
public sealed class SourceWafTokenBridge : IWafTokenProvider
{
    private readonly IReadOnlyDictionary<SourceId, Core.Sources.IWafTokenProvider> _providers;

    public SourceWafTokenBridge(IEnumerable<Core.Sources.IWafTokenProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        _providers = providers.ToDictionary(provider => provider.Source);
    }

    /// <inheritdoc />
    public async Task<string?> MintAsync(
        ISourceDescriptor descriptor,
        Uri url,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(url);

        if (!_providers.TryGetValue(descriptor.Id, out var provider) || !provider.IsEnabled.Value)
        {
            return null;
        }

        if (!HttpUrl.TryFrom(PlainString.From(url.AbsoluteUri), out var httpUrl))
        {
            return null;
        }

        var token = await provider.TryMintAsync(httpUrl, cancellationToken).ConfigureAwait(false);
        if (token is not { } minted || provider.TokenCookieName is not { } cookieName)
        {
            return null;
        }

        return $"{cookieName.Primitive.Value}={minted.ExposeTokenForBoundary().Value}";
    }

    /// <inheritdoc />
    public void Invalidate(ISourceDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (_providers.TryGetValue(descriptor.Id, out var provider)
            && provider is IWafTokenInvalidatable invalidatable)
        {
            invalidatable.Invalidate();
        }
    }
}

/// <summary>
/// Optional capability implemented by caching <see cref="Core.Sources.IWafTokenProvider"/>
/// adapters so the transport bridge can evict a rejected warm token before re-minting.
/// </summary>
public interface IWafTokenInvalidatable
{
    /// <summary>Evicts the currently cached token so the next mint fetches a fresh value.</summary>
    public void Invalidate();
}
