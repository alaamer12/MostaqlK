using System;
using System.IO;
using System.Reflection;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Platform;

/// <summary>
/// Cross-platform directory provider for MostaqlK following platform-native filesystem conventions
/// across Windows, macOS, Linux, Android, and iOS.
/// </summary>
public interface IAppDirectoryProvider
{
    /// <summary>
    /// Root application directory.
    /// <list type="bullet">
    /// <item>Windows: <c>%LocalAppData%\MostaqlK</c></item>
    /// <item>macOS: <c>~/Library/Application Support/MostaqlK</c></item>
    /// <item>Linux: <c>~/.local/share/mostaqlk</c> (or <c>$XDG_DATA_HOME/mostaqlk</c>)</item>
    /// <item>Android: <c>Context.FilesDir</c> (internal app storage)</item>
    /// <item>iOS: <c>Library/Application Support</c></item>
    /// </list>
    /// </summary>
    public string AppDirectory { get; }

    /// <summary>
    /// Persistent data directory for application databases and durable state.
    /// </summary>
    public string DataDirectory { get; }

    /// <summary>
    /// Persistent settings directory (<c>Settings/</c>) for preferences and configuration files.
    /// </summary>
    public string SettingsDirectory { get; }

    /// <summary>
    /// Path to the preferences file (<c>preferences.dat</c>).
    /// </summary>
    public string PreferencesFilePath { get; }

    /// <summary>
    /// Diagnostics log directory (<c>log/yyyy-MM-dd/</c>) inside the application directory for today's date.
    /// </summary>
    public string LogsDirectory { get; }

    /// <summary>
    /// Cache directory for downloaded temporary assets and scratch files.
    /// </summary>
    public string CacheDirectory { get; }

    /// <summary>
    /// Legacy unversioned SQLite database path (<c>mostaqlk.db</c>); see
    /// <see cref="DatabasePathForSchemaVersion"/> for the path builds actually use.
    /// </summary>
    public string DatabasePath { get; }

    /// <summary>
    /// Path to the primary interaction log file (<c>interaction-log.txt</c>).
    /// </summary>
    public string LogFilePath { get; }

    /// <summary>
    /// Path to the dedicated crash log file (<c>crash.log</c>).
    /// </summary>
    public string CrashLogFilePath { get; }

    /// <summary>
    /// Path to the attachments cache directory.
    /// </summary>
    public string AttachmentsDirectory { get; }

    /// <summary>
    /// Directory for single-file runtime bundle extraction cache (<c>bundle-cache/</c>).
    /// </summary>
    public string BundleCacheDirectory { get; }

    /// <summary>
    /// Path to the native crash dump file (<c>crash.dmp</c>).
    /// </summary>
    public string CrashDumpFilePath { get; }

    /// <summary>
    /// Ensures standard directories exist and purges legacy unidiomatic paths if they exist.
    /// </summary>
    public void EnsureDirectories();
}

/// <summary>
/// Canonical provider and static access point for all platform filesystem paths in MostaqlK.
/// </summary>
public static class AppPaths
{
    private static readonly Lazy<string> BaseAppDir = new(ResolveAppDirectory);
    private static readonly Lazy<string> BaseVersionDir = new(ResolveVersionedAppDirectory);
    private static readonly Lazy<string> BaseDataDir = new(ResolveDataDirectory);
    private static readonly Lazy<string> BaseSettingsDir = new(ResolveSettingsDirectory);
    private static readonly Lazy<string> BaseCacheDir = new(ResolveCacheDirectory);

    private static readonly Lock InitLock = new();
    private static bool _initialized;

    /// <summary>
    /// Root identity and app-data folder name: <c>MostaqlK</c> on the stable channel,
    /// <c>MostaqlK.Canary</c> on the canary channel (see <see cref="ChannelIdentity"/>).
    /// </summary>
    public static string AppName => ChannelIdentity.AppName;

    /// <summary>
    /// Build tag in <c>MAJOR.MINOR.PATCH.TAG{n}</c> form (e.g. <c>0.1.0.dev1</c>), read from the <c>InformationalVersion</c> set in <c>MostaqlK.csproj</c>.
    /// Names the per-build folder that holds logs and crash files, so each rebuild keeps its own diagnostic evidence. App data stays in the shared root.
    /// </summary>
    public static string VersionTag { get; } =
        typeof(AppPaths).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0.dev0";

