using MostaqlK.Core.Sources;
using MostaqlK.Types.Primitives;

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
    public static readonly NonEmptyString AliveTitleMarker = NonEmptyString.From(PlainString.From("العروض الخاصة بي"));

    /// <summary>The SSO shell a logged-out visitor gets instead of the page — same HTTP 200, ~2 KB.</summary>
    public static readonly NonEmptyString LoggedOutShellMarker = NonEmptyString.From(PlainString.From("accounts.hsoub.com"));

    /// <summary>The AWS WAF interstitial's own marker, which is neither alive nor expired.</summary>
    public static readonly NonEmptyString WafMarker = NonEmptyString.From(PlainString.From("gokuProps"));

    /// <summary>
    /// Between the two measured sizes (2,219-byte shell, ~200 KB page) rather than tuned to either
    /// edge, so a modestly smaller real page still reads alive and a slightly larger shell still
    /// reads expired.
    /// </summary>
    public static readonly PositiveInt ShellBytesCeiling = PositiveInt.From(PlainInt.From(8_192));

    public static SessionProbeState Classify(PlainString body)
    {
        if (body.IsNullOrWhiteSpace)
        {
            return SessionProbeState.Unknown;
        }

        var raw = body.Value;
        if (raw.Contains(WafMarker.Value, StringComparison.Ordinal))
        {
            return SessionProbeState.Blocked;
        }

        if (raw.Contains(LoggedOutShellMarker.Value, StringComparison.Ordinal)
            || raw.Length < ShellBytesCeiling.Value)
        {
            return SessionProbeState.Expired;
        }

        return raw.Contains(AliveTitleMarker.Value, StringComparison.Ordinal)
            ? SessionProbeState.Alive
            : SessionProbeState.Unknown;
    }
}
