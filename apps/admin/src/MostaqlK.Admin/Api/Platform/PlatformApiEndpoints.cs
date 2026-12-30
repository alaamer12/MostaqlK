using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Admin.FeatureFlags;
using MostaqlK.Core.FeatureFlags;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Mounts the Platform API v1 surface exactly once: a single
/// <see cref="V1ApiRoutes.Prefix"/> group carrying the <c>ApiConsumer</c> auth scheme, the
/// <c>platform.api_v1</c> feature-flag chokepoint (404 when OFF), per-consumer rate limiting,
/// RFC 9457 problem mapping, correlation headers, and cache discipline. Resource areas plug in
/// through <see cref="IPlatformApiModule"/> — zero route edits here when a module is added.
/// </summary>
public static class PlatformApiEndpoints
{
    /// <summary>Maps every registered <see cref="IPlatformApiModule"/> under <c>/api/v1</c>.</summary>
    public static IEndpointRouteBuilder MapPlatformApiV1(this IEndpointRouteBuilder endpoints)
    {
        var modules = endpoints.ServiceProvider.GetServices<IPlatformApiModule>();
        var group = endpoints.MapGroup(V1ApiRoutes.Prefix)
            .RequireAuthorization(ApiConsumerPrincipal.AuthenticationType)
            .AddEndpointFilter(PlatformApiRequestFilter.InvokeAsync)
            .AddEndpointFilter(PlatformApiRateLimitFilter.InvokeAsync);

        foreach (var module in modules)
        {
            module.MapEndpoints(group);
        }

        return endpoints;
    }
}

/// <summary>
/// Shared per-request pipeline for every v1 endpoint: feature-flag chokepoint, request-id
/// correlation, consumer resolution, and cache headers. Runs after authentication.
/// </summary>
public static class PlatformApiRequestFilter
{
    public static async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var http = context.HttpContext;

        // Correlation: honor an inbound X-Request-Id, else mint one.
        var requestId = http.Request.Headers[V1ApiRoutes.Headers.RequestId].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(requestId))
        {
            requestId = Guid.NewGuid().ToString("N");
        }

        http.Response.Headers[V1ApiRoutes.Headers.RequestId] = requestId;
        http.Response.Headers["Vary"] = "Authorization, X-Api-Key, Accept-Language";
        http.Response.Headers["Cache-Control"] = "private, no-store";

        // HPP guard: single-valued query parameters must not appear more than once.
        foreach (var singleKey in new[] { V1ApiRoutes.Query.MaxPageSize, V1ApiRoutes.Query.PageToken, V1ApiRoutes.Query.Filter })
        {
            if (http.Request.Query.TryGetValue(singleKey, out var paramValues) && paramValues.Count > 1)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.DuplicateQueryParameter(singleKey));
                return Results.Empty;
            }
        }

        // NFC ingress guard (contract §5.3/H1): free-text query inputs must be NFC-normalized.
        foreach (var key in new[] { V1ApiRoutes.Query.Filter, V1ApiRoutes.Query.FieldMask, V1ApiRoutes.Query.PageToken })
        {
            if (http.Request.Query.TryGetValue(key, out var values)
                && values.Any(v => !string.IsNullOrEmpty(v)
                    && !v.IsNormalized(System.Text.NormalizationForm.FormC)))
            {
                await PlatformApiProblemMapper.WriteAsync(http, NonNfcProblem(key));
                return Results.Empty;
            }
        }

        // The ops.platform_api.v1 kill-switch is enforced by middleware BEFORE authentication
        // (Program.cs) so a disabled surface returns the byte-identical unknown-route 404 for
        // every caller. This filter keeps correlation, the NFC ingress guard, and the API-011
        // body cap.

        // API-011 body cap (contract §5.8): mutating bodies are small DTOs — reject declared
        // oversize payloads before any handler work. Undeclared/chunked lengths still fall
        // under the Kestrel request-size limit.
        if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method)
            && http.Request.ContentLength > V1ApiRoutes.MaxMutatingBodyBytes)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.PayloadTooLarge());
            return Results.Empty;
        }

        return await next(context).ConfigureAwait(false);
    }

    private static PlatformApiProblem NonNfcProblem(string field) => PlatformApiErrors.NonNfcString(field);
}

/// <summary>
/// Per-consumer rate limiting: partitions on the authenticated consumer id (falling back to
/// client IP for keyless ingress that somehow reached an endpoint), honors the consumer's
/// provisioned <c>rate_limit_rpm</c>, and emits API-010 + integer Retry-After on breach.
/// </summary>
public static class PlatformApiRateLimitFilter
{
    public static async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var limiter = http.RequestServices.GetRequiredService<ApiConsumerRateLimiter>();

        var partition = http.Items[ApiConsumerContext.ItemsKey] is ApiConsumerContext consumer
            ? $"consumer:{consumer.ConsumerId}"
            : $"ip:{http.Connection.RemoteIpAddress}";

        var limit = http.Items[ApiConsumerContext.ItemsKey] is ApiConsumerContext c
            ? c.RateLimitPerMinute.Value
            : ApiConsumerRateLimiter.DefaultUnauthenticatedPerMinute;

        var retryAfter = limiter.TryAcquire(partition, limit);
        if (retryAfter is not null)
        {
            await ApiConsumerRateLimiter.WriteLimitedAsync(http, retryAfter.Value, limit)
                .ConfigureAwait(false);
            return Results.Empty;
        }

        return await next(context).ConfigureAwait(false);
    }
}
