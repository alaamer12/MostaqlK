using MostaqlK.Core.Shorthands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Pure delivery pacing policy (Ring 1): global 30 msg/s ceiling, 1 msg/s per chat,
/// Retry-After honored as integer seconds, bounded retry budget with capped exponential
/// backoff + deterministic jitter via <see cref="Jitter.Apply"/>. The scheduler consumes
/// outputs; hosts own the actual clock.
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

    private static readonly NonNegativeDouble JitterFraction = NonNegativeDouble.From(PlainDouble.From(0.125));

    /// <summary>
    /// Computes the next retry instant for a failed send. Honors an explicit
    /// <paramref name="retryAfterSeconds"/> (Telegram 429) clamped to
    /// <see cref="MaxHonoredRetryAfterSeconds"/>, else exponential backoff
    /// 2^attempt seconds capped at 15 minutes, plus deterministic upward jitter
    /// in [0, 25%] computed via shared <see cref="Jitter.Apply"/> so thundering herds decorrelate.
    /// </summary>
    public static UtcInstant NextRetryAt(
        UtcInstant now,
        NonNegativeInt attemptCount,
        PositiveInt? retryAfterSeconds = null)
    {
        var hinted = retryAfterSeconds is { } retry
            ? (double)Math.Min(retry.Value, MaxHonoredRetryAfterSeconds)
            : (double?)null;
        var backoff = Math.Min(Math.Pow(2, Math.Clamp(attemptCount.Value, 0, 10)), 900);
        var baseSeconds = hinted ?? backoff;

        // Seeded RNG keeps Ring-1 jitter deterministic for a given (instant, attempt)
        // while still reusing the single-origin Jitter.Apply helper.
        // Map symmetric [1 - 0.125, 1 + 0.125) around base * 1.125 → [base, base * 1.25).
        var seed = DeterministicSeed(now, attemptCount.Value);
        var rng = new Random(seed);
        var center = FiniteDouble.From(PlainDouble.From(baseSeconds * 1.125));
        var jittered = Jitter.Apply(center, JitterFraction, rng).Value;
        var delaySeconds = Math.Max(baseSeconds, jittered);
        return UtcInstant.From(now.Value.AddSeconds(delaySeconds));
    }

    /// <summary>Per-chat earliest allowed send instant given the last send time.</summary>
    public static UtcInstant EarliestPerChatSend(UtcInstant lastSentAtUtc) =>
        UtcInstant.From(lastSentAtUtc.Value + PerChatInterval);

    /// <summary>
    /// Whether a ledger row is due for dispatch. Pending rows carry the claim
    /// lease in <c>next_retry_at_utc</c>, so a future timestamp means "in flight"
    /// — not due until it expires.
    /// </summary>
    public static PlainBool IsDue(DeliveryStatus status, UtcInstant? nextRetryAtUtc, UtcInstant now) =>
        PlainBool.From(
            (status == DeliveryStatus.Pending || status == DeliveryStatus.FailedRetryable)
            && (nextRetryAtUtc is null || nextRetryAtUtc.Value.Value <= now.Value));

    private static int DeterministicSeed(UtcInstant now, int attemptCount)
    {
        var mixed = now.Value.UtcTicks ^ unchecked((long)((ulong)attemptCount * 0x9E3779B97F4A7C15UL));
        return unchecked((int)(mixed ^ (mixed >> 32)));
    }
}
