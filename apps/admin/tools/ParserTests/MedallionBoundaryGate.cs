namespace ParserTests;

/// <summary>
/// Drift gate enforcing the ADR-0023 medallion boundary: Bronze table names are
/// owned exclusively by each source module's <c>Persistence/</c> folder. Core
/// (<c>CoreSchemaModule</c>, runtime migrations, <c>MostaqlK.Runtime</c>) must
/// never name a source-native table, and every shipped source must carry its
/// schema module, store, projector, and snapshot record.
/// </summary>
internal static class MedallionBoundaryGate
{
    /// <summary>Source-native table prefixes that must never appear in Core/Runtime.</summary>
    private static readonly string[] ForbiddenBronzeTokens =
    [
        "elharefa_",
        "upwork_",
        "nafezly_",
        "mostaql_jobs",
        "mostaql_project_",
        "mostaql_owner_",
    ];

    /// <summary>Sources that must ship a complete Bronze persistence module.</summary>
    private static readonly (string Dir, string Name)[] Sources =
    [
        ("MostaqlK.Sources.Mostaql", "Mostaql"),
        ("MostaqlK.Sources.Nafezly", "Nafezly"),
        ("MostaqlK.Sources.Upwork", "Upwork"),
        ("MostaqlK.Sources.Elharefa", "Elharefa"),
    ];

    private static readonly string[] RequiredFiles =
    [
        "BronzeSchemaModule.cs",
        "BronzeStore.cs",
        "BronzeSnapshot.cs",
        "Projector.cs",
    ];

    public static void Verify(Action<string, bool, string?> check, string root)
    {
        // Check 1: Core schema module + runtime tree never name Bronze tables.
        var runtimeFiles = Directory
            .EnumerateFiles(Path.Combine(root, "runtime", "MostaqlK.Runtime"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".sql", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                     && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();

        var violations = new List<string>();
        foreach (var file in runtimeFiles)
        {
            string content;
            try
            {
                content = File.ReadAllText(file);
            }
            catch (IOException)
            {
                continue;
            }

            foreach (var token in ForbiddenBronzeTokens)
            {
                if (content.Contains(token, StringComparison.Ordinal))
                {
                    violations.Add($"{Path.GetFileName(file)}:{token}");
                }
            }
        }

        check("medallion: runtime/core never names source Bronze tables",
            violations.Count == 0,
            violations.Count == 0 ? "clean" : string.Join(", ", violations.Take(10)));

        // Check 2: every shipped source carries the four required persistence files.
        foreach (var (dir, name) in Sources)
        {
            var persistence = Path.Combine(root, "sources", dir, "Persistence");
            foreach (var suffix in RequiredFiles)
            {
                var expected = Path.Combine(persistence, $"{name}{suffix}");
                check($"medallion: {dir}/Persistence/{name}{suffix} exists",
                    File.Exists(expected),
                    expected);
            }
        }
    }
}
