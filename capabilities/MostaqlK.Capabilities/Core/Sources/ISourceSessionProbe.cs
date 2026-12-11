using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Sources;

/// <summary>What a session probe concluded about the stored session.</summary>
public enum SessionProbeState
{
    /// <summary>No probe is configured for this source, so nothing is claimed either way.</summary>
    NotProbed,

    /// <summary>The session-only route answered with real page content.</summary>
    Alive,

    /// <summary>
    /// The route answered as if authenticated but returned the logged-out shell. This is the state a
    /// status code cannot express: a dead Mostaql session is <b>HTTP 200</b> (§2.4), so treating 200 as
    /// alive is what made an expired cookie look like a successful scrape.
    /// </summary>
    Expired,

    /// <summary>A bot filter or rate limit answered instead of the page — not the user's fault.</summary>
    Blocked,

    /// <summary>The fetch itself failed (network, timeout). The session's status is unknown, not dead.</summary>
    Unknown,
}

/// <summary>
/// Asks one question no status code can answer: is the session we hold still a session?
/// <para>
/// D10's ruling was that expiry must be detected by probing a session-only URL, because a dead
/// cookie is otherwise indistinguishable from an empty profile — and R1.4 is the discipline that
/// makes the answer real: discriminate on <b>bytes and page markers</b>, never on the status code
/// alone. The implementation is module-side because which URL is session-only, what the alive page
/// is titled, and what the logged-out shell looks like are facts about one site.
/// </para>
/// </summary>
public interface ISourceSessionProbe
{
    public SourceId Source { get; }

    /// <summary>False on a source with no proven session-only URL. Callers then report <see cref="SessionProbeState.NotProbed"/>.</summary>
    public PlainBool IsAvailable { get; }

    public Task<SessionProbeState> ProbeAsync(CancellationToken cancellationToken = default);
}
