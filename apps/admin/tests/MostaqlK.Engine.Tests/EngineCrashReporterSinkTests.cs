using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// The Engine owns the fault sites; the host owns what a crash means. Without the sink the desktop's
/// pipeline crashes degraded to one interaction-log line (no crash.log block, no terminal Sentry
/// classification), which is the evidence the long-idle postmortems are built from.
/// </summary>
public sealed class EngineCrashReporterSinkTests
{
    [Fact]
    public void Installed_sink_receives_each_reported_fault_exactly_once()
    {
        var previous = EngineCrashReporter.Sink;
        var calls = 0;
        Exception? seen = null;
        EngineCrashReporter.Sink = (_, exception, _) =>
        {
            calls++;
            seen = exception;
        };
        var fault = new InvalidOperationException("synthetic pipeline fault");
        var checkpoint = $"EngineCrashReporterSinkTests.ExactlyOnce.{Guid.NewGuid():N}";
        try
        {
            EngineCrashReporter.Report(PlainString.From(checkpoint), fault, new { WorkerId = 1 });

            Assert.Equal(1, calls);
            Assert.Same(fault, seen);
        }
        finally
        {
            EngineCrashReporter.Sink = previous;
        }
    }

    [Fact]
    public void Without_a_sink_the_fault_still_reaches_the_interaction_log()
    {
        var previous = EngineCrashReporter.Sink;
        var checkpoint = $"EngineCrashReporterSinkTests.Fallback.{Guid.NewGuid():N}";
        EngineCrashReporter.Sink = null;
        try
        {
            EngineCrashReporter.Report(PlainString.From(checkpoint), new IOException("synthetic headless fault"));

            Assert.Contains(
                $"FAULT | {checkpoint}",
                File.ReadAllText(InteractionLogger.LogFilePath_ForTests),
                StringComparison.Ordinal);
        }
        finally
        {
            EngineCrashReporter.Sink = previous;
        }
    }

    [Fact]
    public void A_failing_sink_never_becomes_the_crash_it_reports()
    {
        var previous = EngineCrashReporter.Sink;
        var checkpoint = $"EngineCrashReporterSinkTests.ThrowingSink.{Guid.NewGuid():N}";
        EngineCrashReporter.Sink = static (_, _, _) => throw new IOException("synthetic sink failure");
        try
        {
            EngineCrashReporter.Report(PlainString.From(checkpoint), new InvalidOperationException("synthetic fault"));

            Assert.Contains(
                $"FAULT | {checkpoint}",
                File.ReadAllText(InteractionLogger.LogFilePath_ForTests),
                StringComparison.Ordinal);
        }
        finally
        {
            EngineCrashReporter.Sink = previous;
        }
    }
}
