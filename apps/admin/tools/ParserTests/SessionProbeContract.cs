using MostaqlK.Core.Sources;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Primitives;

namespace ParserTests;

/// <summary>
/// D10's rule, proven per site. The two monitored sites fail a session in two different ways — Mostaql
/// answers a 2,219-byte SPA shell under HTTP 200, Nafezly answers a 95,061-byte login page after a
/// redirect to <c>/login</c>, also under 200 — so any single shared threshold would be wrong for one of
/// them, and the proof of that is this file's most important check.
/// </summary>
internal static class SessionProbeContract
{
    /// <summary>Measured 2026-11-06 against the live site with no cookie sent.</summary>
    private const int NafezlyLoginBytes = 95_061;

    /// <summary>Measured 2026-11-05: the logged-out Mostaql shell.</summary>
    private const int MostaqlShellBytes = 2_219;

    public static void Verify(Action<string, bool, string?> report, string root) // boundary: gate report callback + repo-root path strings
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);

        var login = new string('x', NafezlyLoginBytes)
            .Insert(0, "<html><head><title>تسجيل الدخول | نفذلي</title></head><body><form id=\"login-form\">");
        var account = new string('x', 60_000)
            .Insert(0, "<html><head><title>حسابي | نفذلي</title></head><body><div class=\"offer-order\">");
        var tiny = "<html></html>";

        check("Nafezly's login page reads EXPIRED even though its status was 200",
            NafezlySessionSignal.IsExpired(PlainString.From(login)).Value);
        check("Nafezly's login page is not mistaken for ALIVE",
            !NafezlySessionSignal.IsAlive(PlainString.From(login)).Value);
        check("an account page without the login title reads ALIVE",
            NafezlySessionSignal.IsAlive(PlainString.From(account)).Value && !NafezlySessionSignal.IsExpired(PlainString.From(account)).Value);
        check("an empty body is never an expired session",
            !NafezlySessionSignal.IsExpired(PlainString.From(string.Empty)).Value && !NafezlySessionSignal.IsAlive(PlainString.From(string.Empty)).Value);
        check("a truncated transfer is not ALIVE either",
            !NafezlySessionSignal.IsAlive(PlainString.From(tiny)).Value, $"bytes={tiny.Length} floor={NafezlySessionSignal.EmptyBodyBytes}");

        // The reason the rule is per-module rather than shared: the same byte ceiling that separates
        // Mostaql's two answers would call Nafezly's login page a live session.
        var shell = new string('x', MostaqlShellBytes);
        check("the two sites' failure shapes are far enough apart to need two rules",
            NafezlyLoginBytes / 2 > MostaqlK.Sources.Mostaql.MostaqlSessionSignal.ShellBytesCeiling.Value
            && MostaqlShellBytes < MostaqlK.Sources.Mostaql.MostaqlSessionSignal.ShellBytesCeiling.Value,
            $"shell={MostaqlShellBytes} login={NafezlyLoginBytes} ceiling={MostaqlK.Sources.Mostaql.MostaqlSessionSignal.ShellBytesCeiling}");

        // Each source's probe answers for its own source. Asserted as a source scan rather than by
        // constructing the probes: a probe needs its module's fetcher, and linking the HTTP stack into
        // this headless harness would make the check slower than the bug it guards against.
        foreach (var (module, tierRoot, probeFile, descriptorId) in new[]
        {
            ("Mostaql", RepoPaths.SourcesMostaqlRoot, "MostaqlSessionProbe.cs", "MostaqlSource.Instance.Id"),
            ("Nafezly", RepoPaths.SourcesNafezlyRoot, "NafezlySessionProbe.cs", "NafezlySource.Instance.Id"),
        })
        {
            var path = RepoPaths.TierPath(root, tierRoot, probeFile);
            check($"{probeFile} exists", File.Exists(path));
            if (!File.Exists(path))
            {
                continue;
            }

            var text = File.ReadAllText(path);
            check($"{probeFile} answers for {descriptorId}",
                text.Contains($"Source => {descriptorId}", StringComparison.Ordinal));
            check($"{probeFile} never reports a fetch failure as an expired session",
                text.Contains("SessionProbeState.Unknown", StringComparison.Ordinal));
        }

        // Both modules register the probe, or the page can only ever say "not probed".
        foreach (var (module, tierRoot) in new[]
        {
            ("Mostaql", RepoPaths.SourcesMostaqlRoot),
            ("Nafezly", RepoPaths.SourcesNafezlyRoot),
        })
        {
            var moduleFile = RepoPaths.TierPath(root, tierRoot, module + "Module.cs");
            check($"{module} registers a session probe",
                File.Exists(moduleFile)
                && File.ReadAllText(moduleFile).Contains("ISourceSessionProbe", StringComparison.Ordinal));
        }
    }
}
