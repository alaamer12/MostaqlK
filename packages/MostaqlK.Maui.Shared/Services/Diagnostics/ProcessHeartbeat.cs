using System.Diagnostics;
using MostaqlK.Core.Diagnostics;
using MostaqlK.Core.Platform;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Diagnostics;

/// <summary>
/// Periodic process-health line written to <c>log/&lt;date&gt;/heartbeat.log</c>.
/// <para>
/// Before this existed, a process that died silently in the tray left no trace of <i>when</i> it died
/// or what state it was in: the interaction log only records events (a quiet poll cycle writes nothing),
/// so the 2026-10-19 crash at 13:49 looked like "last log 13:21". The last heartbeat now brackets the
/// time of death to within one interval, and the trend of finalizer backlog / GC counts / handles /
/// threads / memory shows whether native-object churn (the root cause of that crash) is back.
/// </para>
/// </summary>
public static class ProcessHeartbeat
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);

    private static Timer? _timer;
    private static Func<PlainString>? _stateProvider;
    private static readonly long StartedAtTimestamp = Environment.TickCount64;
    private static long _beat;

    /// <summary>
    /// Starts the heartbeat (idempotent). <paramref name="stateProvider"/> adds app-level state to every
    /// line (e.g. background/foreground) and must be cheap and thread-safe.
    /// </summary>
    public static void Start(Func<PlainString>? stateProvider = null)
    {
        _stateProvider = stateProvider;
        if (_timer is not null)
        {
            return;
        }

        Write("start");
        _timer = new Timer(_ => Write("beat"), null, Interval, Interval);
    }

    /// <summary>Writes one immediate line tagged with <paramref name="reason"/> (e.g. a lifecycle transition).</summary>
    public static void Mark(PlainString reason) => Write(reason.Value);

    // A3 (radar-iterationcount postmortem): the finalizer flood that FED the dev69 fail-fast was
    // readable in heartbeat.log the whole time (finalizePending 6,138 frozen at death) — nobody
    // was watching. The arithmetic itself lives in FinalizerFloodPolicy (pure, CrashPathTests
    // replay the incident's real beat numbers); this is only the latch + the two reporting calls.
    private static long _previousPending = -1;
    private static bool _floodEpisode;

    private static void WatchFinalizerFlood(long pending)
    {
        try
        {
            if (NonNegativeLong.TryFrom(PlainLong.From(pending), out var currentPending))
            {
                var sustaining = NonNegativeLong.TryFrom(PlainLong.From(_previousPending), out var previousPending)
                    && FinalizerFloodPolicy.IsSustaining(previousPending, currentPending).Value;
                if (sustaining && !_floodEpisode)
                {
                    _floodEpisode = true;
                    InteractionLogger.Mark(PlainString.From("Heartbeat.FinalizerFlood"), PlainString.From("A"), new { pending, previous = _previousPending, threshold = FinalizerFloodPolicy.Threshold.Value });
                    CrashReporter.ReportHandled(NonEmptyString.From(PlainString.From("ProcessHeartbeat.FinalizerFlood")),
                        new ApplicationException(
                            $"Finalizer backlog sustained: {pending} objects pending, previous beat {_previousPending}, drained under 50% in one {Interval} interval"),
                        new { pending, previous = _previousPending });
                }
                else if (FinalizerFloodPolicy.EpisodeOver(currentPending).Value)
                {
                    _floodEpisode = false;
                }
            }
        }
        catch
        {
            // The alarm must never become the incident.
        }
        finally
        {
            _previousPending = pending;
        }
    }

    private static void Write(string reason)
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            var gc = GC.GetGCMemoryInfo();
            string state;
            try
            {
                state = _stateProvider?.Invoke() is { } provided ? provided.Value : "-";
            }
            catch (Exception ex)
            {
                state = "state-error:" + ex.GetType().Name;
            }

            var line =
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff}] #{Interlocked.Increment(ref _beat)} {reason} ") +
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"uptime={TimeSpan.FromMilliseconds(Environment.TickCount64 - StartedAtTimestamp):d\\.hh\\:mm\\:ss} {state} ") +
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"ws={process.WorkingSet64 / 1048576}MB private={process.PrivateMemorySize64 / 1048576}MB ") +
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"managed={GC.GetTotalMemory(false) / 1048576}MB gen0={GC.CollectionCount(0)} gen1={GC.CollectionCount(1)} gen2={GC.CollectionCount(2)} ") +
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"finalizePending={gc.FinalizationPendingCount} pinned={gc.PinnedObjectsCount} ") +
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"handles={process.HandleCount} threads={process.Threads.Count}") + Environment.NewLine;

            File.AppendAllText(Path.Combine(AppPaths.LogsDirectory, "heartbeat.log"), line);
            WatchFinalizerFlood(gc.FinalizationPendingCount);
        }
        catch
        {
            // Diagnostics must never become the crash.
        }
    }
}