    /// <summary>Typed <see cref="MostaqlK.Types.Brands.VersionTag"/> view of <see cref="VersionTag"/>.</summary>
    public static VersionTag TypedVersionTag { get; } =
        MostaqlK.Types.Brands.VersionTag.From(PlainString.From(VersionTag));

    public static string PackageName => "com.mostaqlk";

    /// <summary>
    /// Per-build folder holding logs and crash files: the version tag subfolder of <see cref="AppDirectory"/> on desktop, the same folder on mobile.
    /// </summary>
    public static string VersionDirectory
    {
        get
        {
            var dir = BaseVersionDir.Value;
            EnsureDirectoryExists(dir);
            return dir;
        }
    }

    /// <summary>
    /// Root application directory for MostaqlK.
    /// </summary>
    public static string AppDirectory
    {
        get
        {
            var dir = BaseAppDir.Value;
            EnsureDirectoryExists(dir);
            return dir;
        }
    }

    /// <summary>
    /// Persistent application data directory (<c>Data/</c>).
    /// </summary>
    public static string DataDirectory
    {
        get
        {
            var dir = BaseDataDir.Value;
            EnsureDirectoryExists(dir);
            return dir;
        }
    }

    /// <summary>
    /// Persistent application settings directory (<c>Settings/</c>).
    /// </summary>
    public static string SettingsDirectory
    {
        get
        {
            var dir = BaseSettingsDir.Value;
            EnsureDirectoryExists(dir);
            return dir;
        }
    }

    /// <summary>
    /// Primary preferences file path (<c>preferences.dat</c>).
    /// </summary>
    public static string PreferencesFilePath => Path.Combine(SettingsDirectory, "preferences.dat");

    /// <summary>
    /// Root diagnostics log directory (<c>log/</c>) inside the application directory.
    /// </summary>
    public static string BaseLogsDirectory => Path.Combine(VersionDirectory, "log");

    /// <summary>
    /// Application logs directory (<c>log/yyyy-MM-dd/</c>) for today's ISO date inside the application directory.
    /// </summary>
    public static string LogsDirectory
    {
        get
        {
            var dir = ResolveLogsDirectory();
            EnsureDirectoryExists(dir);
            return dir;
        }
    }

    /// <summary>
    /// Cache and temporary file directory.
    /// </summary>
    public static string CacheDirectory
    {
        get
        {
            var dir = BaseCacheDir.Value;
            EnsureDirectoryExists(dir);
            return dir;
        }
    }

    /// <summary>
    /// Legacy unversioned SQLite database path (<c>mostaqlk.db</c>). Builds now use
    /// schema-versioned files via <see cref="DatabasePathForSchemaVersion"/>; this path is
    /// kept for adoption/migration of databases written by older builds.
    /// </summary>
    public static string DatabasePath => Path.Combine(DataDirectory, "mostaqlk.db");

    /// <summary>
    /// Schema-versioned SQLite database path (<c>mostaqlk.sv{schemaVersion}.db</c>) so builds
    /// with incompatible schema versions never share - and therefore never corrupt or
    /// quarantine - each other's database.
    /// </summary>
    public static string DatabasePathForSchemaVersion(int schemaVersion) =>
        Path.Combine(DataDirectory, $"mostaqlk.sv{schemaVersion}.db");

    /// <summary>
    /// Where a user's own avatar image is kept, one file per source (v4 D52).
    /// <para>
    /// Deliberately UNDER <see cref="DataDirectory"/>: the first-launch migration recurses
    /// <c>Data</c> and <c>Settings</c> only (<c>CopyMissingFiles</c> above), so a new sibling folder
    /// would exist for the build that created it and silently vanish for the next one — the user
    /// would lose their photo on a version bump, which is exactly the failure this mechanism exists
    /// to prevent. A gate asserts the path is built from <see cref="DataDirectory"/> so it cannot
    /// drift into a prettier location later.
    /// </para>
    /// </summary>
    public static string AvatarDirectory
    {
        get
        {
            var dir = Path.Combine(DataDirectory, "avatars");
            EnsureDirectoryExists(dir);
            return dir;
        }
    }

    /// <summary>
    /// Primary interaction log file path (<c>interaction-log.txt</c>).
    /// </summary>
    public static string LogFilePath => Path.Combine(LogsDirectory, "interaction-log.txt");

    /// <summary>
    /// Dedicated crash log file path (<c>crash.log</c>).
    /// </summary>
    public static string CrashLogFilePath => Path.Combine(LogsDirectory, "crash.log");

