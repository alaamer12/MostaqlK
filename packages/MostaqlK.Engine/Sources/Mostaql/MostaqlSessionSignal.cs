using MostaqlK.Core.Sources;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// The measured signals that decide whether a Mostaql session is still a session, as a pure function
/// of the response body (v4 D10 / R1.4). It lives apart from <see cref="MostaqlSessionProbe"/> for one
/// reason: the probe needs the network, and the RULE needs to be testable against the two shapes this
/// project measured — so the rule has no dependency on the thing that fetches.
/// </summary>
public static class MostaqlSessionSignal
{
    /// <summary>Alive page title, measured 2026-11-04 (§2.4).</summary>
    public const string AliveTitleMarker = "العروض الخاصة بي";

    /// <summary>The SSO shell a logged-out visitor gets instead of the page — same HTTP 200, ~2 KB.</summary>
    public const string LoggedOutShellMarker = "accounts.hsoub.com";

    /// <summary>The AWS WAF interstitial's own marker, which is neither alive nor expired.</summary>
    public const string WafMarker = "gokuProps";

    /// <summary>
    /// Between the two measured sizes (2,219-byte shell, ~200 KB page) rather than tuned to either
    /// edge, so a modestly smaller real page still reads alive and a slightly larger shell still
    /// reads expired.
    /// </summary>
    public const int ShellBytesCeiling = 8_192;

    public static SessionProbeState Classify(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return SessionProbeState.Unknown;
        }

        if (body.Contains(WafMarker, StringComparison.Ordinal))
        {
            return SessionProbeState.Blocked;
        }

        if (body.Contains(LoggedOutShellMarker, StringComparison.Ordinal)
            || body.Length < ShellBytesCeiling)
        {
            return SessionProbeState.Expired;
        }

        return body.Contains(AliveTitleMarker, StringComparison.Ordinal)
            ? SessionProbeState.Alive
            : SessionProbeState.Unknown;
    }
}
