using System;
using System.IO;

namespace MostaqlK.Core.Platform;

public static partial class AppPaths
{
    // Mobile keeps a single unversioned app-private root (ResolvePlatformVersionDirectory returns
    // root unchanged), so there are no sibling version folders to migrate and no legacy
    // LocalApplicationData directories to clean.
    private static partial void MigratePreviousVersionData()
    {
        // No-op: single unversioned root — see the note above.
    }

    private static partial void CleanupPlatformLegacyDirectories()
    {
        // No-op: single unversioned root — no legacy LocalApplicationData directories exist.
    }

    private static partial void ResolvePlatformVersionDirectory(string root, ref string versionDirectory)
        => versionDirectory = root;

    private static partial string ResolvePlatformAppDirectory()
    {
        try
        {
            var baseDir = Microsoft.Maui.Storage.FileSystem.AppDataDirectory;
            if (!string.IsNullOrEmpty(baseDir))
            {
                return Path.Combine(baseDir, AppName);
            }
        }
        catch
        {
            // Fall back to LocalApplicationData when MAUI FileSystem is unavailable.
        }

        return Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), AppName);
    }

    private static partial void ResolvePlatformDataDirectory(string appDirectory, ref string dataDirectory)
        => dataDirectory = Path.Combine(appDirectory, "Data");

    private static partial void ResolvePlatformSettingsDirectory(string appDirectory, ref string settingsDirectory)
        => settingsDirectory = Path.Combine(appDirectory, "Settings");

    private static partial string ResolvePlatformCacheDirectory()
    {
        try
        {
            var cacheDir = Microsoft.Maui.Storage.FileSystem.CacheDirectory;
            if (!string.IsNullOrEmpty(cacheDir))
            {
                return Path.Combine(cacheDir, AppName);
            }
        }
        catch
        {
            // Fall back to AppDirectory/Cache when MAUI FileSystem is unavailable.
        }

        return Path.Combine(AppDirectory, "Cache");
    }
}
