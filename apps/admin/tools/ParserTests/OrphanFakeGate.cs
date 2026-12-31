using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// Orphan-fake gate (docs/architecture/testing/testing-architecture.md §7): G4
/// (<see cref="FakeDriftGate"/>) only sees <c>public</c> fakes under
/// <c>TestSupport/Fakes/</c>. Private fake/stub/recording doubles living inside
/// test files escape it entirely — the 2026-12-19 audit found four project-owned
/// doubles (<c>FakeProjection</c>, two <c>RecordingDispatcher</c>,
/// <c>RecordingGate</c>) with no contract verification. This gate closes that
/// hole: every private fake-ish type declaration under the test/tool trees must
/// appear in <see cref="Ledger"/> with a justification. New unregistered doubles
/// fail; stale entries are reported for removal. Burn-down = move a double into
/// TestSupport/Fakes and give it contract coverage, then delete its entry.
/// </summary>
internal static partial class OrphanFakeGate
{
    // boundary: regex over test/tool sources for private fake-ish type declarations
    [GeneratedRegex(@"private\s+(?:sealed\s+|static\s+|abstract\s+)*(?:class|record)\s+(?<name>\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex PrivateTypePattern();

    // boundary: regex over extracted type names — double shapes, not helpers
    [GeneratedRegex(@"^(?:Fake|Stub|Mock|Recording|InMemory|Throwing|Slow|Empty)[A-Z]\w*$", RegexOptions.CultureInvariant)]
    private static partial Regex FakeNamePattern();

    /// <summary>
    /// Registered private doubles, keyed <c>relative/path.cs:TypeName</c>.
    /// Justification classes: unmanaged-boundary (Hangfire/Blazor/HTTP/ASP.NET/
    /// MS logging — no project contract exists), contract-shell (the double IS
    /// the contract test's subject), single-use-probe (asserts one call shape).
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> Ledger = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["apps/admin/tests/MostaqlK.Admin.Tests/AuditTests.cs:RecordingLogger"] = "unmanaged-boundary — Microsoft.Extensions.Logging.ILogger<T> capture; no project contract",
        ["apps/admin/tests/MostaqlK.Admin.Tests/ComponentTests.cs:FakeAdminInterop"] = "unmanaged-boundary — Blazor IJSRuntime interop double for bUnit",
        ["apps/admin/tests/MostaqlK.Admin.Tests/ComponentTests.cs:FakeModule"] = "unmanaged-boundary — nested IJSObjectReference inside FakeAdminInterop",
        ["apps/admin/tests/MostaqlK.Admin.Tests/CookieClearTests.cs:StubCookieStoreProvider"] = "unmanaged-boundary — ICookieStoreProvider cookie jar boundary stub",
        ["apps/admin/tests/MostaqlK.Admin.Tests/EngineRuntimeArchitectureTests.cs:RecordingPolicyFactory"] = "unmanaged-boundary — IHttpClientPolicyFactory recording shell at the HTTP edge",
        ["apps/admin/tests/MostaqlK.Admin.Tests/HangfireExecutionTests.cs:RecordingDispatcher"] = "contract-gap — IIngestionJobDispatcher recording shell; coordinator semantics covered by Engine.Tests (audit 2026-12-19)",
        ["apps/admin/tests/MostaqlK.Admin.Tests/HealthTests.cs:FakeProjection"] = "contract-gap — IAnalyticsProjection health-isolation double; projection semantics covered by AnalyticsPersistenceTests on real SQLite",
        ["apps/admin/tests/MostaqlK.Admin.Tests/IngestionTests.cs:FakeBackgroundJobClient"] = "unmanaged-boundary — Hangfire IBackgroundJobClient double",
        ["apps/admin/tests/MostaqlK.Admin.Tests/LoginSecurityTests.cs:RecordingSignInManager"] = "unmanaged-boundary — ASP.NET Identity SignInManager double",
        ["apps/admin/tests/MostaqlK.Admin.Tests/OcpContractFreezeTests.cs:MockExclusiveChartModule"] = "contract-shell — the OCP freeze test's own subject double",
        ["apps/admin/tests/MostaqlK.Admin.Tests/OcpContractFreezeTests.cs:MockGatedChartModule"] = "contract-shell — the OCP freeze test's own subject double",
        ["apps/admin/tests/MostaqlK.Admin.Tests/OcpContractFreezeTests.cs:MockPageModule"] = "contract-shell — the OCP freeze test's own subject double",
        ["apps/admin/tests/MostaqlK.Admin.Tests/OcpContractFreezeTests.cs:MockPlatformXDescriptor"] = "contract-shell — the OCP freeze test's own subject double",
        ["apps/admin/tests/MostaqlK.Admin.Tests/SourceCadenceSchedulingTests.cs:RecordingDispatcher"] = "contract-gap — IIngestionJobDispatcher recording shell; scheduling semantics covered by PipelineCoordinator tests",
        ["apps/admin/tests/MostaqlK.Admin.Tests/SourceCadenceSchedulingTests.cs:RecordingRecurringJobManager"] = "unmanaged-boundary — Hangfire IRecurringJobManager double",
        ["apps/admin/tests/MostaqlK.Engine.Tests/CapabilityOrchestratorTests.cs:FakeUpworkStyleSource"] = "contract-shell — synthetic ISourceDescriptor for OCP orchestrator permutations (topology F3 sanctioned pattern)",
        ["apps/admin/tests/MostaqlK.Engine.Tests/FeatureFlagsTests.cs:ThrowingSettingsRepository"] = "fault-injection — deliberately throws on every ISettingsRepository call to prove failure paths; different semantics from MemorySettingsRepository (Phase-2 consolidation kept it single-copy)",
        ["apps/admin/tests/MostaqlK.Engine.Tests/FlowControlDstTests.cs:StubHttpHandler"] = "unmanaged-boundary — HttpMessageHandler stub at the socket edge for DST-9 caching and handler-reuse tests",
        ["apps/admin/tests/MostaqlK.Engine.Tests/HardeningTests.cs:StubHandler"] = "unmanaged-boundary — HttpMessageHandler stub at the socket edge",
        ["apps/admin/tests/MostaqlK.Engine.Tests/MobileReactiveHarness.cs:StubHttpPolicyFactory"] = "unmanaged-boundary — IHttpClientPolicyFactory stub at the HTTP edge; the fake enrichment path never downloads assets",
        ["apps/admin/tests/MostaqlK.Engine.Tests/MobileReactiveHarness.cs:RecordingNotificationSender"] = "unmanaged-boundary — INotificationSender recording shell at the OS toast edge; always-succeeds so HandleFlush completes synchronously",
        ["apps/admin/tests/MostaqlK.Engine.Tests/MobileReactiveHarness.cs:StubProfileRead"] = "unmanaged-boundary — ISourceProfileRead stub at the source-read edge; deterministic own-profile payload for the ProfileCrawlRunner path",
        ["apps/admin/tests/MostaqlK.Engine.Tests/PlatformEnablementConcurrencyTests.cs:FakeSourcesFacade"] = "single-use-probe — scripted ISourcesFeatureFacade rollout answers proving the effective-enablement invariant; two-member read facade, no behavioral contract to verify",
        ["apps/admin/tests/MostaqlK.Engine.Tests/PollServiceMaintenanceSchedulingTests.cs:EmptyKnownState"] = "empty-state double — returns a fixed empty maintenance-state snapshot; single-shape stub, no behavioral contract to verify",
        ["apps/admin/tests/MostaqlK.Engine.Tests/HardeningTests.cs:StubHttpClientFactory"] = "unmanaged-boundary — IHttpClientPolicyFactory stub at the HTTP edge",
        ["apps/admin/tests/MostaqlK.Engine.Tests/SourceHttpRequestBoundaryTests.cs:GateHttpClientFactory"] = "unmanaged-boundary — IHttpClientPolicyFactory recording shell",
        ["apps/admin/tests/MostaqlK.Engine.Tests/SourceHttpRequestBoundaryTests.cs:RecordingGate"] = "contract-gap — ISourceRequestGate recording shell; gate policy covered by boundary contract tests",
        ["apps/admin/tests/MostaqlK.Engine.Tests/SourceHttpRequestBoundaryTests.cs:StubHandler"] = "unmanaged-boundary — HttpMessageHandler stub at the socket edge",
        ["apps/admin/tests/MostaqlK.Engine.Tests/SourceRedirectTests.cs:StubHandler"] = "unmanaged-boundary — HttpMessageHandler stub at the socket edge",
        ["apps/admin/tests/MostaqlK.Engine.Tests/MostaqlFetcherPipelineTests.cs:RecordingHandler"] = "unmanaged-boundary — HttpMessageHandler stub at the socket edge; captures the Cookie header for assertions",
        ["apps/admin/tests/MostaqlK.Engine.Tests/MostaqlFetcherPipelineTests.cs:StubTokenMint"] = "unmanaged-boundary — ITokenMint WebView-bridge double; mint semantics covered by WafMintContract gate",
        ["apps/admin/tests/MostaqlK.Engine.Tests/TransportCustomPluginProofTests.cs:ThrowingPolicyFactory"] = "fault-injection — IHttpClientPolicyFactory that throws to prove the Custom path never builds Requests clients",
        ["apps/admin/tests/MostaqlK.Engine.Tests/SourceRedirectTests.cs:StubHttpClientFactory"] = "unmanaged-boundary — IHttpClientPolicyFactory stub at the HTTP edge",
        ["apps/desktop/tools/DbMigrationTests/Program.cs:StubDescriptor"] = "unmanaged-boundary — ISourceDescriptor stub inside the migration harness only",
    };

    private static readonly string[] ScanRoots =
    [
        "apps/admin/tests",
        $"{RepoPaths.DesktopRoot}/tools",
        ".debugging/instruments",
    ];

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        var violations = new List<string>();
        var informational = new List<string>();
        var seen = new List<string>();
        int scanned = 0;

        foreach (string scanRoot in ScanRoots)
        {
            string absoluteRoot = Path.Combine(root, scanRoot.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(absoluteRoot))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(absoluteRoot, "*.cs", SearchOption.AllDirectories))
            {
                string normalized = file.Replace('\\', '/');
                if (normalized.Contains("/bin/") || normalized.Contains("/obj/"))
                {
                    continue;
                }

                scanned++;
                string text = File.ReadAllText(file);
                foreach (Match match in PrivateTypePattern().Matches(text))
                {
                    string name = match.Groups["name"].Value;
                    if (!FakeNamePattern().IsMatch(name))
                    {
                        continue;
                    }

                    // Public TestSupport fakes are G4's jurisdiction, not this gate's.
                    if (normalized.Contains("/MostaqlK.TestSupport/"))
                    {
                        continue;
                    }

                    string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                    string key = $"{relative}:{name}";
                    seen.Add(key);
                    if (!Ledger.ContainsKey(key))
                    {
                        violations.Add($"{key}: private fake not in the orphan-fake ledger — register it with a justification or move it to TestSupport/Fakes with contract coverage");
                    }
                }
            }
        }

        foreach (string key in Ledger.Keys)
        {
            if (!seen.Contains(key, StringComparer.Ordinal))
            {
                informational.Add($"{key}: ledger entry has no matching private fake — stale entry, remove it");
            }
        }

        check("orphan-fake: scanned >= 40 test/tool sources",
            scanned >= 40,
            $"scanned={scanned} doubles={seen.Count}");
        check("orphan-fake: every private test double is ledger-registered with justification",
            violations.Count == 0,
            violations.Count == 0 ? $"registered={seen.Count}" : string.Join(" | ", violations));
        if (informational.Count > 0)
        {
            check("orphan-fake: ledger is tight (informational)",
                true,
                string.Join(" | ", informational));
        }
    }
}