    /// <summary>
    /// Path for post-mortem native crash dumps (<c>crash.dmp</c>).
    /// </summary>
    public static string CrashDumpFilePath => Path.Combine(LogsDirectory, "crash.dmp");

    /// <summary>
    /// Directory for single-file runtime bundle extraction cache (<c>bundle-cache/</c>).
    /// Used as <c>DOTNET_BUNDLE_EXTRACT_BASE_DIR</c> so launches that inherit it extract here instead of
    /// <c>%TEMP%</c>, out of reach of Storage Sense and temp sweepers. A process that has already started
    /// cannot be relocated by this setting — see <c>Platforms/Windows/BundleExtractionGuard.cs</c>.
    /// </summary>
    public static string BundleCacheDirectory
    {
        get
        {
            var dir = Path.Combine(AppDirectory, "bundle-cache");
            EnsureDirectoryExists(dir);
            return dir;
        }
    }

    /// <summary>
    /// Directory for downloaded attachment files.
    /// </summary>
    public static string AttachmentsDirectory => Path.Combine(CacheDirectory, "attachments");

    /// <summary>
    /// Ensures standard directories exist and cleans up any old buggy legacy folders.
    /// </summary>
    public static void Initialize()
    {
        if (_initialized) return;

        lock (InitLock)
        {
            if (_initialized) return;

            try
            {
                MigratePreviousVersionData();
                CleanupLegacyDirectories();
                PurgeOldLogs(DefaultLogRetentionDays);

                EnsureDirectoryExists(AppDirectory);
                EnsureDirectoryExists(VersionDirectory);
                EnsureDirectoryExists(DataDirectory);
                EnsureDirectoryExists(SettingsDirectory);
                EnsureDirectoryExists(LogsDirectory);
                EnsureDirectoryExists(CacheDirectory);
                EnsureDirectoryExists(AttachmentsDirectory);
                EnsureDirectoryExists(BundleCacheDirectory);
            }
            catch
            {
                // Never crash app startup due to directory initialization.
            }
            finally
            {
                _initialized = true;
            }
        }
    }

    private static void EnsureDirectoryExists(string dir)
    {
        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }

    private static void MigratePreviousVersionData()
    {
#if ANDROID || IOS
        return;
#else
        try
        {
            var root = AppDirectory;
            if (string.Equals(root, VersionDirectory, StringComparison.OrdinalIgnoreCase)) return;
            if (Directory.Exists(Path.Combine(root, "Data"))
                && Directory.EnumerateFiles(Path.Combine(root, "Data"), "mostaqlk*.db").Any()) return;

            var source = Directory.GetDirectories(root)
                .Where(d => !string.Equals(d, VersionDirectory, StringComparison.OrdinalIgnoreCase))
                .Where(d => Directory.Exists(Path.Combine(d, "Data"))
                    && Directory.EnumerateFiles(Path.Combine(d, "Data"), "mostaqlk*.db").Any())
                .OrderByDescending(d => Directory.GetLastWriteTimeUtc(d))
                .FirstOrDefault();
            if (source == null) return;

            CopyMissingFiles(Path.Combine(source, "Data"), Path.Combine(root, "Data"));
            CopyMissingFiles(Path.Combine(source, "Settings"), Path.Combine(root, "Settings"));
        }
        catch
        {
            // Migration is best-effort; it must never block startup.
        }
#endif
    }

    private static void CopyMissingFiles(string source, string target)
    {
        if (!Directory.Exists(source)) return;
        Directory.CreateDirectory(target);

        foreach (var file in Directory.GetFiles(source))
        {
            var dest = Path.Combine(target, Path.GetFileName(file));
            if (!File.Exists(dest))
            {
                File.Copy(file, dest);
            }
        }

        foreach (var dir in Directory.GetDirectories(source))
        {
            CopyMissingFiles(dir, Path.Combine(target, Path.GetFileName(dir)));
        }
    }

    private static string ResolveVersionedAppDirectory()
    {
        var root = ResolveAppDirectory();
#if ANDROID || IOS
        return root;
#else
        return Path.Combine(root, VersionTag);
#endif
    }

