namespace ParserTests;

/// <summary>
/// G10 — FacadeBoundaryGate (ff/fc plan Phase 7 Ring 4): UI Views, ViewModels,
/// Razor components, and Telegram handlers must query feature state through their
/// domain facade (<c>FeatureGates</c>, <c>ISourcesFeatureFacade</c>,
/// <c>IMobileFeatureFacade</c>, <c>IPlatformApiFeatureFacade</c>,
/// <c>ITelegramFeatureFacade</c>, <c>FeatureAccess</c>, <c>IAccessVerdictFacade</c>)
/// — never by resolving <see cref="IFeatureFlagEvaluator"/> or invoking
/// <c>IsEnabled</c>/<c>Evaluate</c> on an evaluator-typed receiver.
/// Composition roots (MauiProgram/Program), facade implementations, runtime
/// services, and API modules are out of scope: they ARE the seam layer.
/// </summary>
internal static partial class FacadeBoundaryGate
{
    // boundary: raw evaluator TYPE reference (allowlistable — composition into a domain facade)
    [System.Text.RegularExpressions.GeneratedRegex(
        @"\bIFeatureFlagEvaluator\b|\bRuntimeFeatureFlagEvaluator\b",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant, 1000)]
    private static partial System.Text.RegularExpressions.Regex EvaluatorTypePattern();

    // boundary: direct IsEnabled/Evaluate call on a FLAG-evaluator receiver — NEVER allowlisted.
    // Receiver names are flag-scoped so domain evaluators (e.g. CapabilityEvaluator) don't match.
    [System.Text.RegularExpressions.GeneratedRegex(
        @"\b(?:evaluator|_evaluator|flagEvaluator|_flagEvaluator|featureFlagEvaluator|_featureFlagEvaluator|featureFlags|_featureFlags|flagSource|_flagSource)\w*\s*\.\s*(?:IsEnabled|Evaluate|IsFeatureEnabled)\s*\(",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant, 1000)]
    private static partial System.Text.RegularExpressions.Regex DirectCallPattern();

    /// <summary>
    /// Files allowed to name the evaluator type: they compose it into a domain
    /// facade (<see cref="FeatureAccess.Check"/>) and never invoke flag evaluation
    /// directly. Each entry must carry its justification.
    /// </summary>
    private static readonly HashSet<string> EvaluatorTypeAllowlist = new(StringComparer.Ordinal)
    {
        // ViewModel hands the evaluator to FeatureAccess.Check — the domain gate —
        // and never calls IsEnabled/Evaluate itself (verified by inspection).
        "packages/MostaqlK.Maui.Shared/Features/Settings/ViewModels/SettingsViewModel.cs",
    };

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        var scopedRoots = new[]
        {
            System.IO.Path.Combine(root, "packages", "MostaqlK.Maui.Shared"),
            System.IO.Path.Combine(root, "apps", "desktop"),
            System.IO.Path.Combine(root, "apps", "mobile"),
            System.IO.Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin", "Components"),
            System.IO.Path.Combine(root, "apps", "telegram"),
        };

        // Composition roots and facade implementations are the seam layer, not UI consumers.
        var excludedSegments = new[]
        {
            "/MauiProgram.cs", "/Program.cs", "/App.xaml.cs",
            "/FeatureFlags/", "/Features/Flags/", "/MobileFlags.cs",
            "/Configuration/TelegramEnvironment.cs",
        };

        var hits = new List<string>();
        var scanned = 0;
        foreach (var dir in scopedRoots)
        {
            if (!System.IO.Directory.Exists(dir))
            {
                continue;
            }

            foreach (var file in System.IO.Directory.EnumerateFiles(dir, "*.*", System.IO.SearchOption.AllDirectories))
            {
                var ext = System.IO.Path.GetExtension(file);
                if (ext is not (".cs" or ".razor" or ".xaml"))
                {
                    continue;
                }

                var rel = file[(root.Length + 1)..].Replace('\\', '/');
                if (rel.Contains("/obj/", StringComparison.Ordinal)
                    || rel.Contains("/bin/", StringComparison.Ordinal)
                    || rel.Contains("/tests/", StringComparison.Ordinal)
                    || excludedSegments.Any(s => rel.EndsWith(s, StringComparison.Ordinal) || rel.Contains(s, StringComparison.Ordinal)))
                {
                    continue;
                }

                scanned++;
                var text = System.IO.File.ReadAllText(file);
                if (!EvaluatorTypeAllowlist.Contains(rel))
                {
                    foreach (System.Text.RegularExpressions.Match match in EvaluatorTypePattern().Matches(text))
                    {
                        hits.Add($"{rel}: '{match.Value}'");
                    }
                }

                foreach (System.Text.RegularExpressions.Match match in DirectCallPattern().Matches(text))
                {
                    hits.Add($"{rel}: '{match.Value.Trim()}'");
                }
            }
        }

        check("facade-boundary: UI/VM/Razor/Telegram scan covered consumer surfaces", scanned >= 50, $"scanned={scanned}");
        check("facade-boundary: zero direct IFeatureFlagEvaluator use in UI/ViewModels/Razor/Telegram handlers",
            hits.Count == 0,
            hits.Count == 0 ? null : string.Join("; ", hits.Take(8)));
    }
}
