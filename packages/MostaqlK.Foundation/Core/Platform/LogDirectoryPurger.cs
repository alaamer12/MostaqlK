using System.Globalization;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Platform;

/// <summary>
/// Pure log-retention rules used by <see cref="AppPaths.PurgeOldLogs"/>.
/// Isolated so crash-path tests can run without MAUI / WinUI.
/// </summary>
public static class LogDirectoryPurger
{
    public static void Purge(FilePathBrand baseLogsDir, PositiveInt retentionDays, UtcTimestamp utcNow)
    {
        var baseDirPath = baseLogsDir.Primitive.Value;
        if (!Directory.Exists(baseDirPath))
        {
            return;
        }

        var nowUtc = utcNow.Primitive.Value.UtcDateTime;
        var todayUtc = nowUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var cutoffDate = nowUtc.Date.AddDays(-retentionDays.Value);

        foreach (var subDir in Directory.GetDirectories(baseDirPath))
        {
            try
            {
                var dirName = Path.GetFileName(subDir);
                if (string.Equals(dirName, todayUtc, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (DateTime.TryParseExact(
                        dirName,
                        "yyyy-MM-dd",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var dirDate))
                {
                    if (dirDate < cutoffDate)
                    {
                        TryDeleteDirectorySafely(FilePathBrand.From(PlainString.From(subDir)));
                    }
                }
                else
                {
                    var lastWrite = Directory.GetLastWriteTimeUtc(subDir);
                    if (lastWrite < cutoffDate)
                    {
                        TryDeleteDirectorySafely(FilePathBrand.From(PlainString.From(subDir)));
                    }
                }
            }
            catch
            {
                // Best-effort cleanup per directory
            }
        }

        foreach (var file in Directory.GetFiles(baseDirPath))
        {
            try
            {
                var lastWrite = File.GetLastWriteTimeUtc(file);
                if (lastWrite < cutoffDate)
                {
                    TryDeleteFileSafely(FilePathBrand.From(PlainString.From(file)));
                }
            }
            catch
            {
                // Best-effort cleanup per file
            }
        }
    }

    /// <summary>
    /// Applies the same retention to the <c>log/</c> folders of previous builds (sibling version folders) and removes
    /// a sibling version folder once it holds no files and has been idle past the retention period.
    /// Never touches the current build's folder or the shared app data in the root.
    /// </summary>
    public static void PruneSiblingVersions(FilePathBrand appRootDir, VersionTag currentTag, PositiveInt retentionDays, UtcTimestamp utcNow)
    {
        var rootPath = appRootDir.Primitive.Value;
        if (!Directory.Exists(rootPath))
        {
            return;
        }

        var cutoffDate = utcNow.Primitive.Value.UtcDateTime.Date.AddDays(-retentionDays.Value);
        var currentTagText = currentTag.Primitive.Value;

        foreach (var versionDir in Directory.GetDirectories(rootPath))
        {
            try
            {
                var name = Path.GetFileName(versionDir);
                if (string.Equals(name, currentTagText, StringComparison.OrdinalIgnoreCase)
                    || name.Length == 0
                    || !char.IsDigit(name[0]))
                {
                    continue;
                }

                var siblingLogs = Path.Combine(versionDir, "log");
                if (Directory.Exists(siblingLogs))
                {
                    Purge(FilePathBrand.From(PlainString.From(siblingLogs)), retentionDays, utcNow);
                }

                var hasFiles = Directory.GetFiles(versionDir, "*", SearchOption.AllDirectories).Length > 0;
                if (!hasFiles && Directory.GetLastWriteTimeUtc(versionDir) < cutoffDate)
                {
                    Directory.Delete(versionDir, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup per version folder
            }
        }
    }

    public static void TryDeleteDirectorySafely(FilePathBrand dirPath)
    {
        try
        {
            var dir = dirPath.Primitive.Value;
            foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                TryDeleteFileSafely(FilePathBrand.From(PlainString.From(file)));
            }

            Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // Locked files: leave for a later run
        }
    }

    public static void TryDeleteFileSafely(FilePathBrand filePath)
    {
        try
        {
            var path = filePath.Primitive.Value;
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
            {
                File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            }

            File.Delete(path);
        }
        catch
        {
            // File might be open/locked
        }
    }
}
