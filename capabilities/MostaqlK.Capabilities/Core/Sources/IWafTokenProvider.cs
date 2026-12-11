using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Sources;

/// <summary>
/// Mints the bot-filter token a source needs before its pages will answer (v4 R1.10 / D53). The
/// contract is deliberately tiny and lives in shared code; <b>every implementation is
/// module-side</b>, because which site needs a token, how it is minted, and what it costs are facts
/// about that site — shared HTTP must never learn an origin's name (§1 I1, backend-ui-contract §8).
/// <para>
/// Returning <c>null</c> is a normal answer, not an error: it means "no token is available", and the
/// caller keeps the typed challenge error it already had. A provider must never throw to signal
/// that, because the caller's error is the honest one.
/// </para>
/// </summary>
public interface IWafTokenProvider
{
    public SourceId Source { get; }

    /// <summary>
    /// True when this source can attempt a mint at all — a capability claim plus the user's kill
    /// switch (D54), resolved by the implementation so the caller never reads a setting name.
    /// </summary>
    public PlainBool IsEnabled { get; }

    /// <summary>
    /// Produce a token value for <paramref name="challengeUrl"/>, or null. Implementations are
    /// single-flight (one mint at a time) and must treat the token as secret material: never logged,
    /// never stored in a snapshot row (R1.10, G-nosecret).
    /// </summary>
    public Task<AuthToken?> TryMintAsync(HttpUrl challengeUrl, CancellationToken cancellationToken = default);

    /// <summary>The cookie name the minted value must be sent under, as the site itself names it.</summary>
    public CookieName? TokenCookieName { get; }
}

/// <summary>
/// The default binding: a source that has not shipped a mint gets a provider that says so. It exists
/// so the retry path in the fetcher is real code with a real no-token answer, rather than a branch
/// waiting for someone to invent the platform half.
/// </summary>
public sealed class NoWafTokenProvider : IWafTokenProvider
{
    private readonly SourceId _source;

    public NoWafTokenProvider(SourceId source)
    {
        _source = source;
    }

    public SourceId Source => _source;

    public PlainBool IsEnabled => PlainBool.False;

    public CookieName? TokenCookieName => null;

    public Task<AuthToken?> TryMintAsync(HttpUrl challengeUrl, CancellationToken cancellationToken = default)
        => Task.FromResult<AuthToken?>(null);
}
