using System.Globalization;
using System.Net.Http.Headers;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Shorthands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http;

/// <summary>
/// Single-origin RFC 9110 <c>Retry-After</c> parser and capped exponential backoff helper.
/// Supports both delta-seconds and HTTP-date wire forms using an injected <see cref="TimeProvider"/>
/// and symmetric jitter via <see cref="Jitter"/>.
/// </summary>
public static class RetryAfterParser
{
    /// <summary>
    /// Attempts to parse a raw <c>Retry-After</c> header value (delta-seconds or HTTP-date),
    /// clamped to <paramref name="cap"/>.
    /// </summary>
    public static bool TryParseDelay(
        string? rawHeader,
        TimeSpan cap,
        out TimeSpan delay,
        TimeProvider? clock = null)
    {
        delay = default;
        string? trimmed = rawHeader?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        if (int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) && seconds > 0)
        {
            delay = TimeSpan.FromSeconds(Math.Min(seconds, cap.TotalSeconds));
            return true;
        }

        if (CanonicalTimestamp.TryParseUtc(trimmed, out DateTimeOffset date))
        {
            TimeSpan remaining = date - (clock ?? TimeProvider.System).GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                return false;
            }

            delay = remaining > cap ? cap : remaining;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Converts a parsed <see cref="RetryConditionHeaderValue"/> into a capped delay,
    /// returning <see langword="false"/> when absent or in the past.
    /// </summary>
    public static bool TryGetDelay(
        RetryConditionHeaderValue? header,
        TimeSpan cap,
        out TimeSpan delay,
        TimeProvider? clock = null)
    {
        delay = default;
        if (header is null)
        {
            return false;
        }

        if (header.Delta is { } delta && delta > TimeSpan.Zero)
        {
            delay = delta > cap ? cap : delta;
            return true;
        }

        if (header.Date is { } date)
        {
            TimeSpan remaining = date - (clock ?? TimeProvider.System).GetUtcNow();
            if (remaining > TimeSpan.Zero)
            {
                delay = remaining > cap ? cap : remaining;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Computes capped exponential backoff (<paramref name="baseDelay"/> × 2^<paramref name="attempt"/>)
    /// with optional symmetric jitter via <see cref="Jitter.Apply"/>.
    /// </summary>
    public static TimeSpan ComputeBackoff(
        NonNegativeInt attempt,
        TimeSpan baseDelay,
        TimeSpan cap,
        PlainDouble? jitterFraction = null,
        Random? rng = null)
    {
        double rawSeconds = Math.Min(cap.TotalSeconds, baseDelay.TotalSeconds * Math.Pow(2, attempt.Value));
        double frac = (jitterFraction ?? PlainDouble.From(0.0)).Value;
        double seconds = frac > 0.0
            ? Math.Clamp(
                Jitter.Apply(
                    FiniteDouble.From(PlainDouble.From(rawSeconds)),
                    NonNegativeDouble.From(PlainDouble.From(frac)),
                    rng).Value,
                0.0,
                cap.TotalSeconds)
            : rawSeconds;
        return TimeSpan.FromSeconds(seconds);
    }
}
