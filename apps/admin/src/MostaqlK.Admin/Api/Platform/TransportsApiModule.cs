using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using MostaqlK.Admin.Security;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Admin operator diagnostics surface for the transport ladder
/// (<c>docs/architecture/plugin-architecture.md</c> §4): mounted under the
/// <c>Administrator</c> cookie policy — deliberately NOT the consumer
/// <c>ApiConsumer</c> scheme — so only signed-in administrators can observe or
/// reset per-source transport state.
///
/// <c>GET /api/v1/admin/transports</c> projects every registered
/// <see cref="ISourceDescriptor"/> to its declared <see cref="TransportTier"/>,
/// the persisted <c>source_transport_state</c> row (when one exists), and the
/// host's <see cref="ICffiHttpEngine"/> availability.
///
/// <c>POST /api/v1/admin/transports/{sourceId}:resetLadder</c> resets the
/// persisted hysteresis row to <c>requests</c>. It requires an
/// <c>Idempotency-Key</c> header whose SHA-256 request fingerprint is stored in
/// <c>api_idempotency_keys</c> (caller <c>admin-operator</c>) — replay returns
/// the stored response verbatim, key reuse with a different fingerprint is a
/// 409 — and accepts <c>{ "validateOnly": true }</c> for a zero-write preview.
/// Every real reset lands an <c>admin_audit_log</c> entry via
/// <see cref="IAdminAuditService"/>.
/// </summary>
public static class TransportsApiModule
{
    /// <summary>Idempotency caller namespace inside <c>api_idempotency_keys</c> — disjoint from consumer ids.</summary>
    private const string IdempotencyCallerId = "admin-operator";

    private const int MaxIdempotencyKeyLength = 255;

    /// <summary>Maps the transport diagnostics endpoints onto the admin-authenticated <c>/api/v1</c> group.</summary>
    public static IEndpointRouteBuilder MapAdminTransportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var admin = endpoints.MapGroup("/api/v1/admin")
            .RequireAuthorization("Administrator")
            // API-011 parity with the consumer surface (contract §5.8): mutating bodies are
            // tiny DTOs; declared oversize payloads are rejected before the handler runs.
            .AddEndpointFilter(async (context, next) =>
            {
                var request = context.HttpContext.Request;
                if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)
                    && request.ContentLength > V1ApiRoutes.MaxMutatingBodyBytes)
                {
                    return Problem(StatusCodes.Status413PayloadTooLarge,
                        "The request body exceeds the maximum allowed size.");
                }

