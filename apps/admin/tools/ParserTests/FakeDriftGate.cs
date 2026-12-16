using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// G4 — fake drift gate (docs/architecture/testing/testing-architecture.md §7, topology F3).
/// Every public fake/stub type under
/// <c>apps/admin/tests/MostaqlK.TestSupport/Fakes/</c> must either have a
/// behavioral contract test — a <c>*Contract*.cs</c> file in Admin.Tests or
/// Engine.Tests that names the type — or appear in <see cref="Exempt"/> with a
/// justification. Exemptions are the ratchet: they freeze today's recording
/// shells whose contract is the implemented interface itself; a new fake with
/// no contract coverage and no exemption fails.
/// </summary>
internal static partial class FakeDriftGate
{
    // boundary: regex over TestSupport fake sources for public fake-ish type declarations
    [GeneratedRegex(@"public\s+(?:sealed\s+|static\s+|abstract\s+)*(?:class|record)\s+(?<name>\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex PublicTypePattern();

    /// <summary>
    /// Fake-name shapes this gate polices: explicit doubles, repository fakes,
    /// mutable provider doubles, and recording/in-memory shells.
    /// </summary>
    // boundary: regex over extracted type names
    [GeneratedRegex(@"^(?:Fake|Stub|Mock)[A-Z]|Repository$|^Mutable\w*Provider$|^(?:Recording|InMemory)[A-Z]", RegexOptions.CultureInvariant)]
    private static partial Regex FakeNamePattern();

    /// <summary>
    /// Fakes exempt from contract coverage, with justification. An exemption
    /// asserts the fake's contract IS the interface it implements (or a
    /// recording shell whose consumers assert the recorded calls); it is not a
    /// license to skip coverage for behavior-bearing doubles. Remove an entry
    /// when a contract suite lands — burn-down direction only.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> Exempt = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["FakeDashboardService"] = "bUnit delegate shell — contract is IDashboardQueryService; component permutations assert rendered output, not the double",
        ["FakeExportService"] = "recording shell — contract is IExportService signature; export faults are covered by ExportFaultTests on the real path",
        ["FakePipelineCoordinator"] = "recording shell — contract is IPipelineCoordinator signature; coordinator semantics tested in Engine.Tests",
        ["InMemorySecretRepository"] = "in-memory ISecretRepository — contract is the repository interface; secret-store semantics covered by CookieStoreTests on real SQLite",
        ["MemorySettingsRepository"] = "in-memory ISettingsRepository — contract is the settings repository interface; persistence semantics covered by SettingsPersistenceTests on temp files",
        ["MutableTimeProvider"] = "clock seam — contract is TimeProvider; consumers inject via constructor only",
        ["RecordingAuditService"] = "recording shell — contract is IAdminAuditService signature; audit record content asserted in AuditTests on real SQLite",
    };

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        string fakesDir = Path.Combine(root, "apps", "admin", "tests", "MostaqlK.TestSupport", "Fakes");
        var violations = new List<string>();
        var informational = new List<string>();
        var fakeNames = new List<string>();
        int scanned = 0;

        if (Directory.Exists(fakesDir))
        {
            foreach (string file in Directory.EnumerateFiles(fakesDir, "*.cs", SearchOption.TopDirectoryOnly))
            {
                string normalized = file.Replace('\\', '/');
                if (normalized.Contains("/bin/") || normalized.Contains("/obj/"))
                {
                    continue;
                }

                scanned++;
                string text = File.ReadAllText(file);
                foreach (Match match in PublicTypePattern().Matches(text))
                {
                    string name = match.Groups["name"].Value;
                    if (FakeNamePattern().IsMatch(name))
                    {
                        fakeNames.Add(name);
                    }
                }
            }
        }

        // Contract-ish coverage: a *Contract*.cs file under the test projects that names the fake.
        var contractFiles = new List<string>();
        foreach (string testDir in new[] { "apps/admin/tests/MostaqlK.Admin.Tests", "apps/admin/tests/MostaqlK.Engine.Tests" })
        {
            string absoluteDir = Path.Combine(root, testDir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(absoluteDir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(absoluteDir, "*Contract*.cs", SearchOption.TopDirectoryOnly))
            {
                string normalized = file.Replace('\\', '/');
                if (normalized.Contains("/bin/") || normalized.Contains("/obj/"))
                {
                    continue;
                }

                contractFiles.Add(file);
            }
        }

        var contractText = contractFiles
            .Select(File.ReadAllText)
            .Aggregate(string.Empty, (acc, text) => acc.Length == 0 ? text : acc + "\n" + text);

        foreach (string name in fakeNames.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            bool covered = contractText.Contains(name, StringComparison.Ordinal);
            if (covered)
            {
                continue;
            }

            if (Exempt.TryGetValue(name, out string? reason))
            {
                informational.Add($"{name}: exempt — {reason}");
            }
            else
            {
                violations.Add($"{name}: public fake with no contract coverage and no exemption — add a *Contract*.cs test or an Exempt entry with justification");
            }
        }

        foreach (string exempted in Exempt.Keys)
        {
            if (!fakeNames.Contains(exempted, StringComparer.Ordinal))
            {
                informational.Add($"{exempted}: exemption has no matching fake — stale entry, remove it");
            }
        }

        check("fake-drift: scanned >= 5 TestSupport fake sources",
            scanned >= 5,
            $"scanned={scanned} fakes={fakeNames.Count}");
        check("fake-drift: every public TestSupport fake has contract coverage or a justified exemption",
            violations.Count == 0,
            violations.Count == 0 ? $"covered-or-exempt={fakeNames.Count}" : string.Join(" | ", violations));
        if (informational.Count > 0)
        {
            check("fake-drift: exemption ledger (informational)",
                true,
                string.Join(" | ", informational));
        }
    }
}
