using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MostaqlK.Core.FlowControl;
using MostaqlK.Services.FlowControl;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Admin-authorized live flow-control telemetry endpoint (<c>GET /api/v1/flow/telemetry</c>,
/// ADR-0024 Q3). Emits <c>ETag</c> + <c>Cache-Control: no-store</c> and RFC 9457 errors.
/// </summary>
public static class FlowTelemetryApiModule
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Maps <c>GET /api/v1/flow/telemetry</c> onto the Administrator-authorized endpoint router.</summary>
    public static IEndpointRouteBuilder MapAdminFlowTelemetryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup(V1ApiRoutes.Prefix)
            .RequireAuthorization("Administrator")
            .MapGet(V1ApiRoutes.FlowTelemetry, HandleGetTelemetryAsync)
            .WithName("GetFlowTelemetry");
        return endpoints;
    }

    private static async Task<IResult> HandleGetTelemetryAsync(
        HttpContext http,
        FlowCoordinator coordinator,
        ILoggerFactory loggerFactory)
    {
        http.Response.Headers[V1ApiRoutes.Headers.CacheControl] = "no-store";
        http.Response.Headers[V1ApiRoutes.Headers.Vary] = "Cookie, Accept-Encoding";

        try
        {
            var snapshot = coordinator.GetTelemetrySnapshot();
            var dto = new
            {
                capturedAtUtc = snapshot.CapturedAtUtc.Value,
                hostPressure = new
                {
                    level = snapshot.HostPressure.Level.ToString(),
                    memoryUtilization = Math.Round(snapshot.HostPressure.MemoryUtilization.Value, 4),
                    diskFreeFraction = snapshot.HostPressure.DiskFreeFraction is { } df
                        ? Math.Round(df.Value, 4)
                        : (double?)null,
                },
                floatingCreditsInUse = snapshot.FloatingCreditsInUse.Value,
                floatingCreditsCapacity = snapshot.FloatingCreditsCapacity.Primitive.Value,
                tributaries = snapshot.Tributaries.Select(t => new
                {
                    tributaryKey = t.TributaryKey.Value,
                    activeInFlight = t.ActiveInFlight.Value,
                    concurrencyCeiling = t.ConcurrencyCeiling.Primitive.Value,
                    effectiveWorkRpm = Math.Round(t.EffectiveWorkRpm.Value, 1),
                    rttGradient = Math.Round(t.RttGradient.Value, 2),
                    stateReason = t.StateReason.ToString(),
                    nextReadyAtUtc = t.NextReadyAtUtc.Value,
                    backoffUntilUtc = t.BackoffUntilUtc?.Value,
                }).ToArray(),
                stages = snapshot.Stages.Select(s => new
                {
                    stage = s.Stage.ToString(),
                    queueDepth = s.QueueDepth.Value,
                    activeWorkers = s.ActiveWorkers.Value,
                    totalCompleted = s.TotalCompleted.Value,
                    totalDeferred = s.TotalDeferred.Value,
                }).ToArray(),
            };

            var bytes = JsonSerializer.SerializeToUtf8Bytes(dto, JsonOptions);
            var etag = $"\"{Convert.ToHexStringLower(SHA256.HashData(bytes)).Substring(0, 16)}\"";
            http.Response.Headers[V1ApiRoutes.Headers.ETag] = etag;

            if (string.Equals(http.Request.Headers[V1ApiRoutes.Headers.IfNoneMatch].FirstOrDefault(), etag, StringComparison.Ordinal))
            {
                return Results.StatusCode(StatusCodes.Status304NotModified);
            }

            return Results.Bytes(bytes, "application/json");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var logger = loggerFactory.CreateLogger("MostaqlK.Admin.Api.Platform.FlowTelemetryApiModule");
            await PlatformApiProblemMapper.WriteInternalAsync(http, ex, logger).ConfigureAwait(false);
            return Results.Empty;
        }
    }
}
