using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using MostaqlK.Core.Business;
using MostaqlK.Core.Canonical;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Core.Types.Brands;
using MostaqlK.Core.Types.Shapes;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Schema;

namespace ParserTests;

/// <summary>
/// Drift gate verifying that every registered <see cref="ISourceModule"/> descriptor supplies
/// complete capability declarations, valid schema pointers, bilingual <see cref="SourceLexicon"/>
/// mappings, canonical currency/shape/normalizer metadata, <see cref="LanguageDictionaryService"/>
/// label completeness, <c>/typing</c> boundary contracts, zero hardcoded Arabic literals outside
/// language packs/source identity metadata, and XML-documented Core contracts.
/// </summary>
internal static partial class CapabilityAndLexiconGate
{
    private const int MinCoreFilesScanned = 30;

    [GeneratedRegex(@"CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?([a-zA-Z_][a-zA-Z0-9_]*)\s*\(([\s\S]*?)\);", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateTableBlockPattern();

    [GeneratedRegex(@"ALTER\s+TABLE\s+([a-zA-Z_][a-zA-Z0-9_]*)\s+ADD\s+COLUMN\s+([a-zA-Z_][a-zA-Z0-9_]*)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AlterTableAddColumnPattern();

    [GeneratedRegex(@"^\s*([a-zA-Z_][a-zA-Z0-9_]*)\s+(?:INTEGER|TEXT|REAL|BLOB|NUMERIC)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ColumnDefinitionPattern();

    [GeneratedRegex(@"""[^""\r\n]*[\u0600-\u06FF][^""\r\n]*""", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedArabicStringLiteralPattern();

    [GeneratedRegex(@"'[^'\r\n]*[\u0600-\u06FF][^'\r\n]*'", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedArabicCharLiteralPattern();

    [GeneratedRegex(@"public\s+IReadOnlyList<FieldSpec>\s+SchemaMap\b[\s\S]*?\];", RegexOptions.CultureInvariant)]
    private static partial Regex SchemaMapBlockPattern();

    /// <summary>
    /// Runs capability, lexicon, schema-pointer, parity-report, and XML-docstring checks across
    /// all registered source modules and Engine Core directories.
    /// </summary>
    public static void Verify(Action<string, bool, string?> check, string root)
    {
        List<Type> moduleTypes = typeof(ISourceModule).Assembly
            .GetTypes()
            .Where(t => typeof(ISourceModule).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();

        var descriptors = new List<ISourceDescriptor>(moduleTypes.Count);
        foreach (Type type in moduleTypes)
        {
            if (type.GetConstructor(Type.EmptyTypes) is not null
                && Activator.CreateInstance(type) is ISourceModule module)
            {
                descriptors.Add(module.Descriptor);
            }
        }

        check("capability-gate: every ISourceModule type instantiates a descriptor",
            descriptors.Count == moduleTypes.Count,
            $"{descriptors.Count} descriptors from {moduleTypes.Count} ISourceModule types");

        var registry = new SourceRegistry(descriptors);
        IReadOnlyList<ISourceDescriptor> sources = registry.All;

        check("capability-gate: at least 2 registered source descriptors exist",
            sources.Count >= 2,
            $"count={sources.Count}");

        Dictionary<string, HashSet<string>> knownSchema = LoadKnownSchemaColumns(root);
        check("capability-gate: loaded Core and Admin schema tables for column pointer verification",
            knownSchema.ContainsKey("projects")
            && knownSchema.ContainsKey("owners")
            && knownSchema.ContainsKey("assets")
            && knownSchema.ContainsKey("project_bid_observations"),
            $"tables=[{string.Join(", ", knownSchema.Keys.OrderBy(k => k, StringComparer.Ordinal))}]");

        SemanticTerm[] allTerms = Enum.GetValues<SemanticTerm>();
        var schemaPointerErrors = new List<string>();
        var unsupportedReasonErrors = new List<string>();

        foreach (CapabilityDeclaration baseline in CapabilityCatalog.BaselineDefinitions)
        {
            ValidateSchemaPointer("baseline", baseline, knownSchema, schemaPointerErrors);
        }

        foreach (ISourceDescriptor source in sources)
        {
            string id = source.Id.Value;

            check($"capability-gate: {id} declares non-empty CapabilityManifest.Declarations",
                source.CapabilityManifest.Declarations.Count > 0,
                $"count={source.CapabilityManifest.Declarations.Count}");

            string? currencyIso = Presence.NullIfBlank(source.CurrencyIsoCode);
            check($"capability-gate: {id} declares a 3-letter CurrencyIsoCode",
                currencyIso is not null && currencyIso.Length == 3,
                source.CurrencyIsoCode);

            check($"capability-gate: {id} declares non-blank ExpectedBudgetShape",
                !Presence.IsBlank(source.ExpectedBudgetShape),
                source.ExpectedBudgetShape);

            check($"capability-gate: {id} provides a non-null Normalizer",
                source.Normalizer is not null,
                source.Normalizer?.GetType().Name);

            check($"capability-gate: {id} declares a non-blank non-root PrimaryLanguage",
                !Presence.IsBlank(source.PrimaryLanguage.Value) && source.PrimaryLanguage != LanguageTag.Root,
                source.PrimaryLanguage.Value);

            var blankTerms = new List<string>();
            foreach (SemanticTerm term in allTerms)
            {
                TermForm form = source.Lexicon.Resolve(term);
                LocalizedTerm arForm = form.ResolveFor(LanguageTag.Arabic);
                LocalizedTerm enForm = form.ResolveFor(LanguageTag.English);
                if (Presence.IsBlank(form.SingularAr)
                    || Presence.IsBlank(form.PluralAr)
                    || Presence.IsBlank(form.SingularEn)
                    || Presence.IsBlank(form.PluralEn)
                    || Presence.IsBlank(arForm.Singular)
                    || Presence.IsBlank(arForm.Plural)
                    || Presence.IsBlank(enForm.Singular)
                    || Presence.IsBlank(enForm.Plural))
                {
                    blankTerms.Add(term.ToString());
                }
            }

            check($"capability-gate: {id} Lexicon resolves all {allTerms.Length} SemanticTerms via TermForm.ResolveFor in ar and en",
                blankTerms.Count == 0,
                string.Join(", ", blankTerms));

            foreach (CapabilityDeclaration decl in source.CapabilityManifest.Declarations)
            {
                ValidateSchemaPointer(id, decl, knownSchema, schemaPointerErrors);

                if (decl.Availability == CapabilityAvailability.Unsupported && Presence.IsBlank(decl.Reason))
                {
                    unsupportedReasonErrors.Add($"{id}:{decl.Id}");
                }
            }
        }

        check("capability-gate: every SchemaTable/SchemaColumn declaration matches actual Core or Admin schema",
            schemaPointerErrors.Count == 0,
            string.Join(" | ", schemaPointerErrors));

        check("capability-gate: every Unsupported declaration provides a non-blank Reason",
            unsupportedReasonErrors.Count == 0,
            string.Join(", ", unsupportedReasonErrors));

        ParityReport report = CapabilityEvaluator.BuildParityReport(sources);
        check("capability-gate: CapabilityEvaluator.BuildParityReport covers all registered sources and baseline rows",
            report.Sources.Count == sources.Count
            && report.Rows.Count >= CapabilityCatalog.BaselineDefinitions.Count,
            $"sources={report.Sources.Count}/{sources.Count}, rows={report.Rows.Count}, baseline={CapabilityCatalog.BaselineDefinitions.Count}");

        VerifyLanguageDictionaryCompleteness(check);
        VerifyTypingBoundaryContracts(check);
        VerifyNoHardcodedArabicLiterals(check, root);
        VerifyCoreXmlDocstrings(check, root);
    }

    private static void ValidateSchemaPointer(
        string owner,
        CapabilityDeclaration declaration,
        IReadOnlyDictionary<string, HashSet<string>> knownSchema,
        List<string> errors)
    {
        bool hasTable = !Presence.IsBlank(declaration.SchemaTable);
        bool hasColumn = !Presence.IsBlank(declaration.SchemaColumn);
        if (!hasTable && !hasColumn)
        {
            return;
        }

        if (hasTable != hasColumn)
        {
            errors.Add($"{owner}:{declaration.Id} specifies only one of SchemaTable/SchemaColumn");
            return;
        }

        string table = declaration.SchemaTable!.Trim();
        string column = declaration.SchemaColumn!.Trim();
        if (!knownSchema.TryGetValue(table, out HashSet<string>? columns))
        {
            errors.Add($"{owner}:{declaration.Id} references unknown table '{table}'");
            return;
        }

        if (!columns.Contains(column))
        {
            errors.Add($"{owner}:{declaration.Id} references missing column '{table}.{column}'");
        }
    }

    private static Dictionary<string, HashSet<string>> LoadKnownSchemaColumns(string root)
    {
        var tables = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        using (var connection = new SqliteConnection("Data Source=:memory:"))
        {
            connection.Open();
            SqliteConnectionFactory.EnsureSchema(connection, [new CoreSchemaModule()]);

            using SqliteCommand listCmd = connection.CreateCommand();
            listCmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
            var tableNames = new List<string>();
            using (SqliteDataReader reader = listCmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    string name = reader.GetString(0);
                    if (!name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase))
                    {
                        tableNames.Add(name);
                    }
                }
            }

            foreach (string table in tableNames)
            {
                var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using SqliteCommand colCmd = connection.CreateCommand();
                colCmd.CommandText = $"PRAGMA table_info({table});";
                using SqliteDataReader colReader = colCmd.ExecuteReader();
                while (colReader.Read())
                {
                    cols.Add(colReader.GetString(1));
                }

                tables[table] = cols;
            }
        }

        string ingestionSchemaPath = Path.Combine(root, "apps", "admin", "src", "MostaqlK.Admin", "Ingestion", "IngestionSchema.cs");
        if (File.Exists(ingestionSchemaPath))
        {
            string sqlSource = File.ReadAllText(ingestionSchemaPath);
            foreach (Match tableMatch in CreateTableBlockPattern().Matches(sqlSource))
            {
                string tableName = tableMatch.Groups[1].Value;
                string body = tableMatch.Groups[2].Value;
                if (!tables.TryGetValue(tableName, out HashSet<string>? cols))
                {
                    cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    tables[tableName] = cols;
                }

                foreach (string line in body.Split('\n'))
                {
                    Match colMatch = ColumnDefinitionPattern().Match(line);
                    if (colMatch.Success)
                    {
                        string colName = colMatch.Groups[1].Value;
                        if (!string.Equals(colName, "PRIMARY", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(colName, "FOREIGN", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(colName, "UNIQUE", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(colName, "CHECK", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(colName, "CONSTRAINT", StringComparison.OrdinalIgnoreCase))
                        {
                            cols.Add(colName);
                        }
                    }
                }
            }

            foreach (Match alterMatch in AlterTableAddColumnPattern().Matches(sqlSource))
            {
                string tableName = alterMatch.Groups[1].Value;
                string colName = alterMatch.Groups[2].Value;
                if (!tables.TryGetValue(tableName, out HashSet<string>? cols))
                {
                    cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    tables[tableName] = cols;
                }

                cols.Add(colName);
            }
        }

        return tables;
    }

    private static void VerifyLanguageDictionaryCompleteness(Action<string, bool, string?> check)
    {
        LanguageDictionaryService dictionary = LanguageDictionaryService.Default;
        HashSet<LanguageTag> builtInTags = BuiltInLanguagePacks.All.Select(static p => p.Tag).ToHashSet();

        bool packsPresent = builtInTags.Contains(LanguageTag.Root)
            && builtInTags.Contains(LanguageTag.Arabic)
            && builtInTags.Contains(LanguageTag.English)
            && dictionary.ResolveFallbackChain(LanguageTag.Root).SequenceEqual([LanguageTag.Root])
            && dictionary.ResolveFallbackChain(LanguageTag.Arabic).SequenceEqual([LanguageTag.Arabic, LanguageTag.Root])
            && dictionary.ResolveFallbackChain(LanguageTag.English).SequenceEqual([LanguageTag.English, LanguageTag.Root]);

        check("capability-gate: LanguageDictionaryService.Default resolves Root, Arabic, and English packs cleanly",
            packsPresent,
            $"packs=[{string.Join(", ", builtInTags.Select(static t => t.Value))}]");

        var labelKeys = new HashSet<LabelKey>();
        foreach (FieldKey field in FieldKey.AllStandardFields)
        {
            FieldSpec spec = FieldCatalog.Standard(field, 0);
            if (spec.LabelKey is { } fieldLabelKey)
            {
                labelKeys.Add(fieldLabelKey);
            }
        }

        foreach (CapabilityDeclaration baseline in CapabilityCatalog.BaselineDefinitions)
        {
            if (baseline.LabelKey is { } capLabelKey)
            {
                labelKeys.Add(capLabelKey);
            }
        }

        foreach (BudgetBandSpec band in BudgetBandProfile.Profiles)
        {
            labelKeys.Add(LabelKey.From($"band.{band.Key}"));
        }

        foreach (SectionKey section in SectionKey.AllStandardSections)
        {
            labelKeys.Add(LabelKey.From($"section.{section.Value}"));
        }

        var unresolved = new List<string>();
        foreach (LabelKey key in labelKeys.OrderBy(static k => k.Value, StringComparer.Ordinal))
        {
            string ar = dictionary.ResolveLabel(key, LanguageTag.Arabic);
            string en = dictionary.ResolveLabel(key, LanguageTag.English);

            if (Presence.IsBlank(ar) || string.Equals(ar, key.Value, StringComparison.Ordinal))
            {
                unresolved.Add($"ar:{key.Value}");
            }

            if (Presence.IsBlank(en) || string.Equals(en, key.Value, StringComparison.Ordinal))
            {
                unresolved.Add($"en:{key.Value}");
            }
        }

        check("capability-gate: verified >= 40 LabelKeys across FieldCatalog, CapabilityCatalog, BudgetBandProfile, and SectionKey",
            labelKeys.Count >= 40,
            $"{labelKeys.Count} label keys checked");

        check("capability-gate: every declared LabelKey resolves non-blank and distinct from raw key in both ar and en",
            unresolved.Count == 0,
            string.Join(", ", unresolved));
    }

    private static void VerifyTypingBoundaryContracts(Action<string, bool, string?> check)
    {
        var missing = new List<string>();

        AssertTypedProperty<CanonicalMoney>(nameof(CanonicalMoney.Currency), typeof(CurrencyIso?), missing);
        AssertTypedProperty<FieldLineage>(nameof(FieldLineage.ExtractionPathKind), typeof(ExtractionPath), missing);
        AssertTypedProperty<FieldLineage>(nameof(FieldLineage.TypedFieldKey), typeof(FieldKey?), missing);
        AssertTypedProperty<FieldLineage>(nameof(FieldLineage.TypedFailureCode), typeof(FailureCode?), missing);
        AssertTypedProperty<CapabilityDeclaration>(nameof(CapabilityDeclaration.ColumnRef), typeof(SchemaColumnRef?), missing);
        AssertTypedProperty<CapabilityDeclaration>(nameof(CapabilityDeclaration.PageKey), typeof(AdminPageKey?), missing);
        AssertTypedProperty<CapabilityDeclaration>(nameof(CapabilityDeclaration.LabelKey), typeof(LabelKey?), missing);
        AssertTypedProperty<FieldSpec>(nameof(FieldSpec.TypedKey), typeof(FieldKey), missing);
        AssertTypedProperty<FieldSpec>(nameof(FieldSpec.TypedSection), typeof(SectionKey), missing);
        AssertTypedProperty<FieldSpec>(nameof(FieldSpec.LabelKey), typeof(LabelKey?), missing);

        check("capability-gate: /typing boundary properties exist with exact branded/enum types",
            missing.Count == 0,
            string.Join(" | ", missing));
    }

    private static void AssertTypedProperty<TOwner>(string propertyName, Type expectedType, List<string> missing)
    {
        PropertyInfo? prop = typeof(TOwner).GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
        if (prop is null)
        {
            missing.Add($"{typeof(TOwner).Name}.{propertyName} missing");
            return;
        }

        if (prop.PropertyType != expectedType)
        {
            missing.Add($"{typeof(TOwner).Name}.{propertyName} expected {expectedType.Name}, got {prop.PropertyType.Name}");
        }
    }

    private static void VerifyNoHardcodedArabicLiterals(Action<string, bool, string?> check, string root)
    {
        string[] directories =
        [
            RepoPaths.EnginePath(root, "Core", "Capabilities"),
            RepoPaths.EnginePath(root, "Core", "Canonical"),
            RepoPaths.EnginePath(root, "Core", "Business"),
        ];

        string[] singleFiles =
        [
            RepoPaths.EnginePath(root, "Core", "Sources", "FieldCatalog.cs"),
            RepoPaths.EnginePath(root, "Features", "Projects", "ViewModels", "DetailSchemaRenderer.cs"),
        ];

        int filesScanned = 0;
        var violations = new List<string>();

        foreach (string dir in directories)
        {
            if (!Directory.Exists(dir))
            {
                violations.Add($"missing dir {Path.GetRelativePath(root, dir)}");
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                filesScanned++;
                ScanFileForArabicLiterals(root, file, allowScriptRangeCharCheck: false, violations);
            }
        }

        foreach (string file in singleFiles)
        {
            if (!File.Exists(file))
            {
                violations.Add($"missing file {Path.GetRelativePath(root, file)}");
                continue;
            }

            filesScanned++;
            bool isDetailSchemaRenderer = file.EndsWith("DetailSchemaRenderer.cs", StringComparison.OrdinalIgnoreCase);
            ScanFileForArabicLiterals(root, file, allowScriptRangeCharCheck: isDetailSchemaRenderer, violations);
        }

        string[] sourceFiles =
        [
            RepoPaths.EnginePath(root, "Sources", "Mostaql", "MostaqlSource.cs"),
            RepoPaths.EnginePath(root, "Sources", "Nafezly", "NafezlySource.cs"),
        ];

        int schemaMapBlocksScanned = 0;
        foreach (string sourceFile in sourceFiles)
        {
            string rel = Path.GetRelativePath(root, sourceFile).Replace('\\', '/');
            if (!File.Exists(sourceFile))
            {
                violations.Add($"missing file {rel}");
                continue;
            }

            string raw = File.ReadAllText(sourceFile);
            Match blockMatch = SchemaMapBlockPattern().Match(raw);
            if (!blockMatch.Success)
            {
                violations.Add($"{rel}: SchemaMap block not found");
                continue;
            }

            schemaMapBlocksScanned++;
            string strippedBlock = StripComments(blockMatch.Value);
            foreach (Match hit in QuotedArabicStringLiteralPattern().Matches(strippedBlock))
            {
                violations.Add($"{rel} SchemaMap contains Arabic string literal {hit.Value}");
            }

            foreach (Match hit in QuotedArabicCharLiteralPattern().Matches(strippedBlock))
            {
                violations.Add($"{rel} SchemaMap contains Arabic char literal {hit.Value}");
            }
        }

        check("capability-gate: Arabic-literal scan covered Capabilities/Canonical/Business/FieldCatalog/DetailSchemaRenderer and SchemaMaps",
            filesScanned >= 20 && schemaMapBlocksScanned == 2,
            $"files={filesScanned}, schemaMaps={schemaMapBlocksScanned}");

        check("capability-gate: zero hardcoded Arabic literals in Capabilities/Canonical/Business/FieldCatalog/DetailSchemaRenderer/SchemaMaps",
            violations.Count == 0,
            string.Join(" | ", violations));
    }

    private static void ScanFileForArabicLiterals(
        string root,
        string file,
        bool allowScriptRangeCharCheck,
        List<string> violations)
    {
        string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
        string stripped = StripComments(File.ReadAllText(file));
        string[] lines = stripped.Split('\n');

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            foreach (Match hit in QuotedArabicStringLiteralPattern().Matches(line))
            {
                violations.Add($"{rel}:{i + 1} {hit.Value}");
            }

            if (allowScriptRangeCharCheck && line.Contains(">= '٠'", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Match hit in QuotedArabicCharLiteralPattern().Matches(line))
            {
                violations.Add($"{rel}:{i + 1} {hit.Value}");
            }
        }
    }

    private static string StripComments(string source)
    {
        var sb = new StringBuilder(source.Length);
        bool inLineComment = false;
        bool inBlockComment = false;
        bool inString = false;
        bool inVerbatimString = false;
        bool inChar = false;

        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            char next = i + 1 < source.Length ? source[i + 1] : '\0';

            if (inLineComment)
            {
                if (c == '\n')
                {
                    inLineComment = false;
                    sb.Append('\n');
                }
                else if (c == '\r')
                {
                    sb.Append('\r');
                }

                continue;
            }

            if (inBlockComment)
            {
                if (c == '*' && next == '/')
                {
                    inBlockComment = false;
                    i++;
                }
                else if (c is '\r' or '\n')
                {
                    sb.Append(c);
                }

                continue;
            }

            if (inVerbatimString)
            {
                sb.Append(c);
                if (c == '"')
                {
                    if (next == '"')
                    {
                        sb.Append(next);
                        i++;
                    }
                    else
                    {
                        inVerbatimString = false;
                    }
                }

                continue;
            }

            if (inString)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < source.Length)
                {
                    sb.Append(next);
                    i++;
                }
                else if (c == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < source.Length)
                {
                    sb.Append(next);
                    i++;
                }
                else if (c == '\'')
                {
                    inChar = false;
                }

                continue;
            }

            if (c == '/' && next == '/')
            {
                inLineComment = true;
                i++;
                continue;
            }

            if (c == '/' && next == '*')
            {
                inBlockComment = true;
                i++;
                continue;
            }

            if (c == '@' && next == '"')
            {
                inVerbatimString = true;
                sb.Append(c);
                sb.Append(next);
                i++;
                continue;
            }

            if (c == '"')
            {
                inString = true;
                sb.Append(c);
                continue;
            }

            if (c == '\'')
            {
                inChar = true;
                sb.Append(c);
                continue;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    private static void VerifyCoreXmlDocstrings(Action<string, bool, string?> check, string root)
    {
        string[] dirs =
        [
            RepoPaths.EnginePath(root, "Core", "Types"),
            RepoPaths.EnginePath(root, "Core", "Languages"),
            RepoPaths.EnginePath(root, "Core", "Capabilities"),
            RepoPaths.EnginePath(root, "Core", "Terminology"),
            RepoPaths.EnginePath(root, "Core", "Canonical"),
        ];

        int scanned = 0;
        var missingDirs = new List<string>();
        var missingSummaries = new List<string>();

        foreach (string dir in dirs)
        {
            if (!Directory.Exists(dir))
            {
                missingDirs.Add(Path.GetRelativePath(root, dir).Replace('\\', '/'));
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                scanned++;
                string text = File.ReadAllText(file);
                if (!text.Contains("/// <summary>", StringComparison.Ordinal))
                {
                    missingSummaries.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
                }
            }
        }

        check("capability-gate: Core Types/Languages/Capabilities/Terminology/Canonical directories exist",
            missingDirs.Count == 0,
            string.Join(", ", missingDirs));

        check($"capability-gate: scanned >= {MinCoreFilesScanned} files across Core Types/Languages/Capabilities/Terminology/Canonical",
            scanned >= MinCoreFilesScanned,
            $"{scanned} files scanned");

        check("capability-gate: all Core Types/Languages/Capabilities/Terminology/Canonical source files have XML <summary> docstrings",
            missingSummaries.Count == 0,
            string.Join(", ", missingSummaries));
    }
}
