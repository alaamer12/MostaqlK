using System.Text.RegularExpressions;
using MostaqlK.Core.Languages;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace ParserTests;

/// <summary>
/// Drift gate enforcing the downward-only Bugfree Core layer dependency chain
/// (<c>Conventions -&gt; Primitives -&gt; Shorthands -&gt; Business</c>), banning raw
/// unguarded parsing, timestamp formatting, key-normalization, duplicated digit/diacritic
/// loops, and hardcoded normalizer vocabularies across Engine, Admin, and MAUI production code,
/// and validating <c>Core/Languages</c> pack tree invariants.
/// </summary>
internal static partial class BugfreeLayerAndGuardGate
{
    [GeneratedRegex(@"\bMostaqlK\.Core\.(Primitives|Shorthands|Business)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ConventionsForbiddenRefs();

    [GeneratedRegex(@"\bMostaqlK\.Core\.(Shorthands|Business)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex PrimitivesForbiddenRefs();

    [GeneratedRegex(@"\bMostaqlK\.Core\.Business\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ShorthandsForbiddenRefs();

    [GeneratedRegex(@"\bDateTimeOffset\.(?:Try)?Parse\s*\(", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex BareDateTimeOffsetParsePattern();

    [GeneratedRegex(@"\bDateTime\.(?:Try)?Parse\s*\(", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex BareDateTimeParsePattern();

    [GeneratedRegex(@"\bEnum\.(?:Try)?Parse\s*[<(]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex BareEnumParsePattern();

    [GeneratedRegex(@"\.ToString\s*\(\s*""[Oo]""\s*(?:,|\))", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RawRoundtripIsoFormatPattern();

    [GeneratedRegex(@"\.Trim\s*\(\s*\)\s*\.ToLower(?:Invariant)?\s*\(\s*\)|\.ToLower(?:Invariant)?\s*\(\s*\)\s*\.Trim\s*\(\s*\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex InlineTrimLowerPattern();

    [GeneratedRegex(@"ArabicIndicDigits|ExtendedArabicIndicDigits|""٠١٢٣٤٥٦٧٨٩""|""۰۱۲۳۴۵۶۷۸۹""|\[٠١٢٣٤٥٦٧٨٩\]|'\\u0660'|\b0x0660\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DuplicatedArabicDigitLoopPattern();

    [GeneratedRegex(@"\\u064B-\\u065F|\[\\u064B", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DuplicatedArabicDiacriticsRegexPattern();

    [GeneratedRegex(@"\bstatic\s+(?:readonly\s+)?(?:string\[\]|IReadOnlyList<string>|IReadOnlySet<string>|FrozenSet<string>|HashSet<string>|IReadOnlyDictionary<string,|FrozenDictionary<string,|Dictionary<string,|QualitativeBudgetArabicLabels|ZeroProposalMarkers)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex StaticVocabularyArrayFieldPattern();

    [GeneratedRegex(@"[\u0600-\u06FF]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ArabicScriptCharacterPattern();

    public static void Verify(Action<string, bool, string?> check, string root) // boundary: gate report callback + repo-root path strings
    {
        VerifyCoreLayerHierarchy(check, root);
        VerifyBugfreeGuards(check, root);
        VerifyCanonicalNormalizerPurity(check, root);
        VerifyLanguageTreeContracts(check, root);
        VerifyRepositoryUtcTimestamps(check, root);
    }

    private static void VerifyCoreLayerHierarchy(Action<string, bool, string?> check, string root)
    {
        (string Subdir, Func<Regex> ForbiddenPattern)[] layers =
        [
            ("Conventions", ConventionsForbiddenRefs),
            ("Primitives", PrimitivesForbiddenRefs),
            ("Shorthands", ShorthandsForbiddenRefs),
        ];

        int layerFilesScanned = 0;
        var violations = new List<string>();

        foreach ((string subdir, Func<Regex> forbiddenPattern) in layers)
        {
            string dir = RepoPaths.FoundationPath(root, "Core", subdir);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                layerFilesScanned++;
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (IsCommentLine(lines[i]))
                    {
                        continue;
                    }

                    Match match = forbiddenPattern().Match(lines[i]);
                    if (match.Success)
                    {
                        violations.Add($"{rel}:{i + 1} references {match.Value}");
                    }
                }
            }
        }

        check("bugfree-layers: scanned Core layer files",
            layerFilesScanned >= 8,
            $"{layerFilesScanned} files scanned");

        check("bugfree-layers: Core Conventions/Primitives/Shorthands only depend downward",
            violations.Count == 0,
            string.Join(" | ", violations));
    }

    private static void VerifyBugfreeGuards(Action<string, bool, string?> check, string root)
    {
        string[] scanRoots =
        [
            .. RepoPaths.AllCoreTierRoots.Select(t => RepoPaths.TierPath(root, t)),
            Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin"),
            RepoPaths.TierPath(root, RepoPaths.TelegramRoot),
            .. RepoPaths.AllMauiClientRoots.Select(c => RepoPaths.TierPath(root, c)),
        ];

        int scanned = 0;
        var parseViolations = new List<string>();
        var timestampViolations = new List<string>();
        var normalizationViolations = new List<string>();
        var regexViolations = new List<string>();
        var digitLoopViolations = new List<string>();
        var diacriticRegexViolations = new List<string>();

        foreach (string dir in scanRoots)
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/tests/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/ParserTests/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/MostaqlK.UITests/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith($"{RepoPaths.DesktopRoot}/tools/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith($"{RepoPaths.MobileRoot}/tools/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith($"{RepoPaths.TelegramRoot}/tools/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                scanned++;

                bool isPrimitives = rel.StartsWith($"{RepoPaths.FoundationRoot}/Core/Primitives/", StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith($"{RepoPaths.TypesRoot}/Primitives/", StringComparison.OrdinalIgnoreCase);
                bool isTextNormalization = string.Equals(
                    rel,
                    $"{RepoPaths.FoundationRoot}/Core/Primitives/TextNormalization.cs",
                    StringComparison.OrdinalIgnoreCase);
                bool isStringNormalization = string.Equals(
                    rel,
                    $"{RepoPaths.FoundationRoot}/Core/Utilities/StringNormalization.cs",
                    StringComparison.OrdinalIgnoreCase);
                // InteractionLogger intentionally writes local-offset "O" log prefixes pinned by TestFaultDigestFormatMatchesTheSink.
                bool isInteractionLogger = string.Equals(
                    rel,
                    $"{RepoPaths.RuntimeRoot}/Services/Diagnostics/InteractionLogger.cs",
                    StringComparison.OrdinalIgnoreCase);
                bool isDecimalRangeParser = string.Equals(
                    rel,
                    $"{RepoPaths.FoundationRoot}/Core/Primitives/DecimalRangeParser.cs",
                    StringComparison.OrdinalIgnoreCase);
                bool isDetailSchemaRenderer = string.Equals(
                    rel,
                    $"{RepoPaths.RuntimeRoot}/Features/Projects/ViewModels/DetailSchemaRenderer.cs",
                    StringComparison.OrdinalIgnoreCase);

                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (IsCommentLine(lines[i]))
                    {
                        continue;
                    }

                    if (!isPrimitives)
                    {
                        if (BareDateTimeOffsetParsePattern().IsMatch(lines[i]))
                        {
                            parseViolations.Add($"{rel}:{i + 1} DateTimeOffset.(Try)Parse");
                        }

                        if (BareDateTimeParsePattern().IsMatch(lines[i]))
                        {
                            parseViolations.Add($"{rel}:{i + 1} DateTime.(Try)Parse");
                        }

                        if (BareEnumParsePattern().IsMatch(lines[i]))
                        {
                            parseViolations.Add($"{rel}:{i + 1} Enum.(Try)Parse");
                        }

                        if (!isInteractionLogger && RawRoundtripIsoFormatPattern().IsMatch(lines[i]))
                        {
                            timestampViolations.Add($"{rel}:{i + 1} raw ToString(\"O\")");
                        }

                        if (InlineTrimLowerPattern().IsMatch(lines[i]))
                        {
                            normalizationViolations.Add($"{rel}:{i + 1} inline Trim().ToLower()");
                        }
                    }

                    if (!isDecimalRangeParser
                        && lines[i].Contains(@"@""\d[\d,]*(?:\.\d+)?""", StringComparison.Ordinal))
                    {
                        regexViolations.Add($"{rel}:{i + 1} duplicated DecimalRangeParser regex");
                    }

                    if (!isTextNormalization
                        && !(isDetailSchemaRenderer && lines[i].Contains(">= '٠'", StringComparison.Ordinal))
                        && DuplicatedArabicDigitLoopPattern().IsMatch(lines[i]))
                    {
                        digitLoopViolations.Add($"{rel}:{i + 1} duplicated Arabic digit normalization literal");
                    }

                    if (!isStringNormalization && DuplicatedArabicDiacriticsRegexPattern().IsMatch(lines[i]))
                    {
                        diacriticRegexViolations.Add($"{rel}:{i + 1} duplicated Arabic diacritics regex");
                    }
                }
            }
        }

        check("bugfree-guards: scanned Engine, Admin, and MAUI source trees",
            scanned >= 250,
            $"{scanned} files scanned");

        check("bugfree-guards: no bare DateTime/DateTimeOffset/Enum Parse or TryParse outside Core/Primitives",
            parseViolations.Count == 0,
            string.Join(" | ", parseViolations));

        check("bugfree-guards: no raw ToString(\"O\"/\"o\") outside Core/Primitives and InteractionLogger",
            timestampViolations.Count == 0,
            string.Join(" | ", timestampViolations));

        check("bugfree-guards: no inline Trim().ToLower*() key normalization outside Core/Primitives",
            normalizationViolations.Count == 0,
            string.Join(" | ", normalizationViolations));

        check("bugfree-guards: no duplicated DecimalRangeParser amount regex outside DecimalRangeParser.cs",
            regexViolations.Count == 0,
            string.Join(" | ", regexViolations));

        check("bugfree-guards: no duplicated Arabic digit loops or constants outside Core/Primitives/TextNormalization.cs",
            digitLoopViolations.Count == 0,
            string.Join(" | ", digitLoopViolations));

        check("bugfree-guards: no duplicated Arabic diacritics regex outside Core/Utilities/StringNormalization.cs",
            diacriticRegexViolations.Count == 0,
            string.Join(" | ", diacriticRegexViolations));
    }

    private static void VerifyCanonicalNormalizerPurity(Action<string, bool, string?> check, string root)
    {
        string normalizerPath = RepoPaths.CapabilitiesPath(root, "Core", "Canonical", "CanonicalValueNormalizer.cs");
        bool exists = File.Exists(normalizerPath);
        check("bugfree-guards: CanonicalValueNormalizer.cs exists", exists, normalizerPath);
        if (!exists)
        {
            return;
        }

        string[] lines = File.ReadAllLines(normalizerPath);
        var staticFieldViolations = new List<string>();
        var arabicLiteralViolations = new List<string>();

        for (int i = 0; i < lines.Length; i++)
        {
            if (IsCommentLine(lines[i]))
            {
                continue;
            }

            if (StaticVocabularyArrayFieldPattern().IsMatch(lines[i])
                || lines[i].Contains("QualitativeBudgetArabicLabels", StringComparison.Ordinal)
                || lines[i].Contains("ZeroProposalMarkers", StringComparison.Ordinal))
            {
                staticFieldViolations.Add($"CanonicalValueNormalizer.cs:{i + 1}");
            }

            if (ArabicScriptCharacterPattern().IsMatch(lines[i]))
            {
                arabicLiteralViolations.Add($"CanonicalValueNormalizer.cs:{i + 1}");
            }
        }

        check("bugfree-guards: CanonicalValueNormalizer declares zero static language vocabulary array fields",
            staticFieldViolations.Count == 0,
            string.Join(" | ", staticFieldViolations));

        check("bugfree-guards: CanonicalValueNormalizer contains zero inline Arabic literals",
            arabicLiteralViolations.Count == 0,
            string.Join(" | ", arabicLiteralViolations));
    }

    private static void VerifyLanguageTreeContracts(Action<string, bool, string?> check, string root)
    {
        string languagesDir = RepoPaths.FoundationPath(root, "Core", "Languages");
        bool dirExists = Directory.Exists(languagesDir);
        check("language-tree: Core/Languages directory exists", dirExists, languagesDir);

        if (dirExists)
        {
            int filesScanned = 0;
            var missingSummaries = new List<string>();
            foreach (string file in Directory.EnumerateFiles(languagesDir, "*.cs", SearchOption.AllDirectories))
            {
                filesScanned++;
                string text = File.ReadAllText(file);
                if (!text.Contains("/// <summary>", StringComparison.Ordinal))
                {
                    missingSummaries.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
                }
            }

            check("language-tree: scanned >= 6 files in Core/Languages",
                filesScanned >= 6,
                $"{filesScanned} files scanned");

            check("language-tree: all Core/Languages source files have XML <summary> docstrings",
                missingSummaries.Count == 0,
                string.Join(", ", missingSummaries));
        }

        HashSet<LanguageTag> builtInTags = BuiltInLanguagePacks.All.Select(static p => p.Tag).ToHashSet();
        check("language-tree: BuiltInLanguagePacks ships Root, English, and Arabic packs",
            builtInTags.Contains(LanguageTag.Root)
            && builtInTags.Contains(LanguageTag.English)
            && builtInTags.Contains(LanguageTag.Arabic),
            string.Join(", ", builtInTags.Select(static t => t.ToString())));

        LanguageDictionaryService svc = LanguageDictionaryService.Default;
        IReadOnlyList<LanguageTag> arEgChain = svc.ResolveFallbackChain(LanguageTag.From(PlainString.From("ar-eg")));
        IReadOnlyList<LanguageTag> enUsChain = svc.ResolveFallbackChain(LanguageTag.From(PlainString.From("en-us")));
        IReadOnlyList<LanguageTag> rootChain = svc.ResolveFallbackChain(LanguageTag.Root);

        check("language-tree: fallback chains resolve regional tags through parent to Root",
            arEgChain.SequenceEqual([LanguageTag.From(PlainString.From("ar-eg")), LanguageTag.Arabic, LanguageTag.Root])
            && enUsChain.SequenceEqual([LanguageTag.From(PlainString.From("en-us")), LanguageTag.English, LanguageTag.Root])
            && rootChain.SequenceEqual([LanguageTag.Root]),
            $"ar-eg=[{string.Join("->", arEgChain)}], en-us=[{string.Join("->", enUsChain)}]");

        LanguageTag tagA = LanguageTag.From(PlainString.From("qax"));
        LanguageTag tagB = LanguageTag.From(PlainString.From("qay"));
        LanguageDictionaryService cyclic = svc.WithPacks(
            new LanguagePack(tagA, parentOverride: tagB),
            new LanguagePack(tagB, parentOverride: tagA));
        IReadOnlyList<LanguageTag> cyclicChain = cyclic.ResolveFallbackChain(tagA);
        check("language-tree: cyclic ParentOverride chains terminate cleanly at Root",
            cyclicChain.SequenceEqual([tagA, tagB, LanguageTag.Root]),
            string.Join("->", cyclicChain));

        bool invalidRejected = !LanguageTag.TryFrom(PlainString.From("  "), out _) && !LanguageTag.TryFrom(PlainString.From("bad_tag!"), out _);
        LanguageTag normalized = LanguageTag.From(PlainString.From("AR-EG"));
        check("language-tree: LanguageTag normalizes casing and rejects invalid tags",
            invalidRejected && normalized == LanguageTag.From(PlainString.From("ar-eg")),
            normalized.ToString());

        bool openRangeResolved = svc.MatchesVocabulary(PlainString.From("أكثر من 5"), VocabularyCategory.OpenRangeMarker, LanguageTag.Arabic).Value
            && svc.MatchesVocabulary(PlainString.From("more than 5"), VocabularyCategory.OpenRangeMarker, LanguageTag.English).Value;
        NonNegativeInt? proposalWord = svc.TryResolveProposalWordCount(PlainString.From("عرضان"), LanguageTag.Arabic);
        NonNegativeInt? durationDays = svc.TryResolveDurationWordDays(PlainString.From("أسبوعان"), LanguageTag.Arabic);
        DurationUnitScale monthScale = svc.ResolveDurationUnitScale(PlainString.From("3 أشهر"), LanguageTag.Arabic);
        check("language-tree: LanguageDictionaryService resolves OpenRangeMarker, proposal words, duration words, and scales",
            openRangeResolved && proposalWord?.Value == 2 && durationDays?.Value == 14 && monthScale.Multiplier.Value == 30m,
            $"openRange={openRangeResolved}, proposalWord={proposalWord}, durationDays={durationDays}, monthMultiplier={monthScale.Multiplier}");
    }

    private static void VerifyRepositoryUtcTimestamps(Action<string, bool, string?> check, string root)
    {
        string[] sqlRoots =
        [
            RepoPaths.RuntimePath(root, "Infrastructure", "Database"),
            Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin"),
            RepoPaths.TelegramPath(root, "Infrastructure", "Persistence"),
            RepoPaths.SourceMostaqlPath(root, "Persistence"),
            RepoPaths.SourceNafezlyPath(root, "Persistence"),
            RepoPaths.SourceUpworkPath(root, "Persistence"),
            RepoPaths.SourceElharefaPath(root, "Persistence"),
        ];
        int repoFilesScanned = 0;
        var violations = new List<string>();

        foreach (string dir in sqlRoots)
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                repoFilesScanned++;
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (IsCommentLine(lines[i]))
                    {
                        continue;
                    }

                    if (lines[i].Contains("datetime('now')", StringComparison.OrdinalIgnoreCase))
                    {
                        violations.Add($"{rel}:{i + 1} datetime('now')");
                    }
                }
            }
        }

        check("bugfree-guards: scanned Engine Database and Admin source files for SQLite datetime('now')",
            repoFilesScanned >= 30,
            $"{repoFilesScanned} files scanned");

        check("bugfree-guards: C# repositories and stores use CanonicalTimestamp.NowUtcIso() instead of SQLite datetime('now')",
            violations.Count == 0,
            string.Join(" | ", violations));
    }

    private static bool IsCommentLine(string line)
    {
        string trimmed = line.TrimStart();
        return trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith("/*", StringComparison.Ordinal)
            || trimmed.StartsWith("*", StringComparison.Ordinal);
    }
}
