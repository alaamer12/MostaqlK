namespace MostaqlK.Core.Platform;

/// <summary>
/// Compile-time build channel. The stable build is the default; CI selects the canary variant with
/// <c>-p:Channel=canary</c>, which compiles <c>ChannelIdentity.Canary.cs</c> instead of
/// <c>ChannelIdentity.Stable.cs</c> (per-variant files, never <c>#if</c> in bodies). Every
/// persistent OS identity — data root, named kernel objects, AUMID, toast COM CLSID, startup value
/// — derives from here so a stable and a canary build can run side by side without sharing state.
/// The channel axis is the only one that feeds OS identity (the two must coexist); sources and
/// settings scopes are data axes and never change these names.
/// </summary>
public static partial class ChannelIdentity
{
    // Seam fulfilled by ChannelIdentity.Stable.cs / ChannelIdentity.Canary.cs:
    //   const string Suffix                  — "" on stable, ".Canary" on canary
    //   const string ToastActivatorClsid     — per-channel toast COM server id
    //   static readonly bool IsCanary        — channel probe for guards and badges

    /// <summary>
    /// The channel-independent brand prefix. Only for logic that must recognize <em>any</em>
    /// channel's artifacts (e.g. the foreign bundle-cache guard); identity itself always uses
    /// <see cref="AppName"/>.
    /// </summary>
    public const string BaseAppName = "MostaqlK";

    /// <summary>Root identity and app-data folder name: <c>MostaqlK</c> or <c>MostaqlK.Canary</c>.</summary>
    public static readonly string AppName = BaseAppName + Suffix;

    /// <summary>AppUserModelID and Start Menu shortcut identity (<c>MostaqlK.App</c> / <c>MostaqlK.Canary.App</c>).</summary>
    public static readonly string Aumid = AppName + ".App";

    public static readonly string SingletonMutexName = @"Local\" + AppName + ".App.Singleton" + RunDiscriminator;
    public static readonly string WakeEventName = @"Local\" + AppName + ".App.Wake" + RunDiscriminator;

    /// <summary>
    /// The single-instance key, isolated for an instrumented run for the same reason the channel
    /// suffix isolates stable from canary: without it, launching a test build while the owner's app
    /// is open does not start a second process — it redirects into theirs and exits, so the "test"
    /// silently measures nothing.
    /// </summary>
    public static readonly string AppInstanceKey = AppName + ".App.Singleton.Instance" + RunDiscriminator;
    public static readonly string WatchdogMutexName = @"Local\" + AppName + ".App.Watchdog" + RunDiscriminator;

    /// <summary>
    /// The explicit, opt-in test data root (env var <c>MOSTAQLK_TEST_DATA_ROOT</c>), or null. Set, it
    /// redirects this process's entire app-data tree and its named OS objects, which is what makes a
    /// real launch of the shipped binary observable — pipeline, database, WAF mint, logs — without
    /// touching the install the owner uses. Unset, every identity here is byte-identical to before.
    /// <para>
    /// Deliberately NOT applied to <see cref="Aumid"/>, <see cref="StartupRunValueName"/> or the tray
    /// temp directory: those are persisted OS writes (a Start Menu shortcut, an HKCU Run value), and
    /// inventing a second identity there would leave artifacts behind in the user's system for a run
    /// whose whole point is leaving nothing behind.
    /// </para>
    /// </summary>
    public static readonly string? TestDataRoot = ResolveTestDataRoot();

    /// <summary>Empty for a normal launch; a discriminator when <see cref="TestDataRoot"/> is active.</summary>
    private static readonly string RunDiscriminator = TestDataRoot is null ? string.Empty : ".isolated";

    private static string? ResolveTestDataRoot()
    {
        var raw = Environment.GetEnvironmentVariable(TestDataRootVariable);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string expanded;
        try
        {
            expanded = Path.GetFullPath(raw.Trim());
        }
        catch (Exception)
        {
            return null;
        }

        // Absolute only: a relative "test" root would resolve against whatever the working directory
        // happens to be, which is how a throwaway run ends up writing somewhere unexpected.
        if (!Path.IsPathRooted(expanded))
        {
            return null;
        }

        expanded = Path.TrimEndingDirectorySeparator(expanded);

        // Pointing the isolation override AT the production root would be the exact silent surprise
        // the variable exists to prevent, so the one comparison that matters is made here.
        var defaultRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
        if (string.Equals(NormalizePath(expanded), NormalizePath(defaultRoot), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(expanded);
        }
        catch (Exception)
        {
            return null;
        }

        return expanded;
    }

    private static string NormalizePath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);

    /// <summary>The one name of the override, so a gate can prove nothing reads it implicitly.</summary>
    public const string TestDataRootVariable = "MOSTAQLK_TEST_DATA_ROOT";

    /// <summary>HKCU Run value name used by the startup toggle.</summary>
    public static readonly string StartupRunValueName = AppName;

    public static readonly string TrayIconTempDirectoryName = AppName + "_TrayIcons";
}
