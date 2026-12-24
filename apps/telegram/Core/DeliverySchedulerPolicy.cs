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
    /// Claim lease: how long a claimed ledger row stays invisible to the next
    /// dispatch cycle. Must comfortably exceed one batch drain (batch × global
    /// interval + send latency); if the worker crashes mid-batch the lease
    /// expires and the rows re-queue — no separate in-flight status needed.
    /// </summary>
    public static readonly TimeSpan ClaimLease = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Ceiling for an honored Retry-After hint. Telegram's own hints are seconds-scale;
    /// a hostile or buggy value (up to int.MaxValue ≈ 68 years) must never park a row.
    /// </summary>
    public const int MaxHonoredRetryAfterSeconds = 3600;

    /// <summary>
    /// Computes the next retry instant for a failed send. Honors an explicit
    /// <paramref name="retryAfterSeconds"/> (Telegram 429) clamped to
    /// <see cref="MaxHonoredRetryAfterSeconds"/>, else exponential backoff
    /// 2^attempt seconds capped at 15 minutes, plus deterministic jitter in
    /// [0, 25%] of the delay so thundering herds decorrelate.
    /// </summary>
    public static DateTimeOffset NextRetryAt(
        DateTimeOffset now,
        int attemptCount,
        int? retryAfterSeconds = null)
    {
        var hinted = retryAfterSeconds is > 0
            ? (double)Math.Min(retryAfterSeconds.Value, MaxHonoredRetryAfterSeconds)
            : (double?)null;
        var backoff = Math.Min(Math.Pow(2, Math.Clamp(attemptCount, 0, 10)), 900);
        var baseSeconds = hinted ?? backoff;
        var jitter = (long)(baseSeconds * 0.25 * DeterministicJitter(now, attemptCount));
        return now.AddSeconds(baseSeconds + jitter);
    }

    /// <summary>Per-chat earliest allowed send instant given the last send time.</summary>
    public static DateTimeOffset EarliestPerChatSend(DateTimeOffset lastSentAtUtc) =>
        lastSentAtUtc + PerChatInterval;

    /// <summary>
    /// Whether a ledger row is due for dispatch. Pending rows carry the claim
    /// lease in <c>next_retry_at_utc</c>, so a future timestamp means "in flight"
    /// — not due until it expires.
    /// </summary>
    public static bool IsDue(DeliveryStatus status, DateTimeOffset? nextRetryAtUtc, DateTimeOffset now) =>
        (status == DeliveryStatus.Pending || status == DeliveryStatus.FailedRetryable)
        && (nextRetryAtUtc is null || nextRetryAtUtc <= now);

    /// <summary>Deterministic [0,1) jitter from (instant, attempt) — no Random, test-stable.</summary>
    private static double DeterministicJitter(DateTimeOffset now, int attemptCount)
    {
        var ticks = now.UtcTicks ^ unchecked((long)((ulong)attemptCount * 0x9E3779B97F4A7C15UL));
        return (ticks & 0xFFFFFF) / (double)0x1000000;
    }
}