    private static string ResolveAppDirectory()
    {
        // A test-only root, honoured only when explicitly set — and read from ChannelIdentity, the one
        // file that owns OS identity, because the same run that redirects this tree also gets
        // isolated named objects. Everything else follows from here: Data, Settings, Cache and the
        // WebView2 profile all derive from AppDirectory, so one variable isolates one run completely.
        // Unset, behaviour is byte-identical to before, and the birth certificate records it so a
        // redirected run is never a silent surprise in a later log.
        if (ChannelIdentity.TestDataRoot is { } testRoot)
        {
            return testRoot;
        }

#if ANDROID || IOS
        try
        {
            if (!string.IsNullOrEmpty(Microsoft.Maui.Storage.FileSystem.AppDataDirectory))
            {
                return Microsoft.Maui.Storage.FileSystem.AppDataDirectory;
            }
        }
        catch { }
#endif

        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                localAppData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
            }
            return Path.Combine(localAppData, AppName);
        }

        if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, "Library", "Application Support", AppName);
        }

        if (OperatingSystem.IsLinux())
        {
            var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (string.IsNullOrWhiteSpace(xdgData))
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                xdgData = Path.Combine(home, ".local", "share");
            }
            return Path.Combine(xdgData, ChannelIdentity.AppName.ToLowerInvariant());
        }

#if ANDROID || IOS || MACCATALYST
        try
        {
            return Microsoft.Maui.Storage.FileSystem.AppDataDirectory;
        }
        catch { }
#endif
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
    }

    private static string ResolveDataDirectory()
    {
#if ANDROID || IOS
        return AppDirectory;
#else
        return Path.Combine(AppDirectory, "Data");
#endif
    }

    private static string ResolveSettingsDirectory()
    {
#if ANDROID || IOS
        return AppDirectory;
#else
        return Path.Combine(AppDirectory, "Settings");
#endif
    }

    private static string ResolveLogsDirectory()
    {
        var isoDate = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return Path.Combine(VersionDirectory, "log", isoDate);
    }

    private static string ResolveCacheDirectory()
    {
#if ANDROID || IOS
        try
        {
            if (!string.IsNullOrEmpty(Microsoft.Maui.Storage.FileSystem.CacheDirectory))
            {
                return Microsoft.Maui.Storage.FileSystem.CacheDirectory;
            }
        }
        catch { }
#endif

        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(AppDirectory, "Cache");
        }

        if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, "Library", "Caches", AppName);
        }

        if (OperatingSystem.IsLinux())
        {
            var xdgCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
            if (string.IsNullOrWhiteSpace(xdgCache))
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                xdgCache = Path.Combine(home, ".cache");
            }
            return Path.Combine(xdgCache, ChannelIdentity.AppName.ToLowerInvariant());
        }

#if ANDROID || IOS || MACCATALYST
        try
        {
            return Microsoft.Maui.Storage.FileSystem.CacheDirectory;
        }
        catch { }
#endif
        return Path.Combine(AppDirectory, "Cache");
    }

    /// <summary>
    /// Removes legacy unidiomatic / bug-generated folders like `%LocalAppData%\User Name`
    /// or `%LocalAppData%\com.companyname.mostaqlk`.
    /// </summary>
    public static void CleanupLegacyDirectories()
    {
        if (!OperatingSystem.IsWindows()) return;

        // The legacy folders below only ever belonged to the stable channel; a canary build must
        // never delete anything outside its own root.
        if (ChannelIdentity.IsCanary) return;

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData)) return;

        string[] legacyFoldersToDelete =
        [
            Path.Combine(localAppData, "User Name"),
            Path.Combine(localAppData, "com.companyname.mostaqlk"),
            Path.Combine(localAppData, "com.mostaqlk")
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

    /// <summary>Default log retention window applied by <see cref="Initialize"/> and startup purges.</summary>
    public static readonly PositiveInt DefaultLogRetentionDays = PositiveInt.From(PlainInt.From(7));

    /// <summary>
    /// Deletes daily log directories (<c>log/yyyy-MM-dd</c>) and legacy log files older than the retention period (default 7 days).
    /// Safe against locked files and never touches today's active logging folder.
    /// </summary>
    /// <param name="retentionDays">Number of days of logs to retain (must be &gt; 0).</param>
    public static void PurgeOldLogs(PositiveInt retentionDays)
    {
        try
        {
            var now = UtcTimestamp.Now();
            LogDirectoryPurger.Purge(FilePathBrand.From(PlainString.From(BaseLogsDirectory)), retentionDays, now);
            if (!string.Equals(VersionDirectory, AppDirectory, StringComparison.OrdinalIgnoreCase))
            {
                LogDirectoryPurger.PruneSiblingVersions(
                    FilePathBrand.From(PlainString.From(AppDirectory)),
                    TypedVersionTag,
                    retentionDays,
                    now);
            }
        }
        catch
        {
            // Best-effort log retention purge
        }
    }
}
