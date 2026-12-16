using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// G3 — mock-free core gate (docs/architecture/testing/testing-architecture.md §2, ring R1 = pure).
/// Ring-1 files must contain zero test doubles: no <c>Fake*</c>/<c>Stub*</c>/
/// <c>Mock*</c> type references, no <c>Mutable*Provider</c> clock doubles, and
/// no <c>MostaqlK.TestSupport.Fakes</c> usings. TimeProvider injection into pure
/// code is allowed only through the constructor seam; the shared clock fake is
/// still a double and stays out of R1.
///
/// Ratchet, not zero-tolerance: the per-file baselines below freeze today's
/// debt — the shared <c>MutableTimeProvider</c> clock seam (topology F3
/// burn-down) and one in-file synthetic source descriptor. Counts may only
/// shrink; a new double anywhere else fails.
/// </summary>
internal static partial class MockFreeCoreGate
{
    // boundary: regex over R1 test-source text for test-double naming patterns
    [GeneratedRegex(@"\b(?:Fake|Stub|Mock)[A-Z]\w*|\bMock<|\bMutable[A-Za-z0-9_]*Provider\b|TestSupport\.Fakes", RegexOptions.CultureInvariant)]
    private static partial Regex DoublePattern();

    /// <summary>
    /// Per-file allowed double-pattern match counts, measured against the
    /// manifest's R1 set. Key = repo-relative path. Values may only decrease.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, int> Baseline = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        // Shared clock seam — MutableTimeProvider is a TimeProvider test double; F3 burn-down pending.
        ["apps/admin/tests/MostaqlK.Engine.Tests/BugfreeTests.cs"] = 2,
        ["apps/admin/tests/MostaqlK.Engine.Tests/CanonicalNormalizerAndDriftTests.cs"] = 4,
        ["apps/admin/tests/MostaqlK.Engine.Tests/FieldDriftLoggerTests.cs"] = 4,
        ["apps/admin/tests/MostaqlK.Engine.Tests/ParityMetricsObserverTests.cs"] = 3,
        // TestSupport.Fakes using only (clock seam import).
        ["apps/admin/tests/MostaqlK.Engine.Tests/FeatureFlagsTests.cs"] = 1,
        // In-file synthetic ISourceDescriptor — the sanctioned OCP-contract pattern, not a mock framework double.
        ["apps/admin/tests/MostaqlK.Engine.Tests/CapabilityOrchestratorTests.cs"] = 5,
    };

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        if (!RingManifest.TryLoad(root, out RingManifest.Manifest? manifest, out string loadError) || manifest is null)
        {
            check("mock-free-core: manifest loads", false, loadError);
            return;
        }

        var violations = new List<string>();
        var shrinkable = new List<string>();
        int scanned = 0;

        foreach (string relative in RingManifest.FilesInRing(manifest, "R1"))
        {
            string absolute = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(absolute))
            {
                continue; // RingBudgetGate owns stale-manifest reporting.
            }

            scanned++;
            string text = File.ReadAllText(absolute);
            int count = DoublePattern().Count(text);
            if (count == 0)
            {
                continue;
            }

            if (!Baseline.TryGetValue(relative, out int budget))
            {
                violations.Add($"{relative}: {count} test-double reference(s), no baseline — R1 files must be mock-free");
            }
            else if (count > budget)
            {
                violations.Add($"{relative}: {count} > baseline {budget} — new doubles must not enter R1");
            }
            else if (count < budget)
            {
                shrinkable.Add($"{relative}: {count} < baseline {budget} — lower the baseline");
            }
        }

        check("mock-free-core: scanned >= 10 ring-1 files",
            scanned >= 10,
            $"scanned={scanned}");
        check("mock-free-core: ring-1 files contain no test doubles beyond baseline",
            violations.Count == 0,
            violations.Count == 0 ? "clean" : string.Join(" | ", violations));
        if (shrinkable.Count > 0)
        {
            check("mock-free-core: baselines are tight (informational — burn down when convenient)",
                true,
                string.Join(" | ", shrinkable));
        }
    }
}
