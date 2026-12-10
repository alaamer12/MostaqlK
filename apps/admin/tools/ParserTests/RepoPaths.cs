namespace ParserTests;

/// <summary>
/// Single-origin repository layout constants for ParserTests contracts and drift gates.
/// </summary>
internal static class RepoPaths
{
    public const string EngineRoot = "packages/MostaqlK.Engine";
    public const string TypesRoot = "packages/MostaqlK.Types";

    public static string EnginePath(string root, params string[] segments) =>
        PackagePath(root, "MostaqlK.Engine", segments);

    public static string TypesPath(string root, params string[] segments) =>
        PackagePath(root, "MostaqlK.Types", segments);

    private static string PackagePath(string root, string packageName, string[] segments)
    {
        var parts = new string[segments.Length + 3];
        parts[0] = root;
        parts[1] = "packages";
        parts[2] = packageName;
        Array.Copy(segments, 0, parts, 3, segments.Length);
        return Path.Combine(parts);
    }
}
