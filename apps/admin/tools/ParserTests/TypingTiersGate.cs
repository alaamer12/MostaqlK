using System.Reflection;
using System.Text.RegularExpressions;
using MostaqlK.Core.Analysis;
using MostaqlK.Core.Business;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Domain;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Terminology;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace ParserTests;

/// <summary>
/// Mechanical <c>/typing tiers</c> enforcement gate across <c>packages/MostaqlK.Types</c>,
/// <c>packages/MostaqlK.Foundation</c>, <c>capabilities/MostaqlK.Capabilities</c>,
/// <c>runtime/MostaqlK.Runtime</c>, <c>sources/MostaqlK.Sources.*</c>,
/// <c>apps/admin/src/MostaqlK.Admin</c>, <c>packages/MostaqlK.Maui.Shared</c>,
/// <c>apps/desktop</c>, and <c>apps/mobile</c>.
/// Verifies three-tier dependency direction (<c>Shapes -&gt; Brands -&gt; Primitives</c>), private
/// refined constructors, absence of implicit raw CLR unwrapping operators, 100% parity with
/// <c>docs/TYPES_CATALOG.md</c>, and zero raw CLR primitive leaks in <c>Brands/</c>,
/// <c>Shapes/</c>, and audited pure domain modules.
/// </summary>
internal static partial class TypingTiersGate
{
    private const int MinProductionFilesScanned = 500;
    private const int MinCatalogedPublicTypes = 150;

