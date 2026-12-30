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
    public const string SourcesUpworkRoot = "sources/MostaqlK.Sources.Upwork";
    public const string SourcesElharefaRoot = "sources/MostaqlK.Sources.Elharefa";
    public const string MauiSharedRoot = "packages/MostaqlK.Maui.Shared";
    public const string DesktopRoot = "apps/desktop";
    public const string MobileRoot = "apps/mobile";
    public const string TelegramRoot = "apps/telegram";

    public static readonly string[] AllCoreTierRoots =
    [
        TypesRoot,
        FoundationRoot,
        CapabilitiesRoot,
        RuntimeRoot,
        SourcesMostaqlRoot,
        SourcesNafezlyRoot,
        SourcesUpworkRoot,
        SourcesElharefaRoot,
    ];

    public static readonly string[] AllMauiClientRoots =
    [
        MauiSharedRoot,
        DesktopRoot,
        MobileRoot,
    ];

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
    public static string TypesPath(string root, params string[] segments) =>
        TierPath(root, TypesRoot, segments);

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
    public static string FoundationPath(string root, params string[] segments) =>
        TierPath(root, FoundationRoot, segments);

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
    public static string CapabilitiesPath(string root, params string[] segments) =>
        TierPath(root, CapabilitiesRoot, segments);

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
    public static string RuntimePath(string root, params string[] segments) =>
        TierPath(root, RuntimeRoot, segments);

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
    public static string SourceMostaqlPath(string root, params string[] segments) =>
        TierPath(root, SourcesMostaqlRoot, segments);

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
    public static string SourceNafezlyPath(string root, params string[] segments) =>
        TierPath(root, SourcesNafezlyRoot, segments);

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
    public static string SourceUpworkPath(string root, params string[] segments) =>
        TierPath(root, SourcesUpworkRoot, segments);

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
    public static string SourceElharefaPath(string root, params string[] segments) =>
        TierPath(root, SourcesElharefaRoot, segments);

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
    public static string MauiSharedPath(string root, params string[] segments) =>
        TierPath(root, MauiSharedRoot, segments);

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
    public static string DesktopPath(string root, params string[] segments) =>
        TierPath(root, DesktopRoot, segments);

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
    public static string MobilePath(string root, params string[] segments) =>
        TierPath(root, MobileRoot, segments);

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
    public static string TelegramPath(string root, params string[] segments) =>
        TierPath(root, TelegramRoot, segments);

    // boundary: System.IO repo-path composition strings consumed by File/Directory APIs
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
