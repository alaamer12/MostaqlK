using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MostaqlK.Admin.Persistence;
using MostaqlK.Admin.Security;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// /ff delivery + operator surface. Consumer side: <c>GET /flags/evaluate</c>
/// evaluates server-side for the authenticated consumer's context and returns
/// only deliverable flags (zero-delivery-leak: draft/off/retired release and
/// experiment flags are omitted) with strong ETag/304 semantics. Operator side
/// (<c>MapAdminEndpoints</c>, Administrator policy): full registry listing,
/// ETag-guarded PATCH with idempotency + validateOnly blast-radius preview, and
/// scoped kill-switch <c>:override</c>/<c>:clearOverride</c> verbs that publish
/// on <see cref="IAuthorityBus"/> immediately.
/// </summary>
public sealed class FlagsApiModule(
    SqliteFeatureFlagRepository flags,
    ApiConsumerStore consumers,
    IAuthorityBus authorityBus,
    IAdminAuditService audit,
    TimeProvider clock) : IPlatformApiModule
{
    private const string CallerId = "admin";

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapGet(V1ApiRoutes.FlagsEvaluate, EvaluateAsync).WithName("EvaluateFlags");
    }

    /// <summary>
    /// Maps the Administrator-policy routes onto the <c>/api/v1/admin</c> group.
    /// Called once from <c>Program.cs</c> — consumer auth never reaches these.
    /// </summary>
#pragma warning disable S2325 // Maps instance handlers (ListFlagsAsync/PatchFlagAsync/...); cannot be static.
    public void MapAdminEndpoints(RouteGroupBuilder group)
