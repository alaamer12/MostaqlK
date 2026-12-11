using System.Runtime.CompilerServices;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Diagnostics;

/// <summary>
/// Pure sampling rules for forwarding a CAUGHT exception to telemetry (the seam that makes a
/// swallowed throw visible outside the local log). Isolated (no Sentry, no MAUI, no IO) so the
/// crash-path tests can prove budget, suppression and dedupe without a network or an SDK.
/// <para>
/// Why this exists at all: the dev69 crash loop was invisible for 9 days because a composition
/// catch threw, swallowed, and called nothing. The local <c>FAULT</c> line is now unconditional
/// and first; this policy only gates the network side, so the worst outcome of any decision here
/// is "not forwarded yet", never "never happened".
/// </para>
/// </summary>
public enum HandledReportDecision
{
    /// <summary>Send now (fresh key within budget, or a due re-report with nothing suppressed since).</summary>
    Report,

    /// <summary>Send now and carry the count of occurrences suppressed since the last send.</summary>
    ReportWithSuppressed,

    /// <summary>Local log only; count it so a later re-report can prove how many were hidden.</summary>
    Suppress,

    /// <summary>This checkpoint never forwards — its sink or sender already owns a send.</summary>
    Exempt,
}

/// <summary>
/// Per-process budget for handled-exception forwarding, keyed by <c>checkpoint | exceptionType</c>.
/// Counting is per-process on purpose: a crash loop is many processes, and a fresh instance
/// re-reporting a live defect is correct — Sentry groups by stack, so re-reports collapse into
/// the same issue instead of spamming. The <see cref="PerProcessReportCeiling"/> exists because
/// the SDK's worker queue is bounded and overflow EVICTS queued items — an uncapped UI-thread
/// storm would drop exactly the fatal dump events the crash forwarder sends.
/// </summary>
public static class HandledReportingPolicy
{
    /// <summary>Fresh sends allowed per key before suppression starts.</summary>
    public static readonly PositiveInt InitialBudgetPerKey = PositiveInt.From(PlainInt.From(3));

    /// <summary>Quiet interval after which a still-occurring key re-reports once (with the suppressed count).</summary>
    public static readonly TimeSpan ReReportInterval = TimeSpan.FromMinutes(10);

    /// <summary>Hard cap on forwards per process, across all keys (queue-eviction protection).</summary>
    public static readonly PositiveInt PerProcessReportCeiling = PositiveInt.From(PlainInt.From(40));

    /// <summary>
    /// Checkpoints whose sink or caller already owns a telemetry send, or whose firehose must
    /// never reach the network: the first-chance probe logs every throw under the diag flag;
    /// the two unhandled paths send through <c>CrashReporter.Report</c> themselves.
    /// </summary>
    public static IReadOnlyList<NonEmptyString> ExemptCheckpoints { get; } =
    [
        NonEmptyString.From(PlainString.From("FirstChance")),
        NonEmptyString.From(PlainString.From("AppDomain.UnhandledException")),
        NonEmptyString.From(PlainString.From("TaskScheduler.UnobservedTaskException")),
    ];

    private sealed class KeyState
    {
        public int Reported;
        public int SuppressedSinceLastSend;
        public DateTimeOffset LastReportUtc;
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<string, KeyState> Keys = new(StringComparer.Ordinal);
    private static readonly ConditionalWeakTable<Exception, object> Forwarded = new();
    private static int _totalForwarded;

    public static PlainBool IsExempt(NonEmptyString checkpoint)
    {
        foreach (var exempt in ExemptCheckpoints)
        {
            if (string.Equals(exempt.Value, checkpoint.Value, StringComparison.Ordinal))
            {
                return PlainBool.True;
            }
        }

        return PlainBool.False;
    }

    /// <summary>Decides whether this occurrence may be forwarded. Thread-safe; never throws.</summary>
    public static HandledReportDecision Decide(NonEmptyString checkpoint, Exception exception, UtcTimestamp utcNow)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var discriminator = NonEmptyString.From(PlainString.From(exception.GetType().FullName ?? exception.GetType().Name));
        return Decide(checkpoint, discriminator, utcNow);
    }

