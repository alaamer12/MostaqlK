namespace ParserTests;

/// <summary>
/// Single-origin repository layout constants for ParserTests contracts and drift gates.
/// </summary>
internal static class RepoPaths
{
    public const string TypesRoot = "packages/MostaqlK.Types";
    public const string FoundationRoot = "packages/MostaqlK.Foundation";
    public const string CapabilitiesRoot = "capabilities/MostaqlK.Capabilities";
    public const string RuntimeRoot = "runtime/MostaqlK.Runtime";
    public const string SourcesRoot = "sources";
    public const string SourcesMostaqlRoot = "sources/MostaqlK.Sources.Mostaql";
    public const string SourcesNafezlyRoot = "sources/MostaqlK.Sources.Nafezly";

    public static readonly string[] AllCoreTierRoots =
    [
        TypesRoot,
        FoundationRoot,
        CapabilitiesRoot,
        RuntimeRoot,
        SourcesMostaqlRoot,
        SourcesNafezlyRoot,
    ];

    public static string TypesPath(string root, params string[] segments) =>
        TierPath(root, TypesRoot, segments);

    public static string FoundationPath(string root, params string[] segments) =>
        TierPath(root, FoundationRoot, segments);

    public static string CapabilitiesPath(string root, params string[] segments) =>
        TierPath(root, CapabilitiesRoot, segments);

    public static string RuntimePath(string root, params string[] segments) =>
        TierPath(root, RuntimeRoot, segments);

    public static string SourceMostaqlPath(string root, params string[] segments) =>
        TierPath(root, SourcesMostaqlRoot, segments);

    public static string SourceNafezlyPath(string root, params string[] segments) =>
        TierPath(root, SourcesNafezlyRoot, segments);

    public static string TierPath(string root, string tierRoot, params string[] segments)
    {
        string[] rootSegments = tierRoot.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var parts = new string[1 + rootSegments.Length + segments.Length];
        parts[0] = root;
        Array.Copy(rootSegments, 0, parts, 1, rootSegments.Length);
        Array.Copy(segments, 0, parts, 1 + rootSegments.Length, segments.Length);
        return Path.Combine(parts);
    }
}
