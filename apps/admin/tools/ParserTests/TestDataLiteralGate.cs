using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// No-String-Rule ratchet for test data (docs/architecture/testing/testing-architecture.md §9):
/// domain/network-identity literals (URLs, emails) in test files must live in
/// <c>MostaqlK.TestSupport</c> generators/fixtures, not inline. This gate is a
/// <b>ratchet, not a zero-tolerance scan</b>: per-file baselines freeze today's
/// debt (brand/security edge-input tests legitimately carry protocol literals);
/// any file may only shrink. A new literal in an existing file, or any literal
/// in a new file, fails. Burn-down = lower the baseline in this file.
/// </summary>
internal static partial class TestDataLiteralGate
{
    // boundary: regex over test-source text; literals counted are test inputs, not production data
    [GeneratedRegex("https?://", RegexOptions.CultureInvariant)]
    private static partial Regex UrlPattern();

    // boundary: regex over test-source text
    [GeneratedRegex("[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    /// <summary>
    /// Per-file literal budgets measured 2026-12-19 (URL+email matches).
    /// Key = repo-relative path with forward slashes. Values may only decrease.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, int> Baseline = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        // Burned down 101 -> 16 on 2026-12-19 (Phase 6): seeds now come from
        // TestSupport generators; only kept-subject literals remain — malformed
        // brand-rejection inputs, attack/config InlineData constants, and E2E
        // env-var connection defaults.
        ["apps/admin/tests/MostaqlK.Admin.Tests/LoginSecurityTests.cs"] = 4,
        ["apps/admin/tests/MostaqlK.E2E/AdminBrowserTests.cs"] = 2,
        ["apps/admin/tests/MostaqlK.E2E/LiveMostaqlTests.cs"] = 2,
        ["apps/admin/tests/MostaqlK.E2E/TelegramBotLiveTests.cs"] = 0,
        ["apps/admin/tests/MostaqlK.Engine.Tests/TypingBrandsTests.cs"] = 8,
        // Transport-ladder suites: protocol literals are the test subject (redirect targets,
        // SSRF addresses, page-URL inputs) — same class as the brand edge-input baselines.
        ["apps/admin/tests/MostaqlK.Engine.Tests/MostaqlFetcherPipelineTests.cs"] = 1,
        ["apps/admin/tests/MostaqlK.Engine.Tests/NafezlyFetcherPipelineTests.cs"] = 1,
        // ElharefaSourceTests: API-root consts + one attachment URL inside the JSON fixture.
        ["apps/admin/tests/MostaqlK.Engine.Tests/ElharefaSourceTests.cs"] = 3,
        ["apps/admin/tests/MostaqlK.Engine.Tests/TransportAutoEscalationE2ETests.cs"] = 1,
        ["apps/admin/tests/MostaqlK.Engine.Tests/TransportCustomPluginProofTests.cs"] = 2,
        ["apps/admin/tests/MostaqlK.Engine.Tests/TransportPipelineContractTests.cs"] = 5,
        ["apps/admin/tests/MostaqlK.Engine.Tests/TransportPluginContractTests.cs"] = 2,
    };

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        string testsRoot = Path.Combine(root, "apps", "admin", "tests");
        var violations = new List<string>();
        var shrinkable = new List<string>();
        int scanned = 0;
        int totalLiterals = 0;

        foreach (string file in Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories))
        {
            string normalized = file.Replace('\\', '/');
            // Generators/fixtures are the sanctioned literal home; build output is noise.
            if (normalized.Contains("/bin/") || normalized.Contains("/obj/")
                || normalized.Contains("/MostaqlK.TestSupport/"))
            {
                continue;
            }

            scanned++;
            string text = File.ReadAllText(file);
            int count = UrlPattern().Count(text) + EmailPattern().Count(text);
            if (count == 0)
            {
                continue;
            }

            totalLiterals += count;
            string relative = normalized[normalized.IndexOf("apps/admin/tests/", StringComparison.Ordinal)..];
            if (!Baseline.TryGetValue(relative, out int budget))
            {
                violations.Add($"{relative}: {count} literal(s), no baseline — route through TestSupport generators");
            }
            else if (count > budget)
            {
                violations.Add($"{relative}: {count} > baseline {budget} — new literals must go through TestSupport generators");
            }
            else if (count < budget)
            {
                shrinkable.Add($"{relative}: {count} < baseline {budget} — lower the baseline");
            }
        }

        check("test-data: scanned >= 50 test source files",
            scanned >= 50,
            $"scanned={scanned}");
        check("test-data: no test file exceeds its URL/email literal baseline (ratchet)",
            violations.Count == 0,
            violations.Count == 0 ? $"total={totalLiterals}" : string.Join(" | ", violations));
        if (shrinkable.Count > 0)
        {
            check("test-data: baselines are tight (informational — burn down when convenient)",
                true,
                string.Join(" | ", shrinkable));
        }
    }
}
