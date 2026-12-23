namespace MostaqlK.Core.Platform;

/// <summary>
/// Build channel of the running process. The stable build is the default; CI selects the canary
/// variant with <c>-p:Channel=canary</c>, which compiles <c>ChannelIdentity.Canary.cs</c> instead of
/// <c>ChannelIdentity.Stable.cs</c> (per-variant files, never <c>#if</c> in bodies). Every
/// persistent OS identity — data root, named kernel objects, AUMID, toast COM CLSID, startup value
/// — derives from here so a stable and a canary build can run side by side without sharing state.
/// The channel axis is the only one that feeds OS identity (the two must coexist); sources and
/// settings scopes are data axes and never change these names.
/// </summary>
public static partial class ChannelIdentity
{
    // Seam fulfilled by ChannelIdentity.Stable.cs / ChannelIdentity.Canary.cs:
    //   static readonly string BuildSuffix       — "" on stable, ".Canary" on canary
    //   const string ToastActivatorClsid         — per-channel toast COM server id
    // IsCanary is derived from Suffix below, so a host override can never leave the probe pointing
    // at a different channel than the names it guards.

    private static string? _hostSuffix;

    /// <summary>
    /// The channel suffix in force. Deliberately NOT a <c>const</c>: the compiler copies a <c>const</c>
    /// into every assembly that reads it, so a desktop whose Engine rebuild was skipped kept baking one
    /// channel's suffix into its own strings while everything derived inside the Engine used the other's
    /// — one binary then living in two channels' data roots, mutexes and AUMID at once.
    /// </summary>
    public static string Suffix => _hostSuffix ?? BuildSuffix;

    /// <summary>
    /// Host seam: pins the channel this process belongs to, from a stamp the host owns (the desktop
    /// reads its own build's application title), so identity never depends on which Engine assembly
    /// happened to be linked. Call before the first identity read; pass <c>null</c> to hand the
    /// decision back to this assembly's compiled variant. Returns the previous override.
    /// </summary>
    // boundary: host/OS interop seam — the host stamps a raw suffix string (or null to clear);
    // null-vs-empty distinction is load-bearing and pinned by ChannelIdentityHostTests.
    public static string? SetHostChannel(string? hostSuffix)
    {
        var previous = _hostSuffix;
        _hostSuffix = hostSuffix;
        return previous;
    }

    /// <summary>
    /// The channel-independent brand prefix. Only for logic that must recognize <em>any</em>
    /// channel's artifacts (e.g. the foreign bundle-cache guard); identity itself always uses
    /// <see cref="AppName"/>.
    /// </summary>
    public const string BaseAppName = "MostaqlK";

    /// <summary>Root identity and app-data folder name: <c>MostaqlK</c> or <c>MostaqlK.Canary</c>.</summary>
    public static string AppName => BaseAppName + Suffix;

    /// <summary>AppUserModelID and Start Menu shortcut identity (<c>MostaqlK.App</c> / <c>MostaqlK.Canary.App</c>).</summary>
    public static string Aumid => AppName + ".App";

    public static string SingletonMutexName => @"Local\" + AppName + ".App.Singleton" + RunDiscriminator;
    public static string WakeEventName => @"Local\" + AppName + ".App.Wake" + RunDiscriminator;

    /// <summary>
    /// The single-instance key, isolated for an instrumented run for the same reason the channel
    /// suffix isolates stable from canary: without it, launching a test build while the owner's app
    /// is open does not start a second process — it redirects into theirs and exits, so the "test"
    /// silently measures nothing.
    /// </summary>
    public static string AppInstanceKey => AppName + ".App.Singleton.Instance" + RunDiscriminator;
    public static string WatchdogMutexName => @"Local\" + AppName + ".App.Watchdog" + RunDiscriminator;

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
    public static string? TestDataRoot => ResolveTestDataRoot();

    /// <summary>Empty for a normal launch; a discriminator when <see cref="TestDataRoot"/> is active.</summary>
    private static string RunDiscriminator => TestDataRoot is null ? string.Empty : ".isolated";

    private static string? ResolveTestDataRoot()
    {
        var raw = MostaqlK.Core.Environment.ProcessEnvironment.Get(TestDataRootVariable);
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
            System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), AppName);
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
    public static string StartupRunValueName => AppName;

    public static string TrayIconTempDirectoryName => AppName + "_TrayIcons";

    /// <summary>Channel probe for guards and badges — the canary build is the one carrying a suffix.</summary>
    public static bool IsCanary => Suffix.Length > 0;
}
