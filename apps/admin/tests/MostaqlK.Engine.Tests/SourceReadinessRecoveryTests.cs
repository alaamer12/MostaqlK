using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// The readiness gate is fail-closed on purpose, but it cached the one initialization task forever: a
/// single cookie-store hiccup during startup then replayed that same fault into every later fetch and
/// the pipeline stayed dead for the rest of the process. The fault must be visible once, and the next
/// wait must be a fresh attempt.
/// </summary>
public sealed class SourceReadinessRecoveryTests
{
    [Fact]
    public async Task Initialization_fault_is_surfaced_once_and_the_next_wait_retries()
    {
        var previousSink = EngineCrashReporter.Sink;
        var reports = 0;
        var attempts = 0;
        EngineCrashReporter.Sink = (_, _, _) => Interlocked.Increment(ref reports);
        var readiness = new SourceReadiness();
        readiness.Initialize(() =>
        {
            Interlocked.Increment(ref attempts);
            return attempts == 1
                ? Task.FromException(new IOException("synthetic cookie initialization fault"))
                : Task.CompletedTask;
        });

        try
        {
            // Fail closed for the fetch that hit the fault...
            await Assert.ThrowsAsync<IOException>(() => readiness.WaitAsync());
            Assert.Equal(1, reports);

            // ...but do not replay that fault at every later fetch.
            await readiness.WaitAsync();
            Assert.Equal(2, attempts);
            Assert.Equal(1, reports);

            await readiness.WaitAsync();
            Assert.Equal(2, attempts);
            Assert.Equal(1, reports);
        }
        finally
        {
            EngineCrashReporter.Sink = previousSink;
        }
    }

    [Fact]
    public async Task Concurrent_waiters_share_one_report_for_one_faulted_attempt()
    {
        var previousSink = EngineCrashReporter.Sink;
        var reports = 0;
        var attempts = 0;
        EngineCrashReporter.Sink = (_, _, _) => Interlocked.Increment(ref reports);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fault = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readiness = new SourceReadiness();
        readiness.Initialize(() =>
        {
            Interlocked.Increment(ref attempts);
            started.TrySetResult();
            return attempts == 1 ? fault.Task : Task.CompletedTask;
        });

        try
        {
            await started.Task;
            var waits = new[] { readiness.WaitAsync(), readiness.WaitAsync(), readiness.WaitAsync() };
            fault.SetException(new IOException("synthetic shared fault"));

            var outcomes = new List<string>();
            foreach (var wait in waits)
            {
                outcomes.Add(await ObserveAsync(wait));
            }

            Assert.Equal(new[] { "fault", "fault", "fault" }, outcomes, StringComparer.Ordinal);
            Assert.Equal(1, reports);
            Assert.Equal(1, attempts);

            await readiness.WaitAsync();
            Assert.Equal(2, attempts);
        }
        finally
        {
            fault.TrySetResult();
            EngineCrashReporter.Sink = previousSink;
        }
    }

    /// <summary>
    /// The retry rule is keyed on the attempt, not on which caller noticed it. A waiter that was already
    /// cancelling when the initialization faulted used to leave the faulted task cached, so every later
    /// fetch replayed that one exception and the pipeline stayed dead for the rest of the process.
    /// </summary>
    [Fact]
    public async Task A_cancelled_waiter_does_not_cache_the_fault_for_every_later_fetch()
    {
        var previousSink = EngineCrashReporter.Sink;
        var reports = 0;
        var attempts = 0;
        EngineCrashReporter.Sink = (_, _, _) => Interlocked.Increment(ref reports);
        var fault = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readiness = new SourceReadiness();
        readiness.Initialize(() =>
        {
            Interlocked.Increment(ref attempts);
            return attempts == 1 ? fault.Task : Task.CompletedTask;
        });

        try
        {
            using var cancellation = new CancellationTokenSource();
            var waiting = readiness.WaitAsync(cancellation.Token);
            cancellation.Cancel();
            fault.SetException(new IOException("synthetic fault observed by a cancelling waiter"));
            await Assert.ThrowsAsync<IOException>(() => waiting);
            Assert.Equal(1, attempts);

            await readiness.WaitAsync();
            Assert.Equal(2, attempts);
        }
        finally
        {
            fault.TrySetResult();
            EngineCrashReporter.Sink = previousSink;
        }
    }

    [Fact]
    public async Task Uninitialized_gate_still_fails_closed()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new SourceReadiness().WaitAsync(CancellationToken.None));
    }

    private static async Task<string> ObserveAsync(Task wait)
    {
        try
        {
            await wait;
            return "ready";
        }
        catch (IOException)
        {
            return "fault";
        }
    }
}
