using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Nafezly;

/// <summary>
/// Nafezly's session-alive probe (v4 D10) — the answer to the note that closed dev105: no Nafezly probe
/// shipped because no Nafezly session-only URL had been measured here. It is measured now: a request to
/// <c>/profile</c> without a working cookie comes back <b>HTTP 200 with the login page</b> (95,061 bytes,
/// final URL <c>nafezly.com/login</c>), so the status code says nothing and the page's own title says
/// everything.
/// <para>
/// The route is the account page rather than a project page because D10's question is about *this user's*
/// session, and it is the same request the profile read makes — one probe, one fetch, no second secret
/// surface (R1.3).
/// </para>
/// </summary>
public sealed class NafezlySessionProbe : ISourceSessionProbe
{
    /// <summary>The session-only route: a live cookie gets the account page, a dead one gets the login page.</summary>
    public static NonEmptyString ProbePath { get; } = NonEmptyString.From(PlainString.From("/profile"));

    private readonly NafezlyFetcher _fetcher;

    public NafezlySessionProbe(NafezlyFetcher fetcher)
    {
        _fetcher = fetcher;
    }

    public SourceId Source => NafezlySource.Instance.Id;

    public PlainBool IsAvailable => PlainBool.True;

    public async Task<SessionProbeState> ProbeAsync(CancellationToken cancellationToken = default)
    {
        var url = NafezlySource.Instance.BuildAbsoluteUrl(ProbePath);
        var result = await _fetcher.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
        if (!result.IsOk.Value)
        {
            // A failed fetch is not evidence about the user's cookie (D10's Unknown), and Cloudflare's
            // 429/1015 is the ordinary way this site answers a burst — reporting that as "expired"
            // would tell the user to re-upload a session that is working.
            return SessionProbeState.Unknown;
        }

        var body = result.Value;
        if (NafezlySessionSignal.IsExpired(body).Value)
        {
            return SessionProbeState.Expired;
        }

        return NafezlySessionSignal.IsAlive(body).Value ? SessionProbeState.Alive : SessionProbeState.Unknown;
    }
}
