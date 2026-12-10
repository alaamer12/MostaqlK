using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// Mostaql's session-alive probe (v4 D10 / R1.4). The route is <c>/dashboard/bids</c>: cheap,
/// side-effect-free, and its two answers are far apart enough to be unambiguous — measured at
/// ~200 KB of real page versus a 2,219-byte logged-out SPA shell, both under HTTP 200.
/// <para>
/// The classification is a pure function of the body, not of the status code, because the status code
/// is the same in both cases. That equality is the whole reason this type exists: a caller that
/// trusted <c>IsSuccessStatusCode</c> would record an expired cookie as a successful read and then
/// wonder why the profile is empty.
/// </para>
/// </summary>
public sealed class MostaqlSessionProbe : ISourceSessionProbe
{
    /// <summary>The session-only route whose title proves the session is live.</summary>
    public const string ProbePath = "/dashboard/bids";

    private readonly MostaqlFetcher _fetcher;

    public MostaqlSessionProbe(MostaqlFetcher fetcher)
    {
        _fetcher = fetcher;
    }

    public SourceId Source => MostaqlSource.Instance.Id;

    public bool IsAvailable => true;

    public async Task<SessionProbeState> ProbeAsync(CancellationToken cancellationToken = default)
    {
        var url = MostaqlSource.Instance.BuildAbsoluteUrl(ProbePath);
        var result = await _fetcher.GetStringAsync(url, cancellationToken);
        if (!result.IsOk)
        {
            return ClassifyFailure(result.Error);
        }

        return MostaqlSessionSignal.Classify(result.Value);
    }

    private static SessionProbeState ClassifyFailure(DomainError error) =>
        error.Code == HttpErrors.WafChallengeCode
            ? SessionProbeState.Blocked
            : SessionProbeState.Unknown;
}
