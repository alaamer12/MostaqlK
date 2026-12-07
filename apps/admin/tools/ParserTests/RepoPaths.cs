namespace ParserTests;

/// <summary>
/// Single-origin repository layout constants for ParserTests contracts and drift gates.
/// </summary>
internal static class RepoPaths
{
    public const string EngineRoot = "packages/MostaqlK.Engine";

    public static string EnginePath(string root, params string[] segments)
    {
        var parts = new string[segments.Length + 3];
        parts[0] = root;
        parts[1] = "packages";
        parts[2] = "MostaqlK.Engine";
        Array.Copy(segments, 0, parts, 3, segments.Length);
        return Path.Combine(parts);
    }
}
