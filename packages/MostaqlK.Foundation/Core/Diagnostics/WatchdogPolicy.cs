using MostaqlK.Core.Environment;
using MostaqlK.Core.Platform;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Diagnostics;

/// <summary>
/// Pure decision rules for the out-of-process supervisor (<c>Platforms/Windows/AppWatchdog.cs</c>)
/// that brings the tray app back after a native fail-fast. Isolated (no Win32, no MAUI) so the
/// crash-path tests can prove the relaunch/throttle behaviour without killing real processes.
/// <para>
/// Why a supervisor at all: WinUI's XAML runtime terminates the process with
/// <c>RoFailFastWithErrorContext</c> (exit code <c>0xC000027B</c>/<c>0xC0000409</c>) from threads
/// such as the CLR finalizer thread. No managed handler — <c>Application.UnhandledException</c>,
/// <c>AppDomain.UnhandledException</c>, or a native SEH filter — can veto that, so the only way to
/// guarantee "the tray icon is still there hours later" is a second process that relaunches it.
/// </para>
/// </summary>
public static class WatchdogPolicy
{
    /// <summary>Argument that turns a <c>MostaqlK.exe</c> process into the supervisor: <c>--watchdog &lt;pid&gt;</c>.</summary>
    public static readonly NonEmptyString WatchdogArg = NonEmptyString.From(PlainString.From("--watchdog"));

    /// <summary>Passed to an app instance that was (re)launched by the supervisor, so it does not spawn a second one.</summary>
    public static readonly NonEmptyString SupervisedArg = NonEmptyString.From(PlainString.From("--supervised"));

    /// <summary>Set to <c>1</c> to disable the supervisor entirely (developer/debug escape hatch).</summary>
    public static readonly NonEmptyString DisableEnvVar = NonEmptyString.From(PlainString.From(EnvironmentVariableNames.SharedNoWatchdog));

    /// <summary>Restarts allowed inside <see cref="RestartWindow"/> before the supervisor gives up (crash loop guard).</summary>
    public static readonly PositiveInt MaxRestartsInWindow = PositiveInt.From(PlainInt.From(5));

    /// <summary>Sliding window used by the crash-loop guard.</summary>
    public static readonly TimeSpan RestartWindow = TimeSpan.FromMinutes(30);

    /// <summary>Settle delay before relaunching, so WER can finish writing the dump and the singleton mutex is released.</summary>
    public static readonly TimeSpan RelaunchDelay = TimeSpan.FromSeconds(4);

    /// <summary>Name of the per-process manual-reset event the app signals when it is exiting on purpose.</summary>
    public static NonEmptyString CleanExitEventName(PositiveInt processId) =>
        NonEmptyString.From(PlainString.From($@"Local\{ChannelIdentity.AppName}.App.CleanExit.{processId.Value}"));

    /// <summary>
    /// Parses <c>--watchdog &lt;pid&gt;</c>. Returns <c>false</c> when this process is not a supervisor.
    /// </summary>
    public static bool TryParseWatchdogArgs(IReadOnlyList<PlainString> args, out PositiveInt targetPid)
    {
        targetPid = default;
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i].EqualsOrdinalIgnoreCase(WatchdogArg) &&
                int.TryParse(args[i + 1].Value, System.Globalization.CultureInfo.InvariantCulture, out var pid) &&
                PositiveInt.TryFrom(PlainInt.From(pid), out targetPid))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when this app instance was launched by the supervisor (so it must not spawn another one).</summary>
    public static PlainBool IsSupervised(IReadOnlyList<PlainString> args) =>
        PlainBool.From(args.Any(a => a.EqualsOrdinalIgnoreCase(SupervisedArg)));

    /// <summary>
    /// Whether the primary app instance should spawn a supervisor for itself.
    /// </summary>
    public static PlainBool ShouldSpawnWatchdog(IReadOnlyList<PlainString> args, PlainBool isDebuggerAttached, PlainString? disableEnvValue) =>
        PlainBool.From(
            !isDebuggerAttached.Value &&
            !IsSupervised(args).Value &&
            !(disableEnvValue?.Trim().EqualsOrdinal(PlainString.From("1")) ?? false));

    /// <summary>
    /// Decides what the supervisor does once the watched process has exited.
    /// </summary>
    /// <param name="cleanExitSignaled">The app signalled its clean-exit event (user chose Exit / normal shutdown).</param>
    /// <param name="isSystemShuttingDown">Windows is logging off / shutting down (<c>SM_SHUTTINGDOWN</c>).</param>
    /// <param name="recentRestartsUtc">Timestamps of relaunches this supervisor already performed.</param>
    /// <param name="nowUtc">Current time.</param>
    public static WatchdogDecision Decide(
        PlainBool cleanExitSignaled,
        PlainBool isSystemShuttingDown,
        IReadOnlyCollection<UtcTimestamp> recentRestartsUtc,
        UtcTimestamp nowUtc)
    {
        if (cleanExitSignaled.Value)
        {
            return WatchdogDecision.StopCleanExit;
        }

        if (isSystemShuttingDown.Value)
        {
            return WatchdogDecision.StopSystemShutdown;
        }

        var now = nowUtc.Primitive.Value;
        var inWindow = recentRestartsUtc.Count(t => now - t.Primitive.Value <= RestartWindow);
        return inWindow >= MaxRestartsInWindow.Value
            ? WatchdogDecision.StopCrashLoop
            : WatchdogDecision.Relaunch;
    }

    /// <summary>
    /// Arguments for a supervisor-driven relaunch: always back to the tray, never a second supervisor.
    /// </summary>
    public static IReadOnlyList<NonEmptyString> RelaunchArgs() =>
        [NonEmptyString.From(PlainString.From("--silent-start")), SupervisedArg];
}

/// <summary>Outcome of <see cref="WatchdogPolicy.Decide"/>.</summary>
public enum WatchdogDecision
{
    Relaunch,
    StopCleanExit,
    StopSystemShutdown,
    StopCrashLoop,
}