                return await next(context);
            });

        admin.MapGet("/transports", HandleListAsync);
        admin.MapPost("/transports/{sourceId}:resetLadder", HandleResetAsync);
        return endpoints;
    }

    private static async Task<IResult> HandleListAsync(
        HttpContext http,
        SourceRegistry sources,
        ITransportLadderStateStore store,
        ICffiHttpEngine engine,
        CancellationToken cancellationToken)
    {
        http.Response.Headers["Cache-Control"] = "private, no-store";

        IReadOnlyList<TransportStateEntry> states;
        try
        {
            states = await store.ListAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            var logger = http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("MostaqlK.Admin.Api.Platform.TransportsApiModule");
            logger?.LogError(exception, "Transport state store failure on {Path}", http.Request.Path.Value);
            return Problem(StatusCodes.Status503ServiceUnavailable, "Transport state is temporarily unavailable.");
        }

        var bySource = new Dictionary<string, TransportStateEntry>(StringComparer.Ordinal);
        foreach (var entry in states)
        {
            bySource[entry.Source.ToString()] = entry;
        }

        var array = new JsonArray();
        foreach (var descriptor in sources.All)
        {
            array.Add(DescriptorJson(descriptor, bySource, engine));
        }

        // Sources with persisted state but no longer registered still surface — an orphaned
        // escalation row is operator-relevant (unknown source_id rows are inert per dumb-store law).
        foreach (var entry in states)
        {
            if (!sources.TryGet(entry.Source, out _).Value)
            {
                array.Add(StateOnlyJson(entry, engine));
            }
        }

        return Results.Json(new JsonObject { ["transports"] = array });
    }

    private static async Task<IResult> HandleResetAsync(
        string sourceId,
        HttpContext http,
        SourceRegistry sources,
        ITransportLadderStateStore store,
        ApiConsumerStore idempotency,
        IAdminAuditService audit,
        ICffiHttpEngine engine,
        CancellationToken cancellationToken)
    {
        http.Response.Headers["Cache-Control"] = "private, no-store";

        if (!SourceId.TryFrom(PlainString.From(sourceId), out var parsedSource))
        {
            return Problem(StatusCodes.Status400BadRequest, $"'{sourceId}' is not a valid source id.");
        }

        if (!sources.TryGet(parsedSource, out var descriptor).Value)
        {
            return Problem(StatusCodes.Status404NotFound, $"Source '{parsedSource}' is not registered.");
        }

        var key = http.Request.Headers["Idempotency-Key"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(key))
        {
            return Problem(StatusCodes.Status400BadRequest, "Idempotency-Key header is required.");
        }

        if (key.Length > MaxIdempotencyKeyLength)
        {
            return Problem(StatusCodes.Status400BadRequest, "Idempotency-Key may not exceed 255 characters.");
        }

        string body;
        try
        {
            http.Request.EnableBuffering();
            using var reader = new StreamReader(http.Request.Body, Encoding.UTF8, leaveOpen: true);
            body = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            http.Request.Body.Position = 0;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var logger = http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("MostaqlK.Admin.Api.Platform.TransportsApiModule");
            logger?.LogError(exception, "Transport reset body read failure on {Path}", http.Request.Path.Value);
            return Problem(StatusCodes.Status400BadRequest, "Request body could not be read.");
        }

        var validateOnly = false;
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                var node = JsonNode.Parse(body) as JsonObject;
                validateOnly = node?["validateOnly"] is JsonValue value
                    && value.TryGetValue<bool>(out var flag) && flag;
            }
            catch (System.Text.Json.JsonException)
            {
                return Problem(StatusCodes.Status400BadRequest, "Request body must be a JSON object.");
            }
        }

        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{http.Request.Method} {http.Request.Path}\n{body}")));
        var endpoint = $"{http.Request.Method} {http.Request.Path}";

        // Dry-run: preview the reset with zero writes and no idempotency claim.
        if (validateOnly)
        {
            return await PreviewResetAsync(parsedSource, descriptor, store, engine, cancellationToken)
                .ConfigureAwait(false);
        }

        IdempotencyRecord? record;
        try
        {
            record = await idempotency.GetIdempotencyRecordAsync(
                IdempotencyCallerId, endpoint, key, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            var logger = http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("MostaqlK.Admin.Api.Platform.TransportsApiModule");
            logger?.LogError(exception, "Idempotency store failure on {Path}", http.Request.Path.Value);
            return Problem(StatusCodes.Status503ServiceUnavailable, "Idempotency store is temporarily unavailable.");
        }

        if (record is not null)
        {
            if (!string.Equals(record.RequestSha256, fingerprint, StringComparison.Ordinal))
            {
                return Problem(StatusCodes.Status409Conflict, "Idempotency-Key was already used with a different request.");
            }

            if (string.Equals(record.Status, "in_progress", StringComparison.Ordinal))
            {
                return Problem(StatusCodes.Status409Conflict, "A request with this Idempotency-Key is still in flight.");
            }

            http.Response.StatusCode = record.StatusCode ?? StatusCodes.Status200OK;
            http.Response.Headers["Idempotent-Replay"] = "true";
            return record.ResponseBodyJson is null
                ? Results.StatusCode(http.Response.StatusCode)
                : Results.Content(record.ResponseBodyJson, "application/json");
        }

        bool claimed;
        try
        {
            claimed = await idempotency.TryClaimIdempotencyKeyAsync(
                IdempotencyCallerId, endpoint, key, fingerprint, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            var logger = http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("MostaqlK.Admin.Api.Platform.TransportsApiModule");
            logger?.LogError(exception, "Idempotency claim failure on {Path}", http.Request.Path.Value);
            return Problem(StatusCodes.Status503ServiceUnavailable, "Idempotency store is temporarily unavailable.");
        }

        if (!claimed)
        {
            return Problem(StatusCodes.Status409Conflict, "A request with this Idempotency-Key is still in flight.");
        }

        JsonObject response;
        int statusCode;
        try
        {
            var before = await ReadStateAsync(store, parsedSource, cancellationToken).ConfigureAwait(false);
            await store.ResetAsync(parsedSource, UtcInstant.Now(), cancellationToken).ConfigureAwait(false);
            await audit.RecordAsync(
                "transport.reset_ladder",
                parsedSource.ToString(),
                "success",
                payload: new { previousActiveTier = before?.ActiveTier.ToString().ToLowerInvariant(), sourceId = parsedSource.ToString() },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            response = new JsonObject
            {
                ["sourceId"] = parsedSource.ToString(),
                ["reset"] = true,
                ["activeTier"] = EffectiveTransportTier.Requests.ToWire().Value,
                ["previous"] = before is null ? null : StateJson(before),
            };
            statusCode = StatusCodes.Status200OK;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var logger = http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("MostaqlK.Admin.Api.Platform.TransportsApiModule");
            logger?.LogError(exception, "Transport ladder reset failure on {Path}", http.Request.Path.Value);
            await SafeReleaseAsync(idempotency, endpoint, key, cancellationToken).ConfigureAwait(false);
            await SafeAuditFailureAsync(audit, parsedSource, exception, cancellationToken).ConfigureAwait(false);
            return Problem(StatusCodes.Status503ServiceUnavailable, "Transport ladder state could not be reset.");
        }

        var bodyJson = response.ToJsonString();
        try
        {
            await idempotency.CompleteIdempotencyKeyAsync(
                IdempotencyCallerId, endpoint, key, statusCode, bodyJson, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            var logger = http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("MostaqlK.Admin.Api.Platform.TransportsApiModule");
            logger?.LogError(exception, "Idempotency completion failure on {Path}", http.Request.Path.Value);
        }

        http.Response.StatusCode = statusCode;
        return Results.Content(bodyJson, "application/json");
    }

    private static async Task<IResult> PreviewResetAsync(
        SourceId source,
        ISourceDescriptor descriptor,
        ITransportLadderStateStore store,
        ICffiHttpEngine engine,
        CancellationToken cancellationToken)
    {
        var current = await ReadStateAsync(store, source, cancellationToken).ConfigureAwait(false);
        var preview = new JsonObject
        {
            ["sourceId"] = source.ToString(),
            ["validateOnly"] = true,
            ["declaredTier"] = descriptor.Transport.Tier.ToWire().Value,
            ["cffiAvailable"] = engine.IsAvailable.Value,
            ["current"] = current is null ? null : StateJson(current),
            ["reset"] = new JsonObject
            {
                ["activeTier"] = EffectiveTransportTier.Requests.ToWire().Value,
                ["consecutiveBlocks"] = 0,
                ["escalationCount"] = 0,
                ["nextProbeAtUtc"] = null,
                ["lastSignalKind"] = null,
            },
        };
        return Results.Json(preview);
    }

    private static async Task<TransportStateEntry?> ReadStateAsync(
        ITransportLadderStateStore store, SourceId source, CancellationToken cancellationToken)
    {
        var states = await store.ListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var entry in states)
        {
            if (entry.Source == source)
            {
                return entry;
            }
        }

        return null;
    }

    private static async Task SafeReleaseAsync(
        ApiConsumerStore idempotency, string endpoint, string key, CancellationToken cancellationToken)
    {
        try
        {
            await idempotency.ReleaseIdempotencyKeyAsync(IdempotencyCallerId, endpoint, key, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            // Best-effort: the key expires on its own; the caller already got the failure problem.
        }
    }

    private static async Task SafeAuditFailureAsync(
        IAdminAuditService audit, SourceId source, Exception exception, CancellationToken cancellationToken)
    {
        try
        {
            await audit.RecordAsync(
                "transport.reset_ladder",
                source.ToString(),
                "failure",
                errorCode: "transport.reset_failed",
                payload: new { sourceId = source.ToString(), error = exception.GetType().Name },
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Audit failure must not mask the original store failure already returned to the caller.
        }
    }

    private static JsonObject DescriptorJson(
        ISourceDescriptor descriptor,
        IReadOnlyDictionary<string, TransportStateEntry> bySource,
        ICffiHttpEngine engine)
    {
        var node = new JsonObject
        {
            ["sourceId"] = descriptor.Id.ToString(),
            ["registered"] = true,
            ["declaredTier"] = descriptor.Transport.Tier.ToWire().Value,
            ["cffiAvailable"] = engine.IsAvailable.Value,
        };

        if (descriptor.Transport.PreferredImpersonation is { } profile)
        {
            node["preferredImpersonation"] = profile.AsPlain().Value;
        }

        if (descriptor.Transport.CustomPluginKey is { } pluginKey)
        {
            node["customPluginKey"] = pluginKey.ToString();
        }

        if (bySource.TryGetValue(descriptor.Id.ToString(), out var state))
        {
            node["state"] = StateJson(state);
        }

        return node;
    }

    private static JsonObject StateOnlyJson(TransportStateEntry entry, ICffiHttpEngine engine) => new()
    {
        ["sourceId"] = entry.Source.ToString(),
        ["registered"] = false,
        ["declaredTier"] = null,
        ["cffiAvailable"] = engine.IsAvailable.Value,
        ["state"] = StateJson(entry),
    };

    private static JsonObject StateJson(TransportStateEntry entry) => new()
    {
        ["activeTier"] = entry.ActiveTier.ToWire().Value,
        ["consecutiveBlocks"] = entry.ConsecutiveBlocks.Value,
        ["escalationCount"] = entry.EscalationCount.Value,
        ["escalatedAtUtc"] = entry.EscalatedAtUtc?.ToString(),
        ["nextProbeAtUtc"] = entry.NextProbeAtUtc?.ToString(),
        ["lastSignalKind"] = entry.LastSignalKind?.ToWire().Value,
        ["updatedAtUtc"] = entry.UpdatedAtUtc.ToString(),
    };

    private static IResult Problem(int statusCode, string detail) =>
        Results.Problem(statusCode: statusCode, title: "Transport request failed", detail: detail);
}
