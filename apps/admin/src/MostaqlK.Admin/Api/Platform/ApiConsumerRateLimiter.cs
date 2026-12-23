using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Per-consumer fixed-window rate limiter (contract §10): partitions by authenticated
/// consumer id, falls back to client IP for unauthenticated ingress. On breach emits
/// API-010 with an integer <c>Retry-After</c> (seconds, never HTTP-date) plus
/// <c>RateLimit</c>/<c>RateLimit-Policy</c> headers.
/// </summary>
public sealed class ApiConsumerRateLimiter
{
    /// <summary>Fallback partition limit for requests without a resolved consumer.</summary>
    public const int DefaultUnauthenticatedPerMinute = 60;

    private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;

    public ApiConsumerRateLimiter(TimeProvider timeProvider) => _timeProvider = timeProvider;

    /// <summary>
    /// Attempts to consume one request slot for <paramref name="partitionKey"/> at
    /// <paramref name="limitPerMinute"/>. Returns the seconds until the window resets when
    /// the limit is exceeded; <see langword="null"/> on success.
    /// </summary>
    public int? TryAcquire(string partitionKey, int limitPerMinute)
    {
        var now = _timeProvider.GetUtcNow();
        var window = _windows.GetOrAdd(partitionKey, _ => new Window(now, 0));
        lock (window)
        {
            if (now - window.WindowStart >= TimeSpan.FromMinutes(1))
            {
                window.WindowStart = now;
                window.Count = 0;
            }

            if (window.Count >= limitPerMinute)
            {
                var retryAfter = (int)Math.Ceiling((window.WindowStart + TimeSpan.FromMinutes(1) - now).TotalSeconds);
                return Math.Max(1, retryAfter);
            }

            window.Count++;
            return null;
        }
    }

    /// <summary>Writes the 429 problem + rate-limit headers for a rejected request.</summary>
    public static async Task WriteLimitedAsync(HttpContext context, int retryAfterSeconds, int limitPerMinute)
    {
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers["Retry-After"] = retryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        context.Response.Headers[V1ApiRoutes.Headers.RateLimit] = $"limit={limitPerMinute}, remaining=0, reset={retryAfterSeconds}";
        context.Response.Headers[V1ApiRoutes.Headers.RateLimitPolicy] = $"{limitPerMinute};w=60";
        await PlatformApiProblemMapper.WriteAsync(context, RateLimitedProblem(retryAfterSeconds))
            .ConfigureAwait(false);
    }

    private static PlatformApiProblem RateLimitedProblem(int retryAfterSeconds) =>
        PlatformApiErrors.RateLimited(retryAfterSeconds);

    private sealed class Window(DateTimeOffset windowStart, int count)
    {
        public DateTimeOffset WindowStart = windowStart;
        public int Count = count;
    }
}
