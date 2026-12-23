namespace MostaqlK.Core.Environment;

/// <summary>
/// Ambient environment context for the shared library tier. Hosts (admin,
/// desktop, telegram, tests) establish the mode once at boot via
/// <see cref="Use"/>; library code then asks capability questions through
/// <see cref="Current"/> instead of reading env vars itself. This is the
/// mechanism that lets runtime/sources honor dev/test hooks only when the
/// host's mode permits them.
/// </summary>
public static class EnvironmentContext
{
    private static readonly System.Threading.Lock Gate = new();
    private static EnvironmentMode _mode = EnvironmentMode.Production;
    private static EnvironmentCapabilities _capabilities = EnvironmentCapabilities.For(EnvironmentMode.Production);

    /// <summary>The mode the current host declared at boot. Defaults to Production (safest).</summary>
    public static EnvironmentMode Mode
    {
        get { lock (Gate) { return _mode; } }
    }

    /// <summary>The capability matrix for <see cref="Mode"/>.</summary>
    public static EnvironmentCapabilities Capabilities
    {
        get { lock (Gate) { return _capabilities; } }
    }

    /// <summary>
    /// Establishes the ambient mode for this process. Hosts call this once at
    /// boot after their seam resolves the mode; tests may scope it.
    /// </summary>
    public static void Use(EnvironmentMode mode)
    {
        lock (Gate)
        {
            _mode = mode;
            _capabilities = EnvironmentCapabilities.For(mode);
        }
    }

    /// <summary>Test hook: restores the safest default (Production).</summary>
    public static void ResetForTests() => Use(EnvironmentMode.Production);
}