#pragma warning restore S2325
    {
        group.MapGet(V1ApiRoutes.AdminFlags, ListFlagsAsync).WithName("AdminListFlags");
        group.MapPatch(V1ApiRoutes.AdminFlagByKey, PatchFlagAsync).WithName("AdminPatchFlag");
        group.MapPost(V1ApiRoutes.AdminFlagOverride, OverrideFlagAsync).WithName("AdminOverrideFlag");
        group.MapPost(V1ApiRoutes.AdminFlagClearOverride, ClearOverrideFlagAsync).WithName("AdminClearFlagOverride");
    }

    // ---------- GET /api/v1/flags/evaluate (ApiConsumer, flags:read) ----------

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure mapped to sanitized problem")]
    private async Task<IResult> EvaluateAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.FlagsRead))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        if (http.Items[ApiConsumerContext.ItemsKey] is not ApiConsumerContext consumer)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.Unauthenticated());
            return Results.Empty;
        }

        if (!TryReadContext(http, consumer, out var context, out var problem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, problem!);
            return Results.Empty;
        }

        var snapshot = await flags.GetConsumerSnapshotAsync(context, cancellationToken).ConfigureAwait(false);
        if (!snapshot.IsOk.Value)
        {
            var logger = http.RequestServices.GetService<ILogger<FlagsApiModule>>();
            logger?.LogError("Flag evaluation store failure: {Error}", snapshot.Error.InternalMessage.Value);
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }

        var current = snapshot.Value;
        var etag = current.ETag?.Value ?? string.Empty;
        var ifNoneMatch = http.Request.Headers[V1ApiRoutes.Headers.IfNoneMatch].FirstOrDefault();
        if (!string.IsNullOrEmpty(ifNoneMatch)
            && string.Equals(ifNoneMatch.Trim(), etag, StringComparison.Ordinal))
        {
            http.Response.Headers[V1ApiRoutes.Headers.ETag] = etag;
            http.Response.Headers[V1ApiRoutes.Headers.CacheControl] = "private, max-age=60, must-revalidate";
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        var flagsJson = new JsonObject();
        foreach (var pair in current.Flags.OrderBy(p => p.Key.ToString(), StringComparer.Ordinal))
        {
            flagsJson[pair.Key.ToString()] = pair.Value.Value;
        }

        var payload = new JsonObject
        {
            ["flags"] = flagsJson,
            ["ttlSeconds"] = current.TtlSeconds?.Value ?? SqliteFeatureFlagRepository.SnapshotTtlSeconds,
            ["evaluatedAtUtc"] = current.FetchedAtUtc.ToString(),
        };

        http.Response.Headers[V1ApiRoutes.Headers.ETag] = etag;
        http.Response.Headers[V1ApiRoutes.Headers.CacheControl] = "private, max-age=60, must-revalidate";
        return PlatformApiModuleSupport.Json(payload);
    }

    /// <summary>
    /// Builds the evaluation context. Client-supplied <c>surface</c>/<c>channel</c>/
    /// <c>version</c> query values are targeting inputs only — never authorization;
    /// authentication already happened at the group filter.
    /// </summary>
    private static bool TryReadContext(
        HttpContext http,
        ApiConsumerContext consumer,
        out FlagEvaluationContext context,
        out PlatformApiProblem? problem)
    {
        context = default!;
        problem = null;

        var surface = FeatureSurface.PlatformApi;
        var surfaceRaw = PlatformApiModuleSupport.SingleQuery(http, "surface");
        if (surfaceRaw is not null)
        {
            if (!EnumPrimitives.TryParse(PlainString.From(surfaceRaw), out FeatureSurface parsedSurface)
                || !Enum.IsDefined(parsedSurface))
            {
                problem = PlatformApiErrors.BadRequest("API-004", "Invalid surface",
                    "The surface parameter is not a recognized app surface.");
                return false;
            }

            surface = parsedSurface;
        }

        var channel = ChannelIdentity.IsCanary ? ReleaseChannel.Canary : ReleaseChannel.Stable;
        var channelRaw = PlatformApiModuleSupport.SingleQuery(http, "channel");
        if (channelRaw is not null)
        {
            if (!ReleaseChannelExtensions.TryParse(PlainString.From(channelRaw), out var parsedChannel))
            {
                problem = PlatformApiErrors.BadRequest("API-004", "Invalid channel",
                    "The channel parameter must be 'stable' or 'canary'.");
                return false;
            }

            channel = parsedChannel;
        }

        var sourceRaw = PlatformApiModuleSupport.SingleQuery(http, "source");
        SourceId? source = null;
        if (sourceRaw is not null)
        {
            if (!SourceId.TryFrom(PlainString.From(sourceRaw), out var parsedSource))
            {
                problem = PlatformApiErrors.BadRequest("API-004", "Invalid source",
                    "The source parameter is not a recognized source id.");
                return false;
            }

            source = parsedSource;
        }

        IReadOnlySet<CapabilityId>? capabilities = null;
        var capabilityRaw = PlatformApiModuleSupport.SingleQuery(http, "capability");
        if (!string.IsNullOrWhiteSpace(capabilityRaw))
        {
            var parsedCaps = new HashSet<CapabilityId>();
            foreach (var part in capabilityRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!CapabilityId.TryFrom(PlainString.From(part), out var parsedCap))
                {
                    problem = PlatformApiErrors.BadRequest("API-004", "Invalid capability",
                        $"The capability '{part}' is not a valid capability id.");
                    return false;
                }

                parsedCaps.Add(parsedCap);
            }

            capabilities = parsedCaps;
        }

        var version = PlatformApiModuleSupport.SingleQuery(http, "version");
        var subject = BucketSubjectKey.TryFrom(PlainString.From(consumer.ConsumerId.ToString()), out var bucket)
            ? bucket
            : (BucketSubjectKey?)null;

        context = new FlagEvaluationContext(
            surface,
            channel,
            EnvironmentContext.Mode,
            Source: source,
            AppVersion: version is null ? null : PlainString.From(version),
            Subject: subject,
            SupportedCapabilities: capabilities);
        return true;
    }

    // ---------- GET /api/v1/admin/flags (Administrator) ----------

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure mapped to sanitized problem")]
    private async Task<IResult> ListFlagsAsync(HttpContext http, CancellationToken cancellationToken)
    {
        SqliteFeatureFlagRepository.AdminFlagStore store;
        try
        {
            store = await flags.LoadAdminStoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var logger = http.RequestServices.GetService<ILogger<FlagsApiModule>>();
            logger?.LogError(exception, "Flag store failure on admin list");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }

        var etag = SqliteFeatureFlagRepository.AdminEtag(store);
        var ifNoneMatch = http.Request.Headers[V1ApiRoutes.Headers.IfNoneMatch].FirstOrDefault();
        if (!string.IsNullOrEmpty(ifNoneMatch)
            && string.Equals(ifNoneMatch.Trim(), $"\"{etag}\"", StringComparison.Ordinal))
        {
            http.Response.Headers[V1ApiRoutes.Headers.ETag] = $"\"{etag}\"";
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        var now = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var flagsJson = new JsonArray();
        foreach (var row in store.DefinitionRows.OrderBy(r => r.FlagKey.ToString(), StringComparer.Ordinal))
        {
            var key = row.FlagKey.ToString();
            var rules = store.RuleRows.Where(r => r.FlagKey == row.FlagKey)
                .Select(RuleJson).ToArray();
            var overrides = store.Overrides.Where(o => o.FlagKey == row.FlagKey)
                .Select(OverrideJson).ToArray();
            var overdue = DateOnly.TryParse(row.ReviewByUtc, CultureInfo.InvariantCulture, DateTimeStyles.None, out var reviewBy) && reviewBy < now;
            flagsJson.Add(new JsonObject
            {
                ["flagKey"] = key,
                ["type"] = row.Type,
                ["mode"] = row.Mode,
                ["status"] = row.Status,
                ["parentKey"] = row.ParentKey?.ToString(),
                ["owner"] = row.Owner,
                ["safeDefault"] = row.SafeDefault,
                ["reviewByUtc"] = row.ReviewByUtc,
                ["cleanupTicket"] = row.CleanupTicket,
                ["description"] = row.Description,
                ["rowVersion"] = row.RowVersion,
                ["updatedAtUtc"] = row.UpdatedAtUtc,
                ["overdueReview"] = overdue,
                ["rules"] = new JsonArray([.. rules.Select(r => (JsonNode?)r)]),
                ["overrides"] = new JsonArray([.. overrides.Select(o => (JsonNode?)o)]),
            });
        }

        var payload = new JsonObject
        {
            ["flags"] = flagsJson,
            ["warnings"] = new JsonArray(
                store.DefinitionRows
                    .Where(r => DateOnly.TryParse(r.ReviewByUtc, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d < now)
                    .Select(r => (JsonNode?)JsonValue.Create($"review_by overdue: {r.FlagKey}"))
                    .ToArray()),
        };

        http.Response.Headers[V1ApiRoutes.Headers.ETag] = $"\"{etag}\"";
        return PlatformApiModuleSupport.Json(payload);
    }

    private static JsonObject RuleJson(SqliteFeatureFlagRepository.RuleRow rule) => new()
    {
        ["ruleId"] = rule.RuleId,
        ["priority"] = rule.Priority,
        ["enabled"] = rule.Enabled,
        ["surface"] = rule.Surface,
        ["channel"] = rule.Channel,
        ["environment"] = rule.Environment,
        ["sourceId"] = rule.SourceId,
        ["minAppVersion"] = rule.MinAppVersion,
        ["rolloutPermille"] = rule.RolloutPermille,
        ["capabilities"] = new JsonArray([.. rule.Capabilities.Select(c => (JsonNode?)JsonValue.Create(c))]),
    };

    private static JsonObject OverrideJson(SqliteFeatureFlagRepository.OverrideRow over) => new()
    {
        ["overrideId"] = over.OverrideId,
        ["surface"] = over.Surface,
        ["channel"] = over.Channel,
        ["environment"] = over.Environment,
        ["sourceId"] = over.SourceId,
        ["enabled"] = over.Enabled,
        ["reason"] = over.Reason,
        ["actorId"] = over.ActorId,
        ["expiresAtUtc"] = over.ExpiresAtUtc,
        ["updatedAtUtc"] = over.UpdatedAtUtc,
    };

    // ---------- PATCH /api/v1/admin/flags/{flagKey} (Administrator) ----------

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "precondition/idempotency/store failures mapped to problems")]
    private async Task<IResult> PatchFlagAsync(
        string flagKey,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!FeatureFlagKey.TryFrom(PlainString.From(flagKey), out var key))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.InvalidResourceId("Malformed flag key."));
            return Results.Empty;
        }

        // Idempotency-Key + SHA-256 checked BEFORE If-Match so concurrent retries with the
        // same key replay/409 instead of returning 412 after the winner advances row_version.
        var rawBody = await ReadBodyAsync(http, cancellationToken).ConfigureAwait(false);
        if (rawBody is null)
        {
            return Results.Empty;
        }

        var endpoint = $"PATCH {http.Request.Path.Value}";
        var idempotencyKey = http.Request.Headers["Idempotency-Key"].FirstOrDefault();
        string? claimedKey = null;
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var fingerprint = Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawBody)))
                .ToLowerInvariant();
            var existing = await consumers.GetIdempotencyRecordAsync(CallerId, endpoint, idempotencyKey, cancellationToken)
                .ConfigureAwait(false);
            if (existing is not null)
            {
                if (!string.Equals(existing.RequestSha256, fingerprint, StringComparison.Ordinal))
                {
                    await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.IdempotencyConflict());
                    return Results.Empty;
                }

                if (string.Equals(existing.Status, "completed", StringComparison.Ordinal))
                {
                    http.Response.Headers["Idempotent-Replay"] = "true";
                    return Results.Content(existing.ResponseBodyJson ?? "{}", "application/json");
                }

                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.IdempotencyConflict(
                    "A request with this Idempotency-Key is already in flight."));
                return Results.Empty;
            }

            var claimed = await consumers.TryClaimIdempotencyKeyAsync(
                CallerId, endpoint, idempotencyKey, fingerprint, cancellationToken).ConfigureAwait(false);
            if (!claimed)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.IdempotencyConflict());
                return Results.Empty;
            }

            claimedKey = idempotencyKey;
        }

        // ETag/If-Match optimistic concurrency → 412 (never 409). Release claim on mismatch.
        var store = await SafeLoadStoreAsync(http, cancellationToken);
        if (store is null)
        {
            if (claimedKey is not null)
            {
                await consumers.ReleaseIdempotencyKeyAsync(CallerId, endpoint, claimedKey, cancellationToken).ConfigureAwait(false);
            }

            return Results.Empty;
        }

        var currentEtag = $"\"{SqliteFeatureFlagRepository.AdminEtag(store)}\"";
        var ifMatch = http.Request.Headers["If-Match"].FirstOrDefault();
        if (string.IsNullOrEmpty(ifMatch) || !string.Equals(ifMatch.Trim(), currentEtag, StringComparison.Ordinal))
        {
            if (claimedKey is not null)
            {
                await consumers.ReleaseIdempotencyKeyAsync(CallerId, endpoint, claimedKey, cancellationToken).ConfigureAwait(false);
            }

            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.PreconditionFailed(
                "If-Match does not match the current flag registry ETag."));
            return Results.Empty;
        }

        // Body: presence-aware patch fields (4-state semantics) + validateOnly.
        if (!TryParsePatchBody(rawBody, out var patch, out var problem))
        {
            await ReleaseClaimAsync(claimedKey, endpoint, cancellationToken);
            await PlatformApiProblemMapper.WriteAsync(http, problem!);
            return Results.Empty;
        }

        // validateOnly: blast-radius preview, zero writes, never poisons dedup.
        if (patch.ValidateOnly)
        {
            var preview = BuildBlastRadius(store, key);
            var previewJson = preview.ToJsonString();
            await audit.RecordAsync("flags.patch.validateOnly", key.ToString(), "preview", payload: previewJson,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (claimedKey is not null)
            {
                await consumers.ReleaseIdempotencyKeyAsync(CallerId, endpoint, claimedKey, cancellationToken)
                    .ConfigureAwait(false);
            }

            http.Response.Headers["X-Validate-Only"] = "true";
            return PlatformApiModuleSupport.Json(preview);
        }

        if (!store.Definitions.ContainsKey(key))
        {
            await ReleaseClaimAsync(claimedKey, endpoint, cancellationToken);
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.NotFound("Flag key is not registered."));
            return Results.Empty;
        }

        var result = await flags.UpdateDefinitionAsync(
            key,
            patch.Status,
            patch.SafeDefault,
            patch.ReviewBy,
            patch.CleanupTicket,
            patch.Description,
            ActorId(http),
            cancellationToken,
            hasCleanupTicket: patch.HasCleanupTicket,
            hasParentKey: patch.HasParentKey,
            parentKey: patch.ParentKey).ConfigureAwait(false);

        switch (result)
        {
            case SqliteFeatureFlagRepository.FlagPatchResult.NotFound:
                await ReleaseClaimAsync(claimedKey, endpoint, cancellationToken);
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.NotFound("Flag key is not registered."));
                return Results.Empty;
            case SqliteFeatureFlagRepository.FlagPatchResult.PreconditionFailed:
                await ReleaseClaimAsync(claimedKey, endpoint, cancellationToken);
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.PreconditionFailed(
                    "The flag row changed concurrently; re-read and retry."));
                return Results.Empty;
        }

        var responseBody = new JsonObject
        {
            ["flagKey"] = key.ToString(),
            ["patched"] = true,
            ["patchedAtUtc"] = CanonicalTimestamp.NowUtcIso(clock),
        };
        var bodyJson = responseBody.ToJsonString();
        if (claimedKey is not null)
        {
            await consumers.CompleteIdempotencyKeyAsync(CallerId, endpoint, claimedKey, 200, bodyJson, cancellationToken)
                .ConfigureAwait(false);
        }

        await audit.RecordAsync("flags.patch", key.ToString(), "success",
            payload: new { patch.Status, patch.SafeDefault, patch.ReviewBy },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return PlatformApiModuleSupport.Json(responseBody);
    }

    private async Task<SqliteFeatureFlagRepository.AdminFlagStore?> SafeLoadStoreAsync(
        HttpContext http, CancellationToken cancellationToken)
    {
        try
        {
            return await flags.LoadAdminStoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var logger = http.RequestServices.GetService<ILogger<FlagsApiModule>>();
            logger?.LogError(exception, "Flag store failure on admin patch");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return null;
        }
    }

    private async Task ReleaseClaimAsync(string? claimedKey, string endpoint, CancellationToken cancellationToken)
    {
        if (claimedKey is not null)
        {
            await consumers.ReleaseIdempotencyKeyAsync(CallerId, endpoint, claimedKey, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static async Task<string?> ReadBodyAsync(HttpContext http, CancellationToken cancellationToken)
    {
        var read = await BoundedBodyReader.ReadAsync(http, cancellationToken).ConfigureAwait(false);
        return read.Ok ? read.Text : null; // null → 413 already written
    }

    private sealed record PatchBody(
        string? Status,
        bool? SafeDefault,
        string? ReviewBy,
        string? CleanupTicket,
        bool HasCleanupTicket,
        string? ParentKey,
        bool HasParentKey,
        string? Description,
        bool ValidateOnly);

    private static readonly HashSet<string> PatchFields = new(StringComparer.Ordinal)
    {
        "status", "safeDefault", "reviewBy", "cleanupTicket", "parentKey", "description", "validateOnly",
    };

    private static bool TryReadOptionalString(
        JsonObject obj,
        string field,
        out bool present,
        out string? value,
        out PlatformApiProblem? problem)
    {
        present = obj.ContainsKey(field);
        value = null;
        problem = null;
        if (!present || obj[field] is null)
        {
            return true;
        }

        if (obj[field] is not JsonValue jv || !jv.TryGetValue<string>(out var parsed))
        {
            problem = PlatformApiErrors.BadRequest("API-004", $"Invalid {field}", $"{field} must be a string or null.");
            return false;
        }

        value = parsed;
        return true;
    }

    /// <summary>
    /// Parses the PATCH body with presence-aware semantics and rejects unknown
    /// members (BOPLA unmapped-member 400). JSON <c>null</c> on nullable fields
    /// (<c>cleanupTicket</c>, <c>parentKey</c>) maps to SQL <c>NULL</c>.
    /// </summary>
    private static bool TryParsePatchBody(string raw, out PatchBody patch, out PlatformApiProblem? problem)
    {
        patch = new PatchBody(null, null, null, null, false, null, false, null, false);
        problem = null;
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(raw);
        }
        catch (System.Text.Json.JsonException)
        {
            problem = PlatformApiErrors.BadRequest("API-004", "Invalid body", "The request body is not valid JSON.");
            return false;
        }

        if (node is not JsonObject obj)
        {
            problem = PlatformApiErrors.BadRequest("API-004", "Invalid body", "The request body must be a JSON object.");
            return false;
        }

        var unknown = obj.FirstOrDefault(p => !PatchFields.Contains(p.Key));
        if (unknown.Key is not null)
        {
            problem = PlatformApiErrors.BadRequest("API-004", "Unknown field",
                $"Field '{unknown.Key}' is not patchable.");
            return false;
        }

        string? status = null;
        if (obj.ContainsKey("status"))
        {
            if (obj["status"] is not JsonValue statusValue
                || !statusValue.TryGetValue<string>(out var rawStatus)
                || !FlagStatusExtensions.TryParse(PlainString.From(rawStatus), out var parsedStatus))
            {
                problem = PlatformApiErrors.BadRequest("API-004", "Invalid status",
                    "status must be one of draft|rolling_out|on|off|retired.");
                return false;
            }

            status = parsedStatus.ToWire().Value;
        }

        bool? safeDefault = null;
        if (obj.ContainsKey("safeDefault"))
        {
            if (obj["safeDefault"] is not JsonValue v || !v.TryGetValue<bool>(out var b))
            {
                problem = PlatformApiErrors.BadRequest("API-004", "Invalid safeDefault", "safeDefault must be a boolean.");
                return false;
            }

            safeDefault = b;
        }

        if (!TryReadOptionalString(obj, "reviewBy", out _, out var reviewBy, out problem)
            || !TryReadOptionalString(obj, "cleanupTicket", out var hasCleanup, out var cleanupTicket, out problem)
            || !TryReadOptionalString(obj, "parentKey", out var hasParent, out var parentKey, out problem)
            || !TryReadOptionalString(obj, "description", out _, out var description, out problem))
        {
            return false;
        }

        if (hasParent && parentKey is not null && !FeatureFlagKey.TryFrom(PlainString.From(parentKey), out _))
        {
            problem = PlatformApiErrors.BadRequest("API-004", "Invalid parentKey", "parentKey must be a valid flag key or null.");
            return false;
        }

        var validateOnly = false;
        if (obj.ContainsKey("validateOnly"))
        {
            if (obj["validateOnly"] is not JsonValue vo || !vo.TryGetValue<bool>(out validateOnly))
            {
                problem = PlatformApiErrors.BadRequest("API-004", "Invalid validateOnly", "validateOnly must be a boolean.");
                return false;
            }
        }

        patch = new PatchBody(
            status,
            safeDefault,
            reviewBy,
            cleanupTicket,
            hasCleanup,
            parentKey,
            hasParent,
            description,
            validateOnly);
        return true;
    }

    /// <summary>
    /// Blast-radius preview for <c>validateOnly</c>: the flag itself plus every
    /// descendant (flags whose parent chain reaches it) and the surfaces/channels
    /// its rules target. Zero writes.
    /// </summary>
    private static JsonObject BuildBlastRadius(
        SqliteFeatureFlagRepository.AdminFlagStore store, FeatureFlagKey key)
    {
        var affected = new SortedSet<string>(StringComparer.Ordinal) { key.ToString() };
        var frontier = new Queue<FeatureFlagKey>();
        frontier.Enqueue(key);
        while (frontier.Count > 0)
        {
            var current = frontier.Dequeue();
            foreach (var (child, definition) in store.Definitions)
            {
                if (definition.Parent is { } parent
                    && LegacyAliases.CanonicalFor(parent) == current
                    && affected.Add(child.ToString()))
                {
                    frontier.Enqueue(child);
                }
            }
        }

        var surfaces = store.RuleRows
            .Where(r => affected.Contains(r.FlagKey.ToString()) && r.Surface is not null)
            .Select(r => r.Surface!).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        var channels = store.RuleRows
            .Where(r => affected.Contains(r.FlagKey.ToString()) && r.Channel is not null)
            .Select(r => r.Channel!).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToArray();

        return new JsonObject
        {
            ["flagKey"] = key.ToString(),
            ["affectedFlags"] = new JsonArray([.. affected.Select(a => (JsonNode?)JsonValue.Create(a))]),
            ["affectedSurfaces"] = new JsonArray([.. surfaces.Select(s => (JsonNode?)JsonValue.Create(s))]),
            ["affectedChannels"] = new JsonArray([.. channels.Select(s => (JsonNode?)JsonValue.Create(s))]),
        };
    }

    // ---------- POST /api/v1/admin/flags/{flagKey}:override | :clearOverride ----------

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "validation/store failures mapped to problems")]
    private async Task<IResult> OverrideFlagAsync(
        string flagKey,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!FeatureFlagKey.TryFrom(PlainString.From(flagKey), out var key))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.InvalidResourceId("Malformed flag key."));
            return Results.Empty;
        }

        var (tooLarge, body) = await ReadJsonBodyAsync(http, cancellationToken).ConfigureAwait(false);
        if (tooLarge)
        {
            return Results.Empty; // 413 already written
        }

        if (body is null)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                "API-004", "Invalid body", "The request body must be a JSON object."));
            return Results.Empty;
        }

        if (!body.TryGetPropertyValue("enabled", out var enabledNode)
            || enabledNode is not JsonValue ev || !ev.TryGetValue<bool>(out var enabled))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                "API-004", "Invalid override", "enabled (boolean) is required."));
            return Results.Empty;
        }

        if (body["reason"] is not JsonValue reasonNode
            || !reasonNode.TryGetValue<string>(out var reason)
            || string.IsNullOrWhiteSpace(reason))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                "API-004", "Invalid override", "reason is required for kill-switch overrides."));
            return Results.Empty;
        }

        if (!TryReadScopeAxes(body, out var surface, out var channel, out var environment, out var sourceId,
                out var scopeProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, scopeProblem!);
            return Results.Empty;
        }

        string? expiresAt = null;
        if (body["expiresAtUtc"] is JsonValue exp && exp.TryGetValue<string>(out var expText))
        {
            if (!CanonicalTimestamp.TryParseUtc(expText, out var parsed)
                || parsed <= clock.GetUtcNow())
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                    "API-004", "Invalid expiresAtUtc", "expiresAtUtc must be a future UTC timestamp."));
                return Results.Empty;
            }

            expiresAt = CanonicalTimestamp.FormatUtc(parsed.UtcDateTime);
        }

        try
        {
            var overrideId = await flags.UpsertOverrideAsync(
                key, surface, channel, environment, sourceId, enabled, reason, ActorId(http),
                expiresAt, cancellationToken).ConfigureAwait(false);
            authorityBus.Publish(new FeatureFlagOverridden(key, PlainBool.From(enabled)));
            await audit.RecordAsync("flags.override", key.ToString(), "success",
                payload: new { enabled, reason, expiresAt }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return PlatformApiModuleSupport.Json(new JsonObject
            {
                ["overrideId"] = overrideId,
                ["flagKey"] = key.ToString(),
                ["enabled"] = enabled,
            });
        }
        catch (Microsoft.Data.Sqlite.SqliteException fk) when (fk.SqliteExtendedErrorCode == 787 || fk.SqliteErrorCode == 19)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.NotFound("Flag key is not registered."));
            return Results.Empty;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var logger = http.RequestServices.GetService<ILogger<FlagsApiModule>>();
            logger?.LogError(exception, "Flag override store failure");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failures mapped to problems")]
    private async Task<IResult> ClearOverrideFlagAsync(
        string flagKey,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!FeatureFlagKey.TryFrom(PlainString.From(flagKey), out var key))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.InvalidResourceId("Malformed flag key."));
            return Results.Empty;
        }

        var (tooLarge, body) = await ReadJsonBodyAsync(http, cancellationToken).ConfigureAwait(false);
        if (tooLarge)
        {
            return Results.Empty; // 413 already written
        }

        if (body is null)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                "API-004", "Invalid body", "The request body must be a JSON object."));
            return Results.Empty;
        }

        if (!TryReadScopeAxes(body, out var surface, out var channel, out var environment, out var sourceId,
                out var scopeProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, scopeProblem!);
            return Results.Empty;
        }

        try
        {
            var removed = await flags.ClearOverridesAsync(
                key, surface, channel, environment, sourceId, cancellationToken).ConfigureAwait(false);
            if (removed > 0)
            {
                authorityBus.Publish(new FeatureFlagOverrideCleared(key));
            }

            await audit.RecordAsync("flags.clearOverride", key.ToString(), "success",
                payload: new { removed }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return PlatformApiModuleSupport.Json(new JsonObject
            {
                ["flagKey"] = key.ToString(),
                ["cleared"] = removed,
            });
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var logger = http.RequestServices.GetService<ILogger<FlagsApiModule>>();
            logger?.LogError(exception, "Flag clear-override store failure");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }
    }

    private static async Task<(bool TooLarge, JsonObject? Body)> ReadJsonBodyAsync(
        HttpContext http, CancellationToken cancellationToken)
    {
        var read = await BoundedBodyReader.ReadAsync(http, cancellationToken).ConfigureAwait(false);
        if (!read.Ok)
        {
            return (true, null); // 413 already written
        }

        try
        {
            var node = JsonNode.Parse(read.Text ?? string.Empty);
            return (false, node as JsonObject ?? new JsonObject());
        }
        catch (System.Text.Json.JsonException)
        {
            return (false, null);
        }
    }

    /// <summary>Reads optional scope axes; absent = wildcard (NULL).</summary>
    private static bool TryReadScopeAxes(
        JsonObject body,
        out string? surface,
        out string? channel,
        out string? environment,
        out string? sourceId,
        out PlatformApiProblem? problem)
    {
        surface = null;
        channel = null;
        environment = null;
        sourceId = null;
        problem = null;

        if (body["surface"] is JsonValue sv && sv.TryGetValue<string>(out var surfaceText))
        {
            if (!EnumPrimitives.TryParse(PlainString.From(surfaceText), out FeatureSurface parsed)
                || !Enum.IsDefined(parsed))
            {
                problem = PlatformApiErrors.BadRequest("API-004", "Invalid surface", "Unrecognized surface value.");
                return false;
            }

            surface = parsed.ToString();
        }

        if (body["channel"] is JsonValue cv && cv.TryGetValue<string>(out var channelText))
        {
            if (!ReleaseChannelExtensions.TryParse(PlainString.From(channelText), out _))
            {
                problem = PlatformApiErrors.BadRequest("API-004", "Invalid channel", "channel must be 'stable' or 'canary'.");
                return false;
            }

            channel = channelText;
        }

        if (body["environment"] is JsonValue ev && ev.TryGetValue<string>(out var envText))
        {
            var trimmed = envText.Trim();
            if (!string.Equals(trimmed, "development", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(trimmed, "test", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(trimmed, "staging", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(trimmed, "production", StringComparison.OrdinalIgnoreCase))
            {
                problem = PlatformApiErrors.BadRequest("API-004", "Invalid environment",
                    "environment must be development|test|staging|production.");
                return false;
            }

            environment = trimmed.ToLowerInvariant();
        }

        if (body["sourceId"] is JsonValue srcv && srcv.TryGetValue<string>(out var sourceText))
        {
            if (!SourceId.TryFrom(PlainString.From(sourceText), out _))
            {
                problem = PlatformApiErrors.BadRequest("API-004", "Invalid sourceId", "Unrecognized source id.");
                return false;
            }

            sourceId = sourceText;
        }

        return true;
    }

    private static string ActorId(HttpContext http) =>
        http.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
        ?? http.User.Identity?.Name
        ?? "admin";
}
