using MostaqlK.Core;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Elharefa;

/// <summary>
/// Last-resort transport for the Elharefa JSON API: a real browser fetch used
/// ONLY when the primary <see cref="ElharefaFetcher"/> path fails (bot block,
/// TLS fingerprinting, transport error). It must never run on the happy path —
/// hosts that cannot host a browser register <see cref="NullElharefaBrowserFallback"/>,
/// which always reports the primary error unchanged.
/// </summary>
public interface IElharefaBrowserFallback
{
    /// <summary>Fetches <paramref name="url"/> through a browser context; returns the body or the failure.</summary>
    public Task<Result<PlainString>> GetStringAsync(HttpUrl url, CancellationToken cancellationToken);
}

/// <summary>
/// Default fallback: no browser runtime on this host. Returns the primary
/// failure verbatim so callers degrade exactly as if no fallback existed.
/// </summary>
public sealed class NullElharefaBrowserFallback : IElharefaBrowserFallback
{
    public static readonly NullElharefaBrowserFallback Instance = new();

    private NullElharefaBrowserFallback()
    {
    }

    public Task<Result<PlainString>> GetStringAsync(HttpUrl url, CancellationToken cancellationToken) =>
        Task.FromResult(Result<PlainString>.Err(HttpErrors.Unexpected(
            url,
            new InvalidOperationException("No Elharefa browser fallback is registered on this host."),
            ElharefaSource.Instance.DisplayNameAr)));
}
