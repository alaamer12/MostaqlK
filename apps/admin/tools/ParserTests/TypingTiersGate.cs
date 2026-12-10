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
/// <c>apps/admin/src/MostaqlK.Admin</c>, and <c>apps/maui</c>.
/// Verifies three-tier dependency direction (<c>Shapes -&gt; Brands -&gt; Primitives</c>), private
/// refined constructors, absence of implicit raw CLR unwrapping operators, 100% parity with
/// <c>docs/TYPES_CATALOG.md</c>, and zero raw CLR primitive leaks in <c>Brands/</c>,
/// <c>Shapes/</c>, and audited pure domain modules.
/// </summary>
internal static partial class TypingTiersGate
{
    private const int MinProductionFilesScanned = 500;
    private const int MinCatalogedPublicTypes = 50;

    [GeneratedRegex(@"(?m)^[ \t]*(?:public|internal)\b[^{};=>]+", RegexOptions.CultureInvariant)]
    private static partial Regex MemberHeaderPattern();

    [GeneratedRegex(@"\b(string|int|long|decimal|double|bool|DateTimeOffset)\b", RegexOptions.CultureInvariant)]
    private static partial Regex RawClrTypeTokenPattern();

    [GeneratedRegex(@"\bbool\s+(?:Try|Is|Has)\w*\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex PredicateHeaderPattern();

    [GeneratedRegex(@"\bimplicit\s+operator\s+(?:string|int|long|decimal|double|bool|DateTimeOffset)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ForbiddenImplicitRawOperatorPattern();

    [GeneratedRegex(@"\bMostaqlK\.Types\.Primitives\b|\bPlain(?:String|Int|Long|Decimal|Double|Bool)\b|\bUtcInstant\b|\bEnumPrimitives\b", RegexOptions.CultureInvariant)]
    private static partial Regex ShapesForbiddenPrimitivesPattern();

    private static readonly HashSet<Type> RawClrTypes =
    [
        typeof(string),
        typeof(int),
        typeof(long),
        typeof(decimal),
        typeof(double),
        typeof(bool),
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
    ];

    private static readonly Type[] AuditedPureDomainTypes =
    [
        typeof(ItemFailure),
        typeof(BatchResult<>),
        typeof(HttpFailureOutcome),
        typeof(HttpFailurePolicy),
        typeof(BudgetBandSpec),
        typeof(BudgetBandProfile),
        typeof(FeatureFlags),
        typeof(IFeatureFlagEvaluator),
        typeof(FeatureFlagEvaluator),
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
        typeof(MostaqlK.Core.Sources.PlatformEnablementResult),
        typeof(MostaqlK.Core.Sources.PlatformEnablement),
    ];

    private static readonly string[] AuditedDomainRelativeFiles =
    [
        $"{RepoPaths.CapabilitiesRoot}/Core/Domain/ItemFailure.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Domain/BatchResult.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Business/HttpFailurePolicy.cs",
        $"{RepoPaths.CapabilitiesRoot}/Core/Business/BudgetBandProfile.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FeatureFlags.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/IFeatureFlagEvaluator.cs",
        $"{RepoPaths.FoundationRoot}/Core/FeatureFlags/FeatureFlagEvaluator.cs",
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
        $"{RepoPaths.CapabilitiesRoot}/Core/Sources/PlatformEnablement.cs",
        "apps/admin/src/MostaqlK.Admin/Ingestion/SourceAccessPolicy.cs",
        "apps/maui/Services/SourceMorph.cs",
        "apps/maui/Services/Onboarding/OnboardingStateService.cs",
    ];

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        VerifyProjectLayoutAndScanFloor(check, root);
        VerifyShapesIsolationAndConstructors(check, root);
        VerifyCatalogParity(check, root);
        VerifyRawClrAbsenceInBrandsShapesAndDomain(check, root);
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
            Path.Combine(root, "apps", "maui"),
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
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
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

        check($"typing-tiers: scanned >= {MinProductionFilesScanned} production C# files across Types/Engine/Admin/MAUI",
            totalScanned >= MinProductionFilesScanned,
            $"{totalScanned} files scanned");

        check("typing-tiers: zero duplicate /typing Primitives directories under Engine Core or apps/*",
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
                    || header.Contains("GetHashCode()", StringComparison.Ordinal)
                    || PredicateHeaderPattern().IsMatch(header))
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

        check("typing-tiers: reflection audit confirms zero raw CLR types across Types.{Brands,Shapes} and Engine Pure Domain",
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
