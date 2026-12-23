using System;
using System.IO;

namespace MostaqlK.Core.Platform;

public static partial class AppPaths
{
    private static partial void MigratePreviousVersionData() => MigrateSiblingVersionData();

    private static partial void CleanupPlatformLegacyDirectories()
    {
        // No-op: single unversioned root — no legacy directories to clean (same as iOS).
    }

    private static partial void ResolvePlatformVersionDirectory(string root, ref string versionDirectory)
        => versionDirectory = Path.Combine(root, VersionTag);

    private static partial string ResolvePlatformAppDirectory()
    {
        var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, "Library", "Application Support", AppName);
    }

    private static partial void ResolvePlatformDataDirectory(string appDirectory, ref string dataDirectory)
        => dataDirectory = Path.Combine(appDirectory, "Data");

    private static partial void ResolvePlatformSettingsDirectory(string appDirectory, ref string settingsDirectory)
        => settingsDirectory = Path.Combine(appDirectory, "Settings");

    private static partial string ResolvePlatformCacheDirectory()
    {
        var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, "Library", "Caches", AppName);
    }
}
