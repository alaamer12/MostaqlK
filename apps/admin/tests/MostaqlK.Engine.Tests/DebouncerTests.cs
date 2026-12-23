using MostaqlK.Core;

namespace MostaqlK.Engine.Tests;

public sealed class DebouncerTests
{
    [Fact]
    public async Task Schedule_fires_action_once_after_the_quiet_window()
    {
        using var debouncer = new Debouncer(TimeSpan.FromMilliseconds(40));
        var fired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int runs = 0;

        debouncer.Schedule(_ =>
        {
            Interlocked.Increment(ref runs);
            fired.TrySetResult();
            return Task.CompletedTask;
        });

        // WaitAsync throws TimeoutException if the action never fires.
        await fired.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, Volatile.Read(ref runs));
    }

    [Fact]
    public async Task Reschedule_cancels_the_pending_call_so_only_the_latest_fires()
    {
        using var debouncer = new Debouncer(TimeSpan.FromMilliseconds(60));
        int firstRuns = 0;
        var secondFired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        debouncer.Schedule(_ =>
        {
            Interlocked.Increment(ref firstRuns);
            return Task.CompletedTask;
        });

        // Restart immediately — still inside the quiet window, and deterministic under
        // parallel-suite load where a fixed Task.Delay could overshoot the 60ms window
        // and let the first schedule fire legitimately.
        debouncer.Schedule(_ =>
        {
            secondFired.TrySetResult();
            return Task.CompletedTask;
        });

        await secondFired.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(120); // well past the first schedule's original window
        Assert.Equal(0, Volatile.Read(ref firstRuns));
    }

    [Fact]
    public async Task Dispose_cancels_a_pending_call()
    {
        var debouncer = new Debouncer(TimeSpan.FromMilliseconds(30));
        int runs = 0;

        debouncer.Schedule(_ =>
        {
            Interlocked.Increment(ref runs);
            return Task.CompletedTask;
        });

        debouncer.Dispose();
        await Task.Delay(120);
        Assert.Equal(0, Volatile.Read(ref runs));
    }

    [Fact]
    public void Schedule_after_dispose_throws()
    {
        var debouncer = new Debouncer(TimeSpan.FromMilliseconds(10));
        debouncer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => debouncer.Schedule(_ => Task.CompletedTask));
    }
}
