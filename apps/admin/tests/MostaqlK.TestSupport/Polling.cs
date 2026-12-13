namespace MostaqlK.TestSupport;

/// <summary>
/// Bounded condition polling for tests: replaces fixed <c>Task.Delay</c>
/// sleeps with a wait on the observable condition, so fast runs do not pay
/// the full delay and slow runs fail with <see cref="TimeoutException"/>
/// instead of a flaky assertion. Negative assertions ("nothing happened for
/// N ms") are not conditions — keep an explicit bounded delay for those.
/// </summary>
public static class Polling
{
    /// <summary>
    /// Polls <paramref name="condition"/> every <paramref name="interval"/>
    /// until it returns <see langword="true"/> or <paramref name="timeout"/>
    /// elapses, in which case a <see cref="TimeoutException"/> is thrown.
    /// The condition is evaluated once before the first delay.
    /// </summary>
    public static Task PollUntilAsync(
        Func<bool> condition,
        TimeSpan timeout,
        TimeSpan interval,
        CancellationToken cancellationToken = default) =>
        PollUntilAsync(() => Task.FromResult(condition()), timeout, interval, cancellationToken);

    /// <summary>Async-condition overload of <see cref="PollUntilAsync(Func{bool}, TimeSpan, TimeSpan, CancellationToken)"/>.</summary>
    public static async Task PollUntilAsync(
        Func<Task<bool>> condition,
        TimeSpan timeout,
        TimeSpan interval,
        CancellationToken cancellationToken = default)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await condition().ConfigureAwait(false))
            {
                return;
            }

            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);
            if (elapsed >= timeout)
            {
                throw new TimeoutException(
                    $"Polling condition was not met within {timeout}.");
            }

            var remaining = timeout - elapsed;
            var delay = interval < remaining ? interval : remaining;
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }
}
