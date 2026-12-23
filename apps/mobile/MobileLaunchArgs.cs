using MostaqlK.Types.Primitives;

namespace MostaqlK;

/// <summary>
/// Process-entry capture of platform launch arguments for the visual-parity harness.
/// <c>adb shell am start -e key value</c> delivers string extras on the Android launch
/// <c>Intent</c>; the platform partial flattens the allowlisted parity keys into
/// <c>--key=value</c> arguments that <see cref="App"/> and
/// <see cref="MobileStartupNavigation"/> parse exactly like desktop command-line arguments.
/// Populated only in DEBUG builds — in Release every capture is a no-op and
/// <see cref="Args"/> stays empty, so external intents can never bypass onboarding, override
/// theme/source, or trigger parity chrome hiding in production.
/// </summary>
public static partial class MobileLaunchArgs
{
    private static readonly System.Threading.Lock SyncRoot = new();
    private static IReadOnlyList<PlainString> _args = Array.Empty<PlainString>();

    /// <summary>The flattened <c>--key=value</c> argument list for this process launch.</summary>
    public static IReadOnlyList<PlainString> Args
    {
        get
        {
            lock (SyncRoot)
            {
                return _args;
            }
        }
    }

    /// <summary>Raised on the main thread when a warm-start intent carries parity extras.</summary>
    public static event Action? WarmStartRequested;

    /// <summary>Atomically replaces the captured argument list (empty clears stale warm-start args).</summary>
    internal static void Publish(IReadOnlyList<PlainString> args)
    {
        lock (SyncRoot)
        {
            _args = args;
        }
    }

    /// <summary>
    /// Warm-start tail: raises <see cref="WarmStartRequested"/> on the main thread when the
    /// freshly captured args are non-empty. Platform partials call this after their own
    /// intent capture so stale extras from a previous launch cannot replay.
    /// </summary>
    internal static void RaiseWarmStart()
    {
        if (Args.Count == 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() => WarmStartRequested?.Invoke());
    }
}
