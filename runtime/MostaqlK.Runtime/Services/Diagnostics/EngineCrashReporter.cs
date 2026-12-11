using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Diagnostics;

/// <summary>
/// The Engine's "this fault belongs to the host" seam. The crash sites the Engine owns (poll loop,
/// worker pool, enrichment worker, readiness gate) report through here; a host that owns a crash log
/// installs its reporter as <see cref="Sink"/> so a pipeline death still leaves the full crash record,
/// while a host that installs none (Admin, test harnesses) is left with the interaction-log FAULT line.
/// </summary>
public static class EngineCrashReporter
{
    /// <summary>
    /// Host-set crash sink, wired once from the composition root — the same injection pattern as
    /// <see cref="InteractionLogger.LogFilePathResolver"/> and the <c>DeferredPreferences.FaultSink</c>
    /// seam. Null means "no host reporter": <see cref="Report"/> then logs locally instead.
    /// </summary>
    public static Action<string, Exception, object?>? Sink { get; set; }

    public static void Report(PlainString checkpoint, Exception exception, object? data = null)
    {
        var sink = Sink;
        try
        {
            // The sink goes first on purpose: it is the path that owns the crash-log block and the
            // terminal Sentry classification, and the desktop's own dedupe (HandledReportingPolicy)
            // then stops the FAULT line below from sending a second event for the same exception.
            sink?.Invoke(checkpoint.Value, exception, data);
        }
        catch
        {
            // A reporting path must never become the crash it is reporting.
        }

        InteractionLogger.Fault(checkpoint, exception, data);
    }
}