    // `=` is allowed inside the span: default parameter values (`string s = null`) appear mid-signature,
    // and stopping at them let a multi-line signature hide every parameter after the first default.
    // The span stops at `=>` (expression-body marker — everything after it is the body, not the
    // signature), `{`, `}`, `;`. None of those can appear inside a C# parameter list.
    [GeneratedRegex(@"(?m)^[ \t]*(?:public|internal)\b(?:(?!=>)[^{};])+", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex MemberHeaderPattern();

    [GeneratedRegex(@"\b(string|int|long|decimal|double|bool|DateTime|DateTimeOffset)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RawClrTypeTokenPattern();

    [GeneratedRegex(@"\bbool\s+Try\w*\s*\(", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PredicateHeaderPattern();

    [GeneratedRegex(@"\bout\s+[A-Za-z_]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex OutParameterPattern();

    [GeneratedRegex(@"\bimplicit\s+operator\s+(?:string|int|long|decimal|double|bool|DateTime|DateTimeOffset)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ForbiddenImplicitRawOperatorPattern();

    [GeneratedRegex(@"\bMostaqlK\.Types\.Primitives\b|\bPlain(?:String|Int|Long|Decimal|Double|Bool)\b|\bUtcInstant\b|\bEnumPrimitives\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ShapesForbiddenPrimitivesPattern();

    private static readonly HashSet<Type> RawClrTypes =
    [
        typeof(string),
        typeof(int),
        typeof(long),
        typeof(decimal),
        typeof(double),
        typeof(bool),
        typeof(DateTime),
        typeof(DateTimeOffset),
    ];

    private static readonly Type[] RefinedTier1Types =
    [
        typeof(NonEmptyString),
        typeof(LowercaseString),
        typeof(UppercaseString),
        typeof(NonNegativeInt),
        typeof(PositiveInt),
        typeof(NonNegativeLong),
        typeof(PositiveLong),
        typeof(NonNegativeDecimal),
        typeof(PositiveDecimal),
        typeof(PercentageDecimal),
        typeof(FiniteDouble),
        typeof(NonNegativeDouble),
        typeof(PositiveDouble),
        typeof(UnitIntervalDouble),
    ];

    private static readonly Type[] AuditedPureDomainTypes =
    [
        typeof(ItemFailure),
        typeof(BatchResult<>),
        typeof(HttpFailureOutcome),
        typeof(HttpFailurePolicy),
        typeof(BudgetBandSpec),
        typeof(BudgetBandProfile),
        typeof(IFeatureFlagEvaluator),
        typeof(IFeatureFlagSource),
        typeof(FlagCatalog),
        typeof(FeatureFlagDefinition),
        typeof(FlagTargetingRule),
        typeof(FlagEvaluationContext),
        typeof(FlagEvaluationResult),
        typeof(FlagSnapshot),
        typeof(FlagRuleEngine),
        typeof(FlagRuleMatch),
        typeof(FlagBooleanParser),
        typeof(StickyBucketHash),
        typeof(FeatureFlagErrors),
        typeof(FeatureFlagKeyMapping),
        typeof(CapabilityDeclaration),
        typeof(CapabilityCatalog),
        typeof(SourceCapabilityManifest),
        typeof(CapabilityEvaluator),
        typeof(UnsupportedCapabilitySource),
        typeof(CapabilityEvaluation),
        typeof(ParitySourceSummary),
        typeof(ParityMatrixRow),
        typeof(ParityReport),
        typeof(LocalizedTerm),
        typeof(TermForm),
        typeof(SourceLexicon),
        typeof(ResolvedTerm),
        typeof(ResolvedLocalizedTerm),
        typeof(LexiconResolver),
        typeof(WinFactorData),
        typeof(WinFactorEntry),
        typeof(WinnabilityProfileTable),
        typeof(WinnableProject),
        typeof(WinFactorOutcome),
        typeof(WinnabilityResult),
        typeof(WinnabilityEngine),
        typeof(CompletenessGap),
        typeof(ProfileFact),
        typeof(CompletenessResult),
        typeof(ProfileCompletenessEngine),
        typeof(MostaqlK.Core.Sources.PlatformEnablementResult),
        typeof(MostaqlK.Core.Sources.PlatformEnablement),
    ];

    private static readonly string[] AuditedDomainRelativeFiles =
    [
        $"{RepoPaths.CapabilitiesRoot}/Core/Domain/ItemFailure.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Domain/BatchResult.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Business/HttpFailurePolicy.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Business/BudgetBandProfile.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/IFeatureFlagEvaluator.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/IFeatureFlagSource.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FlagCatalog.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FeatureFlagDefinition.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FlagTargetingRule.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FlagEvaluationContext.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FlagEvaluationResult.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FlagSnapshot.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FlagRuleEngine.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FlagRuleMatch.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FlagBooleanParser.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/StickyBucketHash.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FeatureFlagErrors.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FeatureFlagKeyMapping.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FeatureFlagShortcuts.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Capabilities/CapabilityDeclaration.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Capabilities/CapabilityCatalog.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Capabilities/SourceCapabilityManifest.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Capabilities/CapabilityEvaluator.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Terminology/LocalizedTerm.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Terminology/TermForm.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Terminology/SourceLexicon.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Terminology/LexiconResolver.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Analysis/Winnability/WinnabilityProfile.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Analysis/Winnability/WinnabilityModels.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Analysis/Winnability/WinnabilityEngine.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Analysis/ProfileCompleteness/ProfileCompletenessEngine.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Sources/PlatformEnablement.cs",
        $"{RepoPaths.FoundationRoot}/Core/Access/AccessAuditTrail.cs",
        $"{RepoPaths.FoundationRoot}/Core/Access/AccessContext.cs",
        $"{RepoPaths.FoundationRoot}/Core/Access/AccessEnums.cs",
        $"{RepoPaths.FoundationRoot}/Core/Access/AccessErrors.cs",
        $"{RepoPaths.FoundationRoot}/Core/Access/AccessPipeline.cs",
        $"{RepoPaths.FoundationRoot}/Core/Access/AccessPipelineBuilder.cs",
        $"{RepoPaths.FoundationRoot}/Core/Access/AccessVerdict.cs",
        $"{RepoPaths.FoundationRoot}/Core/Access/IAccessSoul.cs",
        $"{RepoPaths.FoundationRoot}/Core/Access/Snapshots.cs",
        $"{RepoPaths.FoundationRoot}/Core/Access/SnapshotSources.cs",
        $"{RepoPaths.FoundationRoot}/Core/Access/SoulStepOutcome.cs",
        $"{RepoPaths.FoundationRoot}/Core/Configuration/ConfigBoundConstraint.cs",
        $"{RepoPaths.FoundationRoot}/Core/Configuration/ConfigClampOutcome.cs",
        $"{RepoPaths.FoundationRoot}/Core/Configuration/EffectiveConfigResolver.cs",
        $"{RepoPaths.FoundationRoot}/Core/Configuration/EffectiveNumericResolution.cs",
        $"{RepoPaths.FoundationRoot}/Core/Configuration/IConfigBoundsContributor.cs",
        $"{RepoPaths.FoundationRoot}/Core/Configuration/ISurfaceConfigEnvelope.cs",
        $"{RepoPaths.FoundationRoot}/Core/Configuration/NumericBound.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Access/AccessPipelineComposition.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Access/AccessSoulPorts.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Access/AccessSouls.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Access/AccessVerdictFacade.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/ConfigBounds/ConfigBoundsComposition.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/ConfigBounds/SurfaceConfigEnvelopes.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Transport/AutoTransportLadderPolicy.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Transport/TransportLadderDecider.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Transport/TransportLadderDecision.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Transport/TransportLadderFacts.cs",
        "apps/admin/src/MostaqlK.Admin/Ingestion/SourceAccessPolicy.cs",
        $"{RepoPaths.MauiSharedRoot}/Services/SourceMorph.cs",
        $"{RepoPaths.MauiSharedRoot}/Services/Onboarding/OnboardingStateService.cs",
    ];

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path strings
    {
        VerifyProjectLayoutAndScanFloor(check, root);
        VerifyShapesIsolationAndConstructors(check, root);
        VerifyCatalogParity(check, root);
        VerifyRawClrAbsenceInBrandsShapesAndDomain(check, root);
        VerifyRepoWideRawClrBoundaries(check, root);
        VerifyReflectionPureDomainAndBrands(check);
    }

    private static void VerifyProjectLayoutAndScanFloor(Action<string, bool, string?> check, string root)
    {
        string legacyEngineTypesDir = Path.Combine(root, "packages", "MostaqlK.Engine", "Core", "Types");
        check("typing-tiers: legacy packages/MostaqlK.Engine/Core/Types directory is removed",
            !Directory.Exists(legacyEngineTypesDir),
            legacyEngineTypesDir);

        string[] scanRoots =
        [
            .. RepoPaths.AllCoreTierRoots.Select(t => RepoPaths.TierPath(root, t)),
            Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin"),
            RepoPaths.TierPath(root, RepoPaths.TelegramRoot),
            .. RepoPaths.AllMauiClientRoots.Select(c => RepoPaths.TierPath(root, c)),
        ];

        int totalScanned = 0;
        var duplicatePrimitivesDirs = new List<string>();
        var implicitRawViolations = new List<string>();

        foreach (string scanRoot in scanRoots)
        {
            if (!Directory.Exists(scanRoot))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(scanRoot, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/tests/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/tools/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                totalScanned++;

                if (!rel.StartsWith($"{RepoPaths.TypesRoot}/Primitives/", StringComparison.Ordinal)
                    && !rel.StartsWith($"{RepoPaths.FoundationRoot}/Core/Primitives/", StringComparison.Ordinal)
                    && (rel.Contains("/Primitives/", StringComparison.Ordinal)
                        || rel.EndsWith("BooleanPrimitives.cs", StringComparison.Ordinal)))
                {
                    duplicatePrimitivesDirs.Add(rel);
                }

                if (rel.StartsWith("packages/MostaqlK.Types/", StringComparison.Ordinal))
                {
                    string content = File.ReadAllText(file);
                    if (ForbiddenImplicitRawOperatorPattern().IsMatch(content))
                    {
                        implicitRawViolations.Add(rel);
                    }
                }
            }
        }

        check($"typing-tiers: scanned >= {MinProductionFilesScanned} production C# files across 5-Tier Libraries/Admin/MAUI",
            totalScanned >= MinProductionFilesScanned,
            $"{totalScanned} files scanned");

        check("typing-tiers: zero duplicate /typing Primitives directories under Core tiers or apps/*",
            duplicatePrimitivesDirs.Count == 0,
            string.Join(", ", duplicatePrimitivesDirs));

        check("typing-tiers: MostaqlK.Types declares zero implicit operators back to raw CLR primitives",
            implicitRawViolations.Count == 0,
            string.Join(", ", implicitRawViolations));
    }

    private static void VerifyShapesIsolationAndConstructors(Action<string, bool, string?> check, string root)
    {
        string shapesDir = RepoPaths.TypesPath(root, "Shapes");
        var shapesViolations = new List<string>();
        int shapesCount = 0;

        if (Directory.Exists(shapesDir))
        {
            foreach (string file in Directory.EnumerateFiles(shapesDir, "*.cs", SearchOption.AllDirectories))
            {
                shapesCount++;
                string raw = File.ReadAllText(file);
                Match match = ShapesForbiddenPrimitivesPattern().Match(raw);
                if (match.Success)
                {
                    shapesViolations.Add($"{Path.GetFileName(file)}:{match.Value}");
                }
            }
        }

        check("typing-tiers: Shapes/ never imports Primitives or touches Plain*/UtcInstant/EnumPrimitives",
            shapesCount >= 2 && shapesViolations.Count == 0,
            $"shapesFiles={shapesCount} violations=[{string.Join(", ", shapesViolations)}]");

        var publicCtorViolations = new List<string>();
        foreach (Type refined in RefinedTier1Types)
        {
            if (refined.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Length > 0)
            {
                publicCtorViolations.Add(refined.Name);
            }
        }

        Assembly typesAssembly = typeof(PlainString).Assembly;
        foreach (Type brand in typesAssembly.GetExportedTypes()
            .Where(t => string.Equals(t.Namespace, "MostaqlK.Types.Brands", StringComparison.Ordinal) && t.IsValueType))
        {
            if (brand.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Length > 0)
            {
                publicCtorViolations.Add(brand.Name);
            }
        }

        check("typing-tiers: all Tier-1 refined primitives and Tier-2 value-object Brands hide public constructors",
            publicCtorViolations.Count == 0,
            string.Join(", ", publicCtorViolations));
    }

    private static void VerifyCatalogParity(Action<string, bool, string?> check, string root)
    {
        string catalogPath = Path.Combine(root, "docs", "TYPES_CATALOG.md");
        check("typing-tiers: docs/TYPES_CATALOG.md exists", File.Exists(catalogPath), catalogPath);

        string catalogText = File.Exists(catalogPath) ? File.ReadAllText(catalogPath) : string.Empty;
        Assembly typesAssembly = typeof(PlainString).Assembly;

        var publicTypes = typesAssembly.GetExportedTypes()
            .Where(t => t.Namespace is "MostaqlK.Types.Primitives" or "MostaqlK.Types.Brands" or "MostaqlK.Types.Shapes")
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

        var missingFromCatalog = new List<string>();
        foreach (Type type in publicTypes)
        {
            if (type.IsNested)
            {
                continue;
            }

            string backtickName = FormatCatalogBacktickName(type);
            if (!catalogText.Contains(backtickName, StringComparison.Ordinal))
            {
                missingFromCatalog.Add(backtickName);
            }
        }

        check($"typing-tiers: docs/TYPES_CATALOG.md documents all >= {MinCatalogedPublicTypes} public types in MostaqlK.Types (100% parity)",
            publicTypes.Count >= MinCatalogedPublicTypes && missingFromCatalog.Count == 0,
            $"publicTypes={publicTypes.Count}, missing=[{string.Join(", ", missingFromCatalog)}]");
    }

    private static void VerifyRawClrAbsenceInBrandsShapesAndDomain(Action<string, bool, string?> check, string root)
    {
        var filesToScan = new List<string>();

        string brandsDir = RepoPaths.TypesPath(root, "Brands");
        if (Directory.Exists(brandsDir))
        {
            filesToScan.AddRange(Directory.EnumerateFiles(brandsDir, "*.cs", SearchOption.AllDirectories));
        }

        string shapesDir = RepoPaths.TypesPath(root, "Shapes");
        if (Directory.Exists(shapesDir))
        {
            filesToScan.AddRange(Directory.EnumerateFiles(shapesDir, "*.cs", SearchOption.AllDirectories));
        }

        foreach (string rel in AuditedDomainRelativeFiles)
        {
            string fullPath = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            filesToScan.Add(fullPath);
        }

        var missingFiles = new List<string>();
        var violations = new List<string>();

        foreach (string file in filesToScan.OrderBy(static f => f, StringComparer.Ordinal))
        {
            string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (!File.Exists(file))
            {
                missingFiles.Add(rel);
                continue;
            }

            string stripped = StripCommentsPreservingNewlines(File.ReadAllText(file));
            foreach (Match match in MemberHeaderPattern().Matches(stripped))
            {
                string header = Regex.Replace(match.Value, @"\s+", " ").Trim();
                if (!RawClrTypeTokenPattern().IsMatch(header))
                {
                    continue;
                }

                if (header.Contains("ToString()", StringComparison.Ordinal)
                    || header.Contains("Equals(", StringComparison.Ordinal)
                    || header.Contains("GetHashCode(", StringComparison.Ordinal)
                    || IsExemptPredicateHeader(header))
                {
                    continue;
                }

                violations.Add($"{rel}: {header}");
            }
        }

        check("typing-tiers: all audited Brands/, Shapes/, and non-boundary Domain files exist on disk",
            missingFiles.Count == 0 && filesToScan.Count >= 35,
            $"scanned={filesToScan.Count}, missing=[{string.Join(", ", missingFiles)}]");

        check("typing-tiers: zero raw CLR primitives on public/internal headers in Brands/, Shapes/, and audited Domain modules",
            violations.Count == 0,
            string.Join(" | ", violations));
    }

    private static string[] GetProductionScanRoots(string root) =>
    [
        .. RepoPaths.AllCoreTierRoots.Select(t => RepoPaths.TierPath(root, t)),
        Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin"),
        RepoPaths.TierPath(root, RepoPaths.TelegramRoot),
        .. RepoPaths.AllMauiClientRoots.Select(c => RepoPaths.TierPath(root, c)),
    ];

    private static void VerifyRepoWideRawClrBoundaries(Action<string, bool, string?> check, string root)
    {
        var violations = new List<string>();
        int nonBoundaryFilesScanned = 0;

        foreach (string scanRoot in GetProductionScanRoots(root))
        {
            if (!Directory.Exists(scanRoot))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(scanRoot, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (IsExcludedFromProductionScan(rel) || IsSystemBoundaryRelativePath(rel))
                {
                    continue;
                }

                nonBoundaryFilesScanned++;
                string stripped = StripCommentsPreservingNewlines(File.ReadAllText(file));
                foreach (Match match in MemberHeaderPattern().Matches(stripped))
                {
                    string header = Regex.Replace(match.Value, @"\s+", " ").Trim();
                    if (!RawClrTypeTokenPattern().IsMatch(header) || IsExemptMemberHeader(header))
                    {
                        continue;
                    }

                    violations.Add($"{rel}: {header}");
                }
            }
        }

        check($"typing-tiers: repo-wide scan covered >= 200 non-boundary production files",
            nonBoundaryFilesScanned >= 200,
            $"{nonBoundaryFilesScanned} files scanned");

        check("typing-tiers: zero raw CLR primitives on public/internal headers outside classified System/Framework boundaries",
            violations.Count == 0,
            string.Join(" | ", violations));
    }

    private static bool IsExcludedFromProductionScan(string rel) =>
        rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/tests/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/tools/", StringComparison.OrdinalIgnoreCase)
        || rel.Contains("/MostaqlK.UITests/", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".razor.cs", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith("Attribute.cs", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith("Attributes.cs", StringComparison.OrdinalIgnoreCase);

    private static bool IsExemptMemberHeader(string header) =>
        header.Contains("ToString()", StringComparison.Ordinal)
        || header.Contains("Equals(", StringComparison.Ordinal)
        || header.Contains("GetHashCode(", StringComparison.Ordinal)
        || header.Contains(" const ", StringComparison.Ordinal)
        || header.StartsWith("const ", StringComparison.Ordinal)
        || header.Contains(" enum ", StringComparison.Ordinal)
        || Regex.IsMatch(header, @"\bMain\s*\(", RegexOptions.CultureInvariant)
        || IsExemptPredicateHeader(header);

    // Only the .NET Try*(..., out ...) pattern keeps a raw bool return; domain predicates
    // (Is*/Has*/Try* without out) must return PlainBool.
    private static bool IsExemptPredicateHeader(string header) =>
        PredicateHeaderPattern().IsMatch(header) && OutParameterPattern().IsMatch(header);

    // Boundary zones mirror docs/TYPES_CATALOG.md "Boundary vs. Domain Classification": raw CLR
    // primitives are permitted only where external I/O, storage, serialization, OS platform APIs,
    // or UI/framework binding mandates them. Everything else must speak MostaqlK.Types.
    private static bool IsSystemBoundaryRelativePath(string rel)
    {
        const StringComparison O = StringComparison.Ordinal;

        if (rel.StartsWith("packages/MostaqlK.Types/Primitives/", O))
        {
            return true;
        }

        // Core/Platform (OS identity strings), Core/Diagnostics (native crash/watchdog
        // policy state), Core/Primitives (CanonicalTimestamp/CanonicalEnum wire-edge
        // Try*/Format helpers), and Core/Environment (env vars are strings by nature —
        // the module IS the configuration boundary) are the remaining raw-CLR
        // boundaries in Foundation. Languages/, Shorthands/, Utilities/, Conventions/,
        // and Infrastructure/ are fully typed and are scanned like any other domain code.
        if (rel.StartsWith("packages/MostaqlK.Foundation/Core/Platform/", O)
            || rel.StartsWith("packages/MostaqlK.Foundation/Core/Diagnostics/", O)
            || rel.StartsWith("packages/MostaqlK.Foundation/Core/Primitives/", O)
            || rel.StartsWith("packages/MostaqlK.Foundation/Core/Environment/", O))
        {
            return true;
        }

        if (rel.StartsWith("capabilities/MostaqlK.Capabilities/Core/Parsing/", O)
            || rel.StartsWith("capabilities/MostaqlK.Capabilities/Core/Formatting/", O)
            || rel.EndsWith("capabilities/MostaqlK.Capabilities/Core/Canonical/CanonicalValueNormalizer.cs", O))
        {
            return true;
        }

        if (rel.StartsWith("runtime/MostaqlK.Runtime/Infrastructure/", O)
            || rel.StartsWith("runtime/MostaqlK.Runtime/Core/Parsing/", O)
            || rel.StartsWith("runtime/MostaqlK.Runtime/Services/Diagnostics/", O))
        {
            return true;
        }

        if (rel.StartsWith("sources/", O) && !IsSourcesDomainRelativePath(rel))
        {
            return true;
        }

        if (rel.StartsWith("apps/admin/src/MostaqlK.Admin/", O))
        {
            return IsAdminBoundaryRelativePath(rel);
        }

        if (rel.StartsWith($"{RepoPaths.TelegramRoot}/", O))
        {
            return IsTelegramBoundaryRelativePath(rel[(RepoPaths.TelegramRoot.Length + 1)..]);
        }

        if (rel.StartsWith($"{RepoPaths.MauiSharedRoot}/", O))
        {
            return IsMauiBoundaryRelativePath(rel[(RepoPaths.MauiSharedRoot.Length + 1)..]);
        }

        if (rel.StartsWith($"{RepoPaths.DesktopRoot}/", O))
        {
            return IsMauiBoundaryRelativePath(rel[(RepoPaths.DesktopRoot.Length + 1)..]);
        }

        if (rel.StartsWith($"{RepoPaths.MobileRoot}/", O))
        {
            return IsMauiBoundaryRelativePath(rel[(RepoPaths.MobileRoot.Length + 1)..]);
        }

        return false;
    }

    // Sources modules are wire adapters (HTML/DOM, JSON-LD, HTTP) except their typed surface:
    // the source facade, query vocabulary, profile-canon definitions, and Medallion projectors.
    private static bool IsSourcesDomainRelativePath(string rel)
    {
        string fileName = rel[(rel.LastIndexOf('/') + 1)..];
        return fileName.EndsWith("Source.cs", StringComparison.Ordinal)
            || fileName.EndsWith("QueryVocabulary.cs", StringComparison.Ordinal)
            || fileName.EndsWith("ProfileCanon.cs", StringComparison.Ordinal)
            || fileName.EndsWith("Projector.cs", StringComparison.Ordinal);
    }

    // Decision D5: apps/telegram uses the same boundary discipline as Admin and MAUI.
    // Only wire/framework/UI-copy edges stay raw CLR; Core/, Access/, Application/,
    // FeatureFlags/, and Ports/ are scanned with full strictness.
    private static bool IsTelegramBoundaryRelativePath(string rest)
    {
        int slash = rest.IndexOf('/');
        string top = slash < 0 ? rest : rest[..slash];
        return top is "Infrastructure" or "Configuration" or "Hosting" or "Localization" or "Ports"
            || string.Equals(rest, "Program.cs", StringComparison.Ordinal);
    }

    private static bool IsAdminBoundaryRelativePath(string rel)
    {
        const string adminPrefix = "apps/admin/src/MostaqlK.Admin/";
        string rest = rel[adminPrefix.Length..];
        int slash = rest.IndexOf('/');
        string top = slash < 0 ? rest : rest[..slash];

        // Analytics/TypedArgs.cs is the deliberate raw-literal -> typed-args coercion adapter
        // (K/NES/PS/PI/PL/PD/PDB/PB/SID/SPID/FD/NND/FP) shared by analytics call sites.
        if (string.Equals(rest, "Analytics/TypedArgs.cs", StringComparison.Ordinal))
        {
            return true;
        }

        // Jobs/ is the Hangfire job contract: dispatcher parameters are serialized into
        // Hangfire's Newtonsoft-based job store, which cannot round-trip System.Text.Json
        // brand converters, so wire values stay raw strings at that boundary.
        return top is "Components" or "Api" or "Hangfire" or "Configuration" or "Security"
            or "Persistence" or "Pages" or "Infrastructure" or "Jobs"
            || string.Equals(rest, "Program.cs", StringComparison.Ordinal);
    }

    private static bool IsMauiBoundaryRelativePath(string rest)
    {

        // UI/ stays a boundary zone: MAUI BindableProperty/dependency-property and XAML
        // resource surfaces mandate raw CLR member types (GetValue casts, DynamicResource keys).
        if (rest.StartsWith("Platforms/", StringComparison.Ordinal)
            || rest.StartsWith("UI/", StringComparison.Ordinal)
            || rest.StartsWith("Core/Platform/", StringComparison.Ordinal)
            || rest.StartsWith("Infrastructure/Notifications/", StringComparison.Ordinal)
            || rest.StartsWith("Infrastructure/Security/", StringComparison.Ordinal)
            || rest.StartsWith("Services/Diagnostics/", StringComparison.Ordinal))
        {
            return true;
        }

        // XAML {Binding} / compiled-binding edge: view models and views exchange raw CLR values
        // with the XAML framework; typed Brands are converted at that edge.
        return rest.Contains("/ViewModels/", StringComparison.Ordinal)
            || rest.Contains("/Views/", StringComparison.Ordinal)
            || string.Equals(rest, "MauiProgram.cs", StringComparison.Ordinal);
    }

    private static void VerifyReflectionPureDomainAndBrands(Action<string, bool, string?> check)
    {
        var reflectionViolations = new List<string>();
        Assembly typesAssembly = typeof(PlainString).Assembly;

        var typesToAudit = typesAssembly.GetExportedTypes()
            .Where(t => t.Namespace is "MostaqlK.Types.Brands" or "MostaqlK.Types.Shapes")
            .Concat(AuditedPureDomainTypes)
            .Distinct()
            .ToList();

        foreach (Type type in typesToAudit)
        {
            if (type.IsEnum || typeof(MulticastDelegate).IsAssignableFrom(type))
            {
                continue;
            }

            bool isJsonConverter = IsJsonConverterType(type);

            foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if ((!field.IsPublic && !field.IsAssembly) || field.IsSpecialName)
                {
                    continue;
                }

                if (ContainsRawClrType(field.FieldType))
                {
                    reflectionViolations.Add($"field {type.Name}.{field.Name} ({field.FieldType.Name})");
                }
            }

            foreach (PropertyInfo prop in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                MethodInfo? getter = prop.GetGetMethod(nonPublic: true);
                if (getter is null || (!getter.IsPublic && !getter.IsAssembly))
                {
                    continue;
                }

                if (ContainsRawClrType(prop.PropertyType))
                {
                    reflectionViolations.Add($"prop {type.Name}.{prop.Name} ({prop.PropertyType.Name})");
                }
            }

            foreach (ConstructorInfo ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (!ctor.IsPublic && !ctor.IsAssembly)
                {
                    continue;
                }

                foreach (ParameterInfo param in ctor.GetParameters())
                {
                    if (ContainsRawClrType(param.ParameterType))
                    {
                        reflectionViolations.Add($"ctor {type.Name}({param.ParameterType.Name} {param.Name})");
                    }
                }
            }

            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if ((!method.IsPublic && !method.IsAssembly) || method.IsSpecialName)
                {
                    continue;
                }

                if (method.Name is "ToString" or "Equals" or "GetHashCode" or "<Clone>$" or "PrintMembers")
                {
                    continue;
                }

                if (isJsonConverter && method.Name is "Read" or "Write")
                {
                    continue;
                }

                if (method.ReturnType == typeof(bool) && (method.Name.StartsWith("Try", StringComparison.Ordinal)
                    || method.Name.StartsWith("Is", StringComparison.Ordinal)
                    || method.Name.StartsWith("Has", StringComparison.Ordinal)))
                {
                    foreach (ParameterInfo param in method.GetParameters())
                    {
                        if (!param.IsOut && ContainsRawClrType(param.ParameterType))
                        {
                            reflectionViolations.Add($"param {type.Name}.{method.Name}({param.ParameterType.Name} {param.Name})");
                        }
                    }

                    continue;
                }

                if (ContainsRawClrType(method.ReturnType))
                {
                    reflectionViolations.Add($"return {type.Name}.{method.Name} -> {method.ReturnType.Name}");
                }

                foreach (ParameterInfo param in method.GetParameters())
                {
                    if (ContainsRawClrType(param.ParameterType))
                    {
                        reflectionViolations.Add($"param {type.Name}.{method.Name}({param.ParameterType.Name} {param.Name})");
                    }
                }
            }
        }

        var implicitRawReflectionViolations = new List<string>();
        foreach (Type exportedType in typesAssembly.GetExportedTypes())
        {
            foreach (MethodInfo method in exportedType.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (string.Equals(method.Name, "op_Implicit", StringComparison.Ordinal)
                    && RawClrTypes.Contains(method.ReturnType))
                {
                    implicitRawReflectionViolations.Add($"{exportedType.Name} -> {method.ReturnType.Name}");
                }
            }
        }

        check("typing-tiers: reflection confirms zero implicit operators back to raw CLR primitives in MostaqlK.Types",
            implicitRawReflectionViolations.Count == 0,
            string.Join(", ", implicitRawReflectionViolations));

        check("typing-tiers: reflection audit confirms zero raw CLR types across Types.{Brands,Shapes} and Audited Pure Domain",
            typesToAudit.Count >= 60 && reflectionViolations.Count == 0,
            $"auditedTypes={typesToAudit.Count}, violations=[{string.Join(" | ", reflectionViolations)}]");
    }

    private static bool ContainsRawClrType(Type type)
    {
        if (RawClrTypes.Contains(type))
        {
            return true;
        }

        Type? nullableInner = Nullable.GetUnderlyingType(type);
        if (nullableInner is not null)
        {
            return ContainsRawClrType(nullableInner);
        }

        if (type.IsByRef && type.GetElementType() is { } byRefInner)
        {
            return ContainsRawClrType(byRefInner);
        }

        if (type.IsArray && type.GetElementType() is { } elementType)
        {
            return ContainsRawClrType(elementType);
        }

        if (type.IsGenericType)
        {
            foreach (Type genericArg in type.GetGenericArguments())
            {
                if (ContainsRawClrType(genericArg))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsJsonConverterType(Type type)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            if (string.Equals(current.Name, "JsonConverter", StringComparison.Ordinal)
                || (current.IsGenericType && current.GetGenericTypeDefinition().Name.StartsWith("JsonConverter`", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    private static string FormatCatalogBacktickName(Type type)
    {
        if (!type.IsGenericType)
        {
            return $"`{type.Name}`";
        }

        string bare = type.Name[..type.Name.IndexOf('`')];
        string args = string.Join(", ", type.GetGenericArguments().Select(static a => a.Name));
        return $"`{bare}<{args}>`";
    }

    private static string StripCommentsPreservingNewlines(string source) =>
        Regex.Replace(source, @"//.*?$|/\*[\s\S]*?\*/", static m =>
            Regex.Replace(m.Value, @"[^\r\n]", " "),
            RegexOptions.Multiline);
}
