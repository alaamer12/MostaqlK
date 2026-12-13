namespace MostaqlK.TestSupport.Fixtures;

/// <summary>
/// Loader for the shared HTML fixture corpus
/// (<c>apps/admin/tools/ParserTests/Fixtures/</c>). One home for captured
/// source pages — tests name a fixture, never inline markup. Provenance lives
/// in each fixture's <c>.meta.json</c> sibling.
/// </summary>
public static class SourceFixture
{
    /// <summary>Repo root, found by walking up from the test assembly to <c>MostaqlK.slnx</c>.</summary>
    public static string RepoRoot { get; } = FindRepoRoot();

    /// <summary>Absolute path of the ParserTests fixture corpus.</summary>
    public static string FixturesRoot { get; } =
        Path.Combine(RepoRoot, "apps", "admin", "tools", "ParserTests", "Fixtures");

    /// <summary>Load a fixture file's text (e.g. <c>"nafezly/detail-attachments.html"</c>).</summary>
    public static string LoadHtml(string relativePath) =>
        File.ReadAllText(Path.Combine(FixturesRoot, relativePath));

    /// <summary>Load a fixture's sibling <c>.meta.json</c> provenance blob.</summary>
    public static string LoadMeta(string relativePath) =>
        File.ReadAllText(Path.Combine(FixturesRoot, relativePath + ".meta.json"));

    /// <summary>True when the fixture file exists (lets corpus tests skip loudly, not silently).</summary>
    public static bool Exists(string relativePath) =>
        File.Exists(Path.Combine(FixturesRoot, relativePath));

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MostaqlK.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            "Could not locate MostaqlK.slnx above " + AppContext.BaseDirectory);
    }
}