    /// <summary>
    /// Discriminator-keyed form: the same budget for non-exception faults whose natural dedupe key
    /// is not a type name — a <c>DomainError</c> forwards under its <c>Code</c>, so a permanent 403
    /// on every poll cycle is ONE budgeted signal, not an event per cycle.
    /// </summary>
    public static HandledReportDecision Decide(NonEmptyString checkpoint, NonEmptyString discriminator, UtcTimestamp utcNow)
    {
        if (IsExempt(checkpoint).Value)
        {
            return HandledReportDecision.Exempt;
        }

        var key = checkpoint.Value + "|" + discriminator.Value;
        var now = utcNow.Primitive.Value;

        lock (Gate)
        {
            if (_totalForwarded >= PerProcessReportCeiling.Value)
            {
                return HandledReportDecision.Suppress;
            }

            if (!Keys.TryGetValue(key, out var state))
            {
                state = new KeyState();
                Keys[key] = state;
            }

            if (state.Reported < InitialBudgetPerKey.Value)
            {
                state.Reported++;
                state.LastReportUtc = now;
                _totalForwarded++;
                return state.SuppressedSinceLastSend > 0
                    ? HandledReportDecision.ReportWithSuppressed
                    : HandledReportDecision.Report;
            }

            if (now - state.LastReportUtc >= ReReportInterval)
            {
                state.Reported++;
                state.LastReportUtc = now;
                _totalForwarded++;
                // The re-report carries the count; only ReportWithSuppressed when it actually hides something.
                return state.SuppressedSinceLastSend > 0
                    ? HandledReportDecision.ReportWithSuppressed
                    : HandledReportDecision.Report;
            }

            state.SuppressedSinceLastSend++;
            return HandledReportDecision.Suppress;
        }
    }

    /// <summary>Occurrences suppressed since the last forward for this key; also RESETS the counter (the event carries it).</summary>
    public static NonNegativeInt TakeSuppressedCount(NonEmptyString checkpoint, Exception exception) =>
        TakeSuppressedCount(
            checkpoint,
            NonEmptyString.From(PlainString.From(exception.GetType().FullName ?? exception.GetType().Name)));

    /// <summary>Discriminator form, matching <see cref="Decide(NonEmptyString,NonEmptyString,UtcTimestamp)"/>.</summary>
    public static NonNegativeInt TakeSuppressedCount(NonEmptyString checkpoint, NonEmptyString discriminator)
    {
        var key = checkpoint.Value + "|" + discriminator.Value;
        lock (Gate)
        {
            if (Keys.TryGetValue(key, out var state))
            {
                var n = state.SuppressedSinceLastSend;
                state.SuppressedSinceLastSend = 0;
                return NonNegativeInt.From(PlainInt.From(n));
            }
        }

        return NonNegativeInt.Zero;
    }

    public static NonNegativeInt TotalForwarded
    {
        get
        {
            lock (Gate)
            {
                return NonNegativeInt.From(PlainInt.From(_totalForwarded));
            }
        }
    }

    /// <summary>
    /// Marks an exception object as already forwarded exactly once. Sites that call BOTH
    /// <c>CrashReporter.Report</c> (which sends) and <c>InteractionLogger.Fault</c> (whose observer
    /// would send again) produce one event, whichever ran first. Identity-based, so a new throw
    /// with the same message is a new candidate — Sentry's own grouping collapses true repeats.
    /// </summary>
    public static PlainBool TryMarkExceptionForwarded(Exception exception)
    {
        lock (Gate)
        {
            if (Forwarded.TryGetValue(exception, out _))
            {
                return PlainBool.False;
            }

            Forwarded.Add(exception, new object());
            return PlainBool.True;
        }
    }

    /// <summary>Test isolation only; production state is per-process by design.</summary>
    public static void ResetForTests()
    {
        lock (Gate)
        {
            Keys.Clear();
            Forwarded.Clear(); // instance Clear() exists since .NET 9; we target net10 on every TFM
            _totalForwarded = 0;
        }
    }
}
