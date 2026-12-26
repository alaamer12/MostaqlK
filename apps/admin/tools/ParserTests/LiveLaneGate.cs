using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// G5 — live-lane gate (docs/architecture/testing/testing-architecture.md §6): no default-lane test
/// may reach a real source host. Any test file under <c>apps/admin/tests</c>
/// containing a source-host literal (<c>mostaql.com</c>, <c>nafezly.com</c>,
/// <c>mostaqlk.com</c>) must be explicitly lane-marked — <c>[Trait("Lane","live")]</c>
/// or a <c>MOSTAQLK_LIVE*</c> environment skip guard — or appear in
/// <see cref="Exempt"/> with a justification. Host literals used purely as test
/// data (stored URLs, redirect targets behind stub handlers, brand-parser
/// inputs) never dial the network and are exempted per file; that list may only
/// shrink. <c>MostaqlK.TestSupport</c> is out of scope — its generators build
/// canonical URLs through source descriptors, which are not network calls.
/// </summary>
internal static partial class LiveLaneGate
{
    // boundary: regex over test-source text for source-host literals
    [GeneratedRegex(@"\b(?:mostaql|nafezly|mostaqlk)\.com", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SourceHostPattern();

    // boundary: regex over test-source text for the live-lane trait marker
    [GeneratedRegex(@"Trait\(\s*""Lane""\s*,\s*""live""", RegexOptions.CultureInvariant)]
    private static partial Regex LiveTraitPattern();

    /// <summary>
    /// Files whose host literals are inert test data (stored URL strings,
    /// stub-handler redirect targets, pure parser inputs — never dialed), with
    /// justification. May only shrink; a live-network file must instead carry
    /// the lane trait/env guard and must NOT be listed here.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> Exempt = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["apps/admin/tests/MostaqlK.Engine.Tests/BacklogPersistenceTests.cs"] = "host literal is a stored ProjectUrl row value; SQLite assertions only, no HTTP",
        ["apps/admin/tests/MostaqlK.Engine.Tests/EnrichmentNullPreservationTests.cs"] = "host literals are seeded DB rows / ProjectUrl inputs; real SQLite, stubbed ports",
        ["apps/admin/tests/MostaqlK.Engine.Tests/HardeningTests.cs"] = "host literals are attachment RawUrls and stub-handler redirect targets behind StubHttpClientFactory — network is faked",
        ["apps/admin/tests/MostaqlK.Engine.Tests/SourceHttpRequestBoundaryTests.cs"] = "host literals are redirect Location headers behind a stub handler; permit accounting only",
        ["apps/admin/tests/MostaqlK.Engine.Tests/TypingBrandsTests.cs"] = "host literals are pure HttpUrl/DomainName/CanonicalProjectUrl parse inputs — R1, no I/O",
        ["apps/admin/tests/MostaqlK.Engine.Tests/MostaqlFetcherPipelineTests.cs"] = "host literal is the fetcher's page-URL input behind a scripted HttpMessageHandler; network is faked",
        ["apps/admin/tests/MostaqlK.Engine.Tests/NafezlyFetcherPipelineTests.cs"] = "host literal is the fetcher's page-URL input behind a scripted HttpMessageHandler; network is faked",
        ["apps/admin/tests/MostaqlK.Engine.Tests/TransportAutoEscalationE2ETests.cs"] = "host literal is the pipeline request URL behind scripted handler/engine doubles over real SQLite; network is faked",
        ["apps/admin/tests/MostaqlK.Engine.Tests/TransportCustomPluginProofTests.cs"] = "host literals are the approved request URL and a private-IP redirect target behind scripted plugin doubles; network is faked",
        ["apps/admin/tests/MostaqlK.Engine.Tests/TransportPipelineContractTests.cs"] = "host literals are request/redirect targets behind scripted plugin doubles; SSRF approval is the test subject",
    };

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        string testsRoot = Path.Combine(root, "apps", "admin", "tests");
        var violations = new List<string>();
        var staleExemptions = new List<string>();
        int scanned = 0;
        var exemptSeen = new HashSet<string>(StringComparer.Ordinal);

        foreach (string file in Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories))
        {
            string normalized = file.Replace('\\', '/');
            if (normalized.Contains("/bin/") || normalized.Contains("/obj/")
                || normalized.Contains("/MostaqlK.TestSupport/"))
            {
                continue;
            }

            scanned++;
            string text = File.ReadAllText(file);
            if (SourceHostPattern().Count(text) == 0)
            {
                continue;
            }

            string relative = normalized[normalized.IndexOf("apps/admin/tests/", StringComparison.Ordinal)..];
            bool laneMarked = LiveTraitPattern().IsMatch(text)
                || text.Contains("MOSTAQLK_LIVE", StringComparison.Ordinal);
            if (laneMarked)
            {
                continue;
            }

            if (Exempt.TryGetValue(relative, out string? reason))
            {
                exemptSeen.Add(relative);
                continue;
            }

            violations.Add($"{relative}: source-host literal without live-lane trait/env guard — mark it [Trait(\"Lane\",\"live\")] or exempt it with justification");
        }

        foreach (string exempted in Exempt.Keys)
        {
            if (!exemptSeen.Contains(exempted))
            {
                staleExemptions.Add(exempted);
            }
        }

        check("live-lane: scanned >= 50 default-lane test files",
            scanned >= 50,
            $"scanned={scanned}");
        check("live-lane: every source-host literal file is lane-marked or exempted",
            violations.Count == 0,
            violations.Count == 0 ? "clean" : string.Join(" | ", violations));
        if (staleExemptions.Count > 0)
        {
            check("live-lane: exemption ledger is tight (informational)",
                true,
                $"stale exemptions (host literal gone — remove the entry): {string.Join(" | ", staleExemptions)}");
        }
    }
}
