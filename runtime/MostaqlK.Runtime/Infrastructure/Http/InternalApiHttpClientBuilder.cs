using System.Net;
using Meziantou.Framework.Http.Caching;
using Meziantou.Framework.Http.Caching.InMemory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace MostaqlK.Infrastructure.Http;

/// <summary>
/// Sole sealed seam over <c>Microsoft.Extensions.Http.Resilience</c> (Polly v8, <c>FLW-W08</c>)
/// and <c>Meziantou.Framework.Http.Caching</c> (<c>FLW-W09</c>).
/// Wired strictly to internal Platform API clients and outbound Push dispatch — strictly banned
/// from external scraping pipelines. Hedging is banned globally.
/// </summary>
public static class InternalApiHttpClientBuilder
{
    /// <summary>Default maximum total byte budget for in-memory RFC 9111 HTTP caching (16 MB).</summary>
    public const long DefaultMaxCacheSizeBytes = 16L * 1024 * 1024;

    /// <summary>Default maximum cached entry count for in-memory RFC 9111 HTTP caching.</summary>
    public const int DefaultMaxCacheEntries = 512;

    /// <summary>Default maximum individual cacheable response size (5 MB).</summary>
    public const long DefaultMaxResponseCacheBytes = 5L * 1024 * 1024;

    private static readonly TimeSpan DefaultAttemptTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DefaultTotalRequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DefaultBaseRetryDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DefaultPushAttemptTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan DefaultPushTotalRequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CircuitBreakSamplingDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CircuitBreakDuration = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Attaches a bounded RFC 9111 in-memory cache (<c>ETag</c>/<c>304 Not Modified</c> + request
    /// coalescing) and a Polly v8 retry/circuit-breaker/timeout pipeline (no hedging) driven by
    /// the DI-registered <see cref="TimeProvider"/>.
    /// </summary>
    public static IHttpClientBuilder AddMostaqlKInternalApiPipeline(
        this IHttpClientBuilder builder,
        long maxCacheSizeBytes = DefaultMaxCacheSizeBytes,
        int maxCacheEntries = DefaultMaxCacheEntries,
        long maxResponseCacheBytes = DefaultMaxResponseCacheBytes,
        TimeSpan? attemptTimeout = null,
        TimeSpan? totalRequestTimeout = null,
        int maxRetryAttempts = 3,
        TimeSpan? baseRetryDelay = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCacheSizeBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCacheEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxResponseCacheBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRetryAttempts);

        var cacheStore = new InMemoryHttpCacheStore(new HttpCacheStoreLimits
        {
            MaximumEntryCount = maxCacheEntries,
            MaximumTotalSize = maxCacheSizeBytes,
        });

        builder.AddHttpMessageHandler(sp =>
        {
            var timeProvider = sp.GetService<TimeProvider>() ?? TimeProvider.System;
            return new HttpCachingDelegateHandler(cacheStore, BuildCachingOptions(timeProvider, maxResponseCacheBytes));
        });

        builder.AddResilienceHandler("mostaqlk-internal-api", (pipelineBuilder, context) =>
        {
            var timeProvider = context.ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;
            ConfigureStandardPipeline(
                pipelineBuilder,
                timeProvider,
                attemptTimeout ?? DefaultAttemptTimeout,
                totalRequestTimeout ?? DefaultTotalRequestTimeout,
                maxRetryAttempts,
                baseRetryDelay ?? DefaultBaseRetryDelay);
        });

        return builder;
    }

    /// <summary>
    /// Attaches a Polly v8 retry/circuit-breaker/timeout pipeline (no caching, no hedging) driven
    /// by the DI-registered <see cref="TimeProvider"/> for outbound push-notification dispatch.
    /// </summary>
    public static IHttpClientBuilder AddMostaqlKPushDispatchPipeline(
        this IHttpClientBuilder builder,
        TimeSpan? attemptTimeout = null,
        TimeSpan? totalRequestTimeout = null,
        int maxRetryAttempts = 2,
        TimeSpan? baseRetryDelay = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRetryAttempts);

        builder.AddResilienceHandler("mostaqlk-push-dispatch", (pipelineBuilder, context) =>
        {
            var timeProvider = context.ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;
            ConfigureStandardPipeline(
                pipelineBuilder,
                timeProvider,
                attemptTimeout ?? DefaultPushAttemptTimeout,
                totalRequestTimeout ?? DefaultPushTotalRequestTimeout,
                maxRetryAttempts,
                baseRetryDelay ?? DefaultBaseRetryDelay);
        });

        return builder;
    }

    /// <summary>
    /// Creates a standalone bounded RFC 9111 caching <see cref="HttpMessageHandler"/> over
    /// <paramref name="inner"/> driven by <paramref name="timeProvider"/> for deterministic tests.
    /// </summary>
    public static HttpMessageHandler CreateCachedHandler(
        HttpMessageHandler inner,
        TimeProvider timeProvider,
        long maxCacheSizeBytes = DefaultMaxCacheSizeBytes,
        int maxCacheEntries = DefaultMaxCacheEntries,
        long maxResponseCacheBytes = DefaultMaxResponseCacheBytes)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCacheSizeBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCacheEntries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxResponseCacheBytes);

        var store = new InMemoryHttpCacheStore(new HttpCacheStoreLimits
        {
            MaximumEntryCount = maxCacheEntries,
            MaximumTotalSize = maxCacheSizeBytes,
        });

        return new HttpCachingDelegateHandler(inner, store, BuildCachingOptions(timeProvider, maxResponseCacheBytes));
    }

    private static HttpCachingOptions BuildCachingOptions(TimeProvider timeProvider, long maxResponseCacheBytes) =>
        new()
        {
            TimeProvider = timeProvider,
            MaximumResponseSize = maxResponseCacheBytes,
            IsSharedCache = false,
            CoalesceRequests = true,
        };

    private static void ConfigureStandardPipeline(
        ResiliencePipelineBuilder<HttpResponseMessage> pipelineBuilder,
        TimeProvider timeProvider,
        TimeSpan attemptTimeout,
        TimeSpan totalRequestTimeout,
        int maxRetryAttempts,
        TimeSpan baseRetryDelay)
    {
        pipelineBuilder.TimeProvider = timeProvider;

        pipelineBuilder.AddTimeout(new HttpTimeoutStrategyOptions
        {
            Timeout = totalRequestTimeout,
        });

        pipelineBuilder.AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = maxRetryAttempts,
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
            Delay = baseRetryDelay,
            ShouldRetryAfterHeader = true,
            ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                .Handle<HttpRequestException>()
                .Handle<TimeoutRejectedException>()
                .HandleResult(static response => response.StatusCode is
                    HttpStatusCode.RequestTimeout or
                    HttpStatusCode.TooManyRequests or
                    HttpStatusCode.InternalServerError or
                    HttpStatusCode.BadGateway or
                    HttpStatusCode.ServiceUnavailable or
                    HttpStatusCode.GatewayTimeout),
        });

        pipelineBuilder.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5,
            MinimumThroughput = 10,
            SamplingDuration = CircuitBreakSamplingDuration,
            BreakDuration = CircuitBreakDuration,
            ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                .Handle<HttpRequestException>()
                .Handle<TimeoutRejectedException>()
                .HandleResult(static response => (int)response.StatusCode >= 500
                    || response.StatusCode == HttpStatusCode.RequestTimeout),
        });

        pipelineBuilder.AddTimeout(new HttpTimeoutStrategyOptions
        {
            Timeout = attemptTimeout,
        });
    }
}
