using System.Text.RegularExpressions;

namespace ParserTests;

/// <summary>
/// ADR-0021 drift gate for the access vessel + six-layer bounds engine.
/// Enforces: Dunet confined to Foundation, zero-domain purity inside
/// <c>Foundation/Core/Access</c> + <c>Foundation/Core/Configuration</c>, no
/// raw plan-name branching outside the entitlement authority, unique soul
/// id/tier registration, and bound-driven (never literal) rate clamps in the
/// host runtimes.
/// </summary>
internal static partial class AccessVesselGate
{
    [GeneratedRegex(@"<PackageReference\s+Include\s*=\s*""Dunet""", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DunetReferencePattern();

    [GeneratedRegex(@"""(?:mostaql|nafezly|upwork|elharefa|free|pro|enterprise|business|starter|ops\.[a-z]|rel\.[a-z])(?:""|[^a-zA-Z0-9_])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex DomainLiteralPattern();

    [GeneratedRegex(@"(DateTime\.Now|DateTimeOffset\.Now|DateTime\.UtcNow|new\s+HttpClient|File\.|Directory\.|Random\.)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex IoOrClockPattern();

    [GeneratedRegex(@"(==|!=)\s*""(free|pro|enterprise|business|starter)""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex PlanBranchPattern();

    [GeneratedRegex(@"AccessSoulId\.From\(\s*PlainString\.From\(\s*""([^""]+)""", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SoulIdPattern();

    [GeneratedRegex(@"AccessTierRank\.From\(\s*PlainInt\.From\(\s*(\d+)\s*\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SoulTierLiteralPattern();

    [GeneratedRegex(@"AccessTierRanks\.(\w+)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SoulTierNamedPattern();

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        VerifyDunetPlacement(check, root);
        VerifyCorePurity(check, root);
        VerifyNoPlanBranching(check, root);
        VerifySoulRegistration(check, root);
        VerifyBoundDrivenClamps(check, root);
    }

    /// <summary>Rule 1 — Dunet may be referenced only by MostaqlK.Foundation.</summary>
    private static void VerifyDunetPlacement(Action<string, bool, string?> check, string root)
    {
        var offenders = new List<string>();
        foreach (var csproj in EnumerateCsproj(root))
        {
            var relative = Relative(root, csproj);
            var isFoundation = relative.Replace('\\', '/')
                .StartsWith(RepoPaths.FoundationRoot + "/", StringComparison.Ordinal);
            var hasDunet = DunetReferencePattern().IsMatch(File.ReadAllText(csproj));
            if (hasDunet && !isFoundation)
            {
                offenders.Add(relative);
            }
        }

        check("access-vessel: Dunet PackageReference confined to MostaqlK.Foundation",
            offenders.Count == 0,
            offenders.Count == 0 ? null : string.Join(", ", offenders));

        var foundationCsproj = RepoPaths.FoundationPath(root, "MostaqlK.Foundation.csproj");
        var foundationCsprojText = File.Exists(foundationCsproj) ? File.ReadAllText(foundationCsproj) : string.Empty;
        check("access-vessel: MostaqlK.Foundation references Dunet without PrivateAssets",
            DunetReferencePattern().IsMatch(foundationCsprojText)
                && !Regex.IsMatch(foundationCsprojText, @"<PackageReference\s+Include\s*=\s*""Dunet""[^>]*PrivateAssets", RegexOptions.CultureInvariant | RegexOptions.Singleline),
            foundationCsproj);
    }

    /// <summary>Rule 2 — Foundation access/configuration cores carry no domain literals, flags, or I/O.</summary>
    private static void VerifyCorePurity(Action<string, bool, string?> check, string root)
    {
        var roots = new[]
        {
            RepoPaths.FoundationPath(root, "Core", "Access"),
            RepoPaths.FoundationPath(root, "Core", "Configuration"),
        };

        var domainHits = new List<string>();
        var ioHits = new List<string>();
        var scanned = 0;
        foreach (var dir in roots)
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                scanned++;
                var text = File.ReadAllText(file);
                var rel = Relative(root, file);
                foreach (Match match in DomainLiteralPattern().Matches(text))
                {
                    domainHits.Add($"{rel}: '{match.Value}'");
                }

                foreach (Match match in IoOrClockPattern().Matches(text))
                {
                    ioHits.Add($"{rel}: '{match.Value}'");
                }
            }
        }

        check("access-vessel: Foundation/Core/Access+Configuration scanned", scanned >= 10, $"scanned={scanned}");
        check("access-vessel: zero domain/flag/plan literals in Foundation access+config cores",
            domainHits.Count == 0,
            domainHits.Count == 0 ? null : string.Join("; ", domainHits.Take(8)));
        check("access-vessel: zero I/O or ambient clocks in Foundation access+config cores",
            ioHits.Count == 0,
            ioHits.Count == 0 ? null : string.Join("; ", ioHits.Take(8)));
    }

    /// <summary>Rule 3 — no inline plan-name branching outside the entitlement authority and tests.</summary>
    private static void VerifyNoPlanBranching(Action<string, bool, string?> check, string root)
    {
        var hits = new List<string>();
        var scanned = 0;
        foreach (var file in EnumerateSourceFiles(root))
        {
            var rel = Relative(root, file).Replace('\\', '/');
            if (IsTestOrToolPath(rel))
            {
                continue;
            }

            scanned++;
            var text = File.ReadAllText(file);
            foreach (Match match in PlanBranchPattern().Matches(text))
            {
                hits.Add($"{rel}: '{match.Value}'");
            }
        }

        check("access-vessel: plan-branch scan covered production sources", scanned >= 200, $"scanned={scanned}");
        check("access-vessel: zero raw plan-name equality branching in production code",
            hits.Count == 0,
            hits.Count == 0 ? null : string.Join("; ", hits.Take(8)));
    }

    /// <summary>Rule 4 — every IAccessSoul implementation declares a unique id and a valid tier rank.</summary>
    private static void VerifySoulRegistration(Action<string, bool, string?> check, string root)
    {
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        var tiers = new Dictionary<int, string>();
        var implCount = 0;

        foreach (var file in EnumerateSourceFiles(root, "*.cs"))
        {
            var rel = Relative(root, file).Replace('\\', '/');
            if (IsTestOrToolPath(rel))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            if (!text.Contains("IAccessSoul", StringComparison.Ordinal))
            {
                continue;
            }

            // One file may host several souls (AccessSouls.cs) — pair each Id
            // declaration with the Tier declaration that follows it in source
            // order (Id property always precedes Tier inside a soul class).
            foreach (Match idMatch in SoulIdPattern().Matches(text))
            {
                implCount++;
                var soulId = idMatch.Groups[1].Value;
                if (ids.TryGetValue(soulId, out var firstFile))
                {
                    check($"access-vessel: soul id '{soulId}' unique", false, $"also in {firstFile}");
                    return;
                }

                ids[soulId] = rel;

                var rank = ResolvePairedRank(text, idMatch.Index);
                if (rank is null || rank <= 0 || rank > 999)
                {
                    check($"access-vessel: soul '{soulId}' has a valid tier rank", false, $"rank={rank?.ToString() ?? "unparsed"} in {rel}");
                    return;
                }

                if (tiers.TryGetValue(rank.Value, out var tierOwner))
                {
                    check($"access-vessel: tier rank {rank} unique", false, $"{soulId} in {rel} collides with {tierOwner}");
                    return;
                }

                tiers[rank.Value] = soulId;
            }
        }

        check("access-vessel: soul implementations discovered", implCount >= 6, $"impls={implCount}");
        check("access-vessel: every soul id and tier rank is unique and valid", true, null);
    }

    /// <summary>
    /// Finds the Tier declaration following the soul-id declaration at
    /// <paramref name="idIndex"/>: scans forward for the first
    /// <c>AccessTierRanks.X</c> or <c>AccessTierRank.From(PlainInt.From(N))</c>
    /// and maps it to its numeric rank.
    /// </summary>
    private static int? ResolvePairedRank(string text, int idIndex)
    {
        var window = text.AsSpan(idIndex);
        var named = SoulTierNamedPattern().Match(window.ToString());
        if (named.Success)
        {
            return named.Groups[1].Value switch
            {
                "FeatureFlag" => 10,
                "SecurityPolicy" => 20,
                "HostCapability" => 30,
                "SourceCapability" => 40,
                "EntitlementPlan" => 50,
                "UsageQuota" => 60,
                "Terminal" => 99,
                _ => null,
            };
        }

        var literal = SoulTierLiteralPattern().Match(window.ToString());
        return literal.Success && int.TryParse(literal.Groups[1].Value, out var rank) ? rank : null;
    }

    /// <summary>Rule 5 — host runtimes resolve bounds through the engine, never literals.</summary>
    private static void VerifyBoundDrivenClamps(Action<string, bool, string?> check, string root)
    {
        var forbiddenClamp = new Regex(
            @"Math\.Clamp\([^)]*,\s*1\s*,\s*(120|28|30|24|10|8|16|6)\s*\)",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

        var clampHits = new List<string>();
        foreach (var rel in new[]
        {
            "apps/admin/src/MostaqlK.Admin/Ingestion/SourceRuntime.cs",
            "apps/admin/src/MostaqlK.Admin/Configuration/AdminOptions.cs",
            "apps/admin/src/MostaqlK.Admin/Components/AdminRuntimeSettings.cs",
            "packages/MostaqlK.Maui.Shared/Features/Settings/ViewModels/SettingsViewModel.cs",
            "apps/mobile/Features/More/Views/MorePage.cs",
            "runtime/MostaqlK.Runtime/Infrastructure/Http/Transport/SourceRequestGateBootstrap.cs",
        })
        {
            var path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                continue;
            }

            foreach (Match match in forbiddenClamp.Matches(File.ReadAllText(path)))
            {
                clampHits.Add($"{rel}: '{match.Value}'");
            }
        }

        check("access-vessel: no literal Math.Clamp ceilings in admin runtimes",
            clampHits.Count == 0,
            clampHits.Count == 0 ? null : string.Join("; ", clampHits));

        var factoryPath = Path.Combine(
            root, "runtime", "MostaqlK.Runtime", "Services", "Pipeline", "SourcePipelineFactory.cs");
        var factoryText = File.Exists(factoryPath) ? File.ReadAllText(factoryPath) : string.Empty;
        check("access-vessel: SourcePipelineFactory routes through EffectiveConfigResolver",
            factoryText.Contains("EffectiveConfigResolver", StringComparison.Ordinal)
                && factoryText.Contains("_boundsResolver.Resolve", StringComparison.Ordinal),
            factoryPath);

        var runtimePath = Path.Combine(
            root, "apps", "admin", "src", "MostaqlK.Admin", "Ingestion", "SourceRuntime.cs");
        var runtimeText = File.Exists(runtimePath) ? File.ReadAllText(runtimePath) : string.Empty;
        check("access-vessel: SourceRuntime routes through EffectiveConfigResolver",
            runtimeText.Contains("EffectiveConfigResolver", StringComparison.Ordinal)
                && runtimeText.Contains("ResolveBoundedInt", StringComparison.Ordinal),
            runtimePath);
    }

    private static IEnumerable<string> EnumerateCsproj(string root)
    {
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            if (IsSkippedDir(dir))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(dir, "*.csproj", SearchOption.AllDirectories))
            {
                if (!file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    yield return file;
                }
            }
        }
    }

    private static IEnumerable<string> EnumerateSourceFiles(string root, string pattern = "*.cs")
    {
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            if (IsSkippedDir(dir))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories))
            {
                var normalized = file.Replace('\\', '/');
                if (normalized.Contains("/bin/", StringComparison.Ordinal)
                    || normalized.Contains("/obj/", StringComparison.Ordinal)
                    || normalized.Contains("/node_modules/", StringComparison.Ordinal))
                {
                    continue;
                }

                yield return file;
            }
        }
    }

    private static bool IsSkippedDir(string dir)
    {
        var name = Path.GetFileName(dir);
        return name is ".git" or ".vs" or "node_modules" or "design" or ".github";
    }

    private static bool IsTestOrToolPath(string rel) =>
        rel.Contains("/tests/", StringComparison.Ordinal)
        || rel.Contains("/tools/", StringComparison.Ordinal)
        || rel.Contains("/TestSupport/", StringComparison.Ordinal)
        || rel.EndsWith("Test.cs", StringComparison.Ordinal)
        || rel.EndsWith("Tests.cs", StringComparison.Ordinal)
        || rel.Contains("/Fixtures/", StringComparison.Ordinal);

    private static string Relative(string root, string path) =>
        Path.GetRelativePath(root, path);
}
