using System;
using System.IO;

namespace MostaqlK.Core.Platform;

public static partial class AppPaths
{
    private static partial void MigratePreviousVersionData() => MigrateSiblingVersionData();

    private static partial void ResolvePlatformVersionDirectory(string root, ref string versionDirectory)
        => versionDirectory = Path.Combine(root, VersionTag);

    private static partial string ResolvePlatformAppDirectory()
    {
        var localAppData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), "AppData", "Local");
        }

        return Path.Combine(localAppData, AppName);
    }

    private static partial void ResolvePlatformDataDirectory(string appDirectory, ref string dataDirectory)
        => dataDirectory = Path.Combine(appDirectory, "Data");

    private static partial void ResolvePlatformSettingsDirectory(string appDirectory, ref string settingsDirectory)
        => settingsDirectory = Path.Combine(appDirectory, "Settings");

    private static partial string ResolvePlatformCacheDirectory() => Path.Combine(AppDirectory, "Cache");

    private static partial void CleanupPlatformLegacyDirectories()
    {
        // The legacy folders below only ever belonged to the stable channel; a canary build must
        // never delete anything outside its own root.
        if (ChannelIdentity.IsCanary) return;

        var localAppData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData)) return;

        string[] legacyFoldersToDelete =
        [
            Path.Combine(localAppData, "User Name"),
            Path.Combine(localAppData, "com.companyname.mostaqlk"),
            Path.Combine(localAppData, "com.mostaqlk"),
        ];

        foreach (var folder in legacyFoldersToDelete)
        {
            try
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }
}
