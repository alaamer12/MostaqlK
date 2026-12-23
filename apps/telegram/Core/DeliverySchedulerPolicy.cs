namespace MostaqlK.Telegram.Core;

/// <summary>
/// Pure delivery pacing policy (Ring 1): global 30 msg/s ceiling, 1 msg/s per chat,
/// Retry-After honored as integer seconds, bounded retry budget with capped exponential
/// backoff + deterministic jitter. The scheduler consumes <see cref="NextDelay"/> outputs;
/// hosts own the actual clock.
/// </summary>
public static class DeliverySchedulerPolicy
{
    /// <summary>Global send ceiling: 30 messages/second across all chats.</summary>
    public const int GlobalMessagesPerSecond = 30;

    /// <summary>Per-chat courtesy floor: 1 message/second.</summary>
    public static readonly TimeSpan PerChatInterval = TimeSpan.FromSeconds(1);

    /// <summary>Maximum delivery attempts before a row goes failed_permanent.</summary>
    public const int MaxAttempts = 5;

    /// <summary>
    /// Computes the next retry instant for a failed send. Honors an explicit
    /// <paramref name="retryAfterSeconds"/> (Telegram 429) verbatim, else exponential
    /// backoff 2^attempt seconds capped at 15 minutes, plus deterministic jitter in
    /// [0, 25%] of the delay so thundering herds decorrelate.
    /// </summary>
    public static DateTimeOffset NextRetryAt(
        DateTimeOffset now,
        int attemptCount,
        int? retryAfterSeconds = null)
    {
        var baseSeconds = retryAfterSeconds is > 0
            ? retryAfterSeconds.Value
            : Math.Min(Math.Pow(2, Math.Min(attemptCount, 10)), 900);
        var jitter = (long)(baseSeconds * 0.25 * DeterministicJitter(now, attemptCount));
        return now.AddSeconds(baseSeconds + jitter);
    }

    /// <summary>Per-chat earliest allowed send instant given the last send time.</summary>
    public static DateTimeOffset EarliestPerChatSend(DateTimeOffset lastSentAtUtc) =>
        lastSentAtUtc + PerChatInterval;

    /// <summary>Whether a ledger row is due for dispatch.</summary>
    public static bool IsDue(DeliveryStatus status, DateTimeOffset? nextRetryAtUtc, DateTimeOffset now) =>
        status == DeliveryStatus.Pending
        || (status == DeliveryStatus.FailedRetryable
            && (nextRetryAtUtc is null || nextRetryAtUtc <= now));

    /// <summary>Deterministic [0,1) jitter from (instant, attempt) — no Random, test-stable.</summary>
    private static double DeterministicJitter(DateTimeOffset now, int attemptCount)
    {
        var ticks = now.UtcTicks ^ unchecked((long)((ulong)attemptCount * 0x9E3779B97F4A7C15UL));
        return (ticks & 0xFFFFFF) / (double)0x1000000;
    }
}
