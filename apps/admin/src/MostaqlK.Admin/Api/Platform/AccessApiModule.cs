using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MostaqlK.Admin.Persistence;
using MostaqlK.Admin.Security;
using MostaqlK.Core.Access;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Configuration;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Access-vessel delivery + operator surface (ADR-0021).
/// Consumer side: <c>GET /access/evaluate</c> runs the fixed-tier soul ladder
/// for the authenticated consumer's subject and returns the typed verdict —
/// <c>Hidden</c> collapses to 404 (existence hiding, never a paywall);
/// denials map through <see cref="AccessHttpProblemMapper"/>; usable verdicts
/// return the audit trail and, on request, the resolved config bounds.
/// <c>POST /access/upgrade-intents</c> records upgrade-callback intents
/// idempotently. Operator side (<see cref="MapAdminEndpoints"/>, Administrator
/// policy): plan registry, entitlement/quota/bounds editors, subject
/// subscriptions with <c>If-Match</c> concurrency, and intent listing.
/// </summary>
public sealed class AccessApiModule : IPlatformApiModule
{
    private readonly SqliteEntitlementRepository _entitlements;
    private readonly IAdminAuditService _audit;
    private readonly EffectiveConfigResolver? _boundsResolver;
    private readonly SourceRegistry? _sourceRegistry;
    private readonly TimeProvider _clock;
    private readonly AccessPipeline _pipeline;

    public AccessApiModule(
        SqliteEntitlementRepository entitlements,
        ApiConsumerStore consumers,
        IAdminAuditService audit,
        IFeatureFlagEvaluator featureFlags,
        TimeProvider clock,
        EffectiveConfigResolver? boundsResolver = null,
        SourceRegistry? sourceRegistry = null,
        IHostCapabilityProbe? hostProbe = null,
        ISecurityPolicyProbe? securityProbe = null)
    {
        ArgumentNullException.ThrowIfNull(entitlements);
        ArgumentNullException.ThrowIfNull(consumers);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(featureFlags);
        ArgumentNullException.ThrowIfNull(clock);

        _entitlements = entitlements;
        _ = consumers;
        _audit = audit;
        _boundsResolver = boundsResolver;
        _sourceRegistry = sourceRegistry;
        _clock = clock;

        _pipeline = AccessPipelineComposition.Create(
            flags: featureFlags,
            flagResolver: static ctx =>
                CapabilityId.TryFrom(PlainString.From(ctx.Feature.ToString()), out var capId)
                    ? CapabilityFlagBindings.ResolveGateFlag(capId, null)
                    : null,
            securityProbe: securityProbe,
            hostProbe: hostProbe,
            capabilityEvaluator: sourceRegistry is null ? null : ctx => EvaluateCapability(sourceRegistry, featureFlags, ctx),
            entitlementPolicy: entitlements);
    }

    private static CapabilityEvaluation EvaluateCapability(
        SourceRegistry registry,
        IFeatureFlagEvaluator flags,
        AccessContext ctx)
    {
        if (!CapabilityId.TryFrom(PlainString.From(ctx.Feature.ToString()), out var capId))
        {
            return new CapabilityEvaluation(
                CapabilityId.From(PlainString.From("cap.ungated")),
                CapabilityCoverageMode.Full, [], [], []);
        }

        var allSources = registry.All;
        var selected = ctx.Source is { } sourceId && registry.TryGet(sourceId, out var descriptor).Value && descriptor is not null
            ? (IReadOnlyList<ISourceDescriptor>)[descriptor]
            : allSources;

        // Only gate capabilities declared in the baseline catalog or explicitly on the selected source;
        // arbitrary commercial feature IDs pass Tier 40 and proceed to Tier 50/60.
        if (CapabilityCatalog.FindBaseline(capId) is null
            && !selected.Any(s => s.CapabilityManifest.Find(capId) is not null))
        {
            return new CapabilityEvaluation(capId, CapabilityCoverageMode.Full, [], [], []);
        }

        return CapabilityEvaluator.EvaluateEffective(selected, capId, allSources, flags);
    }

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapGet(V1ApiRoutes.AccessEvaluate, EvaluateAsync).WithName("EvaluateAccess");
        group.MapPost(V1ApiRoutes.AccessUpgradeIntents, RecordUpgradeIntentAsync).WithName("RecordUpgradeIntent");
    }

    /// <summary>
    /// Maps the Administrator-policy routes onto the <c>/api/v1/admin</c> group.
    /// Called once from <c>Program.cs</c> — consumer auth never reaches these.
    /// </summary>
#pragma warning disable S2325 // Maps instance handlers; cannot be static.
    public void MapAdminEndpoints(RouteGroupBuilder group)
#pragma warning restore S2325
    {
        group.MapGet(V1ApiRoutes.AdminPlans, ListPlansAsync).WithName("AdminListPlans");
        group.MapGet(V1ApiRoutes.AdminPlanById, GetPlanAsync).WithName("AdminGetPlan");
        group.MapPut(V1ApiRoutes.AdminPlanById, UpsertPlanAsync).WithName("AdminUpsertPlan");
        group.MapPut(V1ApiRoutes.AdminPlanEntitlement, UpsertEntitlementAsync).WithName("AdminUpsertEntitlement");
        group.MapDelete(V1ApiRoutes.AdminPlanEntitlement, DeleteEntitlementAsync).WithName("AdminDeleteEntitlement");
        group.MapPut(V1ApiRoutes.AdminPlanQuota, UpsertQuotaAsync).WithName("AdminUpsertQuota");
        group.MapDelete(V1ApiRoutes.AdminPlanQuota, DeleteQuotaAsync).WithName("AdminDeleteQuota");
        group.MapPut(V1ApiRoutes.AdminPlanBounds, UpsertBoundAsync).WithName("AdminUpsertBound");
        group.MapDelete(V1ApiRoutes.AdminPlanBoundById, DeleteBoundAsync).WithName("AdminDeleteBound");
        group.MapGet(V1ApiRoutes.AdminSubjectSubscription, GetSubscriptionAsync).WithName("AdminGetSubscription");
        group.MapPut(V1ApiRoutes.AdminSubjectSubscription, UpsertSubscriptionAsync).WithName("AdminUpsertSubscription");
        group.MapGet(V1ApiRoutes.AdminUpgradeIntents, ListUpgradeIntentsAsync).WithName("AdminListUpgradeIntents");
    }

    // ---------- GET /api/v1/access/evaluate (ApiConsumer, access:read) ----------

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure mapped to sanitized problem")]
    private async Task<IResult> EvaluateAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.AccessRead))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        if (http.Items[ApiConsumerContext.ItemsKey] is not ApiConsumerContext consumer)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.Unauthenticated());
            return Results.Empty;
        }

        var featureRaw = PlatformApiModuleSupport.SingleQuery(http, "feature");
        if (featureRaw is null || !FeatureId.TryFrom(PlainString.From(featureRaw), out var feature))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                "API-004", "Invalid feature", "The feature parameter is required and must be a valid feature id."));
            return Results.Empty;
        }

        var surface = FeatureSurface.PlatformApi;
        var surfaceRaw = PlatformApiModuleSupport.SingleQuery(http, "surface");
        if (surfaceRaw is not null)
        {
            if (!EnumPrimitives.TryParse(PlainString.From(surfaceRaw), out FeatureSurface parsed)
                || !Enum.IsDefined(parsed))
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                    "API-004", "Invalid surface", "The surface parameter is not a recognized app surface."));
                return Results.Empty;
            }

            surface = parsed;
        }

        var channel = ChannelIdentity.IsCanary ? ReleaseChannel.Canary : ReleaseChannel.Stable;
        var channelRaw = PlatformApiModuleSupport.SingleQuery(http, "channel");
        if (channelRaw is not null)
        {
            if (!ReleaseChannelExtensions.TryParse(PlainString.From(channelRaw), out var parsedChannel))
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                    "API-004", "Invalid channel", "The channel parameter must be 'stable' or 'canary'."));
                return Results.Empty;
            }

            channel = parsedChannel;
        }

        var source = PlatformApiModuleSupport.SingleQuery(http, "source") is { } sourceRaw
            && SourceId.TryFrom(PlainString.From(sourceRaw), out var parsedSource)
            ? parsedSource
            : (SourceId?)null;

        // Subject identity is the consumer id — clients can never assert another
        // subject's entitlement state through this endpoint.
        var subject = BucketSubjectKey.TryFrom(PlainString.From(consumer.ConsumerId.ToString()), out var bucket)
            ? bucket
            : (BucketSubjectKey?)null;

        EntitlementSnapshot? entitlementSnapshot = null;
        QuotaSnapshot? quotaSnapshot = null;
        if (subject is { } snapshotSubject)
        {
            var entitlement = _entitlements.GetSnapshot(snapshotSubject);
            var quota = _entitlements.GetQuotaSnapshot(snapshotSubject);
            if (!entitlement.IsOk.Value || !quota.IsOk.Value)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
                return Results.Empty;
            }

            entitlementSnapshot = entitlement.Value;
            quotaSnapshot = quota.Value;
        }

        var context = new AccessContext(
            feature,
            surface,
            channel,
            EnvironmentContext.Mode,
            source,
            subject,
            new HashSet<PlainString>(),
            entitlementSnapshot,
            quotaSnapshot);

        var verdict = FeatureAccess.Evaluate(_pipeline, context);

        // Zero-leak: Hidden is indistinguishable from an unknown resource.
        if (verdict is AccessVerdict.AccessHidden)
        {
            await AccessHttpProblemMapper.WriteAsync(http, verdict, _clock);
            return Results.Empty;
        }

        if (!verdict.IsUsable.Value)
        {
            await AccessHttpProblemMapper.WriteAsync(http, verdict, _clock);
            return Results.Empty;
        }

        var includeBounds = string.Equals(
            PlatformApiModuleSupport.SingleQuery(http, "includeBounds"), "true", StringComparison.Ordinal);
        var payload = VerdictJson(verdict, entitlementSnapshot, surface, channel, source, includeBounds);
        var etag = ComputeEtag(payload.ToJsonString());
        var ifNoneMatch = http.Request.Headers[V1ApiRoutes.Headers.IfNoneMatch].FirstOrDefault();
        if (!string.IsNullOrEmpty(ifNoneMatch)
            && string.Equals(ifNoneMatch.Trim(), etag, StringComparison.Ordinal))
        {
            http.Response.Headers[V1ApiRoutes.Headers.ETag] = etag;
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        http.Response.Headers[V1ApiRoutes.Headers.ETag] = etag;
        http.Response.Headers[V1ApiRoutes.Headers.CacheControl] = "private, max-age=30, must-revalidate";
        return PlatformApiModuleSupport.Json(payload);
    }

    // ---------- POST /api/v1/access/upgrade-intents (ApiConsumer, access:write) ----------

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "idempotency/body failures mapped to problems")]
    private async Task<IResult> RecordUpgradeIntentAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (!PlatformApiModuleSupport.HasScope(http, ApiConsumerScopes.AccessWrite))
        {
            await PlatformApiModuleSupport.WriteScopeDeniedAsync(http);
            return Results.Empty;
        }

        if (http.Items[ApiConsumerContext.ItemsKey] is not ApiConsumerContext consumer)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.Unauthenticated());
            return Results.Empty;
        }

        var read = await BoundedBodyReader.ReadAsync(http, cancellationToken).ConfigureAwait(false);
        if (!read.Ok)
        {
            return Results.Empty; // 413 already written
        }

        if (!TryParseIntentBody(read.Text ?? string.Empty, out var body, out var problem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, problem!);
            return Results.Empty;
        }

        var idempotencyKey = http.Request.Headers["Idempotency-Key"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                "API-004", "Missing Idempotency-Key", "Mutating requests require an Idempotency-Key header."));
            return Results.Empty;
        }

        // IdempotencyMiddleware owns claim/replay/conflict scoped per consumerId.
        // Subject identity is always pinned to the authenticated consumer (closes BOLA).
        var subjectId = consumer.ConsumerId.ToString();
        var intentId = $"intent_{consumer.ConsumerId}_{idempotencyKey}";
        var recorded = await _entitlements.RecordUpgradeIntentAsync(
            intentId,
            subjectId,
            body.FeatureId,
            body.RequiredPlanId,
            body.ActionKey,
            body.Surface,
            body.DecidingSoul,
            cancellationToken).ConfigureAwait(false);

        var response = new JsonObject
        {
            ["intentId"] = intentId,
            ["recorded"] = recorded,
            ["createdAtUtc"] = UtcInstant.Now(_clock).ToIsoString(),
        };
        http.Response.StatusCode = StatusCodes.Status201Created;
        return PlatformApiModuleSupport.Json(response);
    }

    // ---------- Admin: plans ----------

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure mapped to sanitized problem")]
    private async Task<IResult> ListPlansAsync(HttpContext http, CancellationToken cancellationToken)
    {
        try
        {
            var plans = await _entitlements.ListPlansAsync(cancellationToken).ConfigureAwait(false);
            var payload = new JsonObject
            {
                ["plans"] = new JsonArray([.. plans.Select(PlanJson)]),
            };
            return PlatformApiModuleSupport.Json(payload);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStoreFailure(http, exception, "plan list");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure mapped to sanitized problem")]
    private async Task<IResult> GetPlanAsync(string planId, HttpContext http, CancellationToken cancellationToken)
    {
        try
        {
            var detail = await _entitlements.GetPlanAsync(planId, cancellationToken).ConfigureAwait(false);
            if (detail is null)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.NotFound("Plan is not registered."));
                return Results.Empty;
            }

            http.Response.Headers[V1ApiRoutes.Headers.ETag] = $"\"{detail.Plan.RowVersion}\"";
            return PlatformApiModuleSupport.Json(PlanDetailJson(detail));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStoreFailure(http, exception, "plan get");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "precondition/body/store failures mapped to problems")]
    private async Task<IResult> UpsertPlanAsync(string planId, HttpContext http, CancellationToken cancellationToken)
    {
        var read = await BoundedBodyReader.ReadAsync(http, cancellationToken).ConfigureAwait(false);
        if (!read.Ok)
        {
            return Results.Empty;
        }

        if (!TryParsePlanBody(read.Text ?? string.Empty, out var body, out var problem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, problem!);
            return Results.Empty;
        }

        if (!TryParseIfMatchRowVersion(http, out var expected))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.PreconditionFailed(
                "If-Match header must be a quoted integer row version."));
            return Results.Empty;
        }

        try
        {
            var result = await _entitlements.UpsertPlanAsync(
                planId, body.DisplayName, body.Rank, body.IsActive, expected, cancellationToken)
                .ConfigureAwait(false);
            if (result == SqliteEntitlementRepository.WriteResult.PreconditionFailed)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.PreconditionFailed(
                    "The plan row changed concurrently; re-read and retry."));
                return Results.Empty;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStoreFailure(http, exception, "plan upsert");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }

        await _audit.RecordAsync("access.plan.upsert", planId, "success",
            payload: new { body.DisplayName, body.Rank, body.IsActive },
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return PlatformApiModuleSupport.Json(new JsonObject { ["planId"] = planId, ["upserted"] = true });
    }

    // ---------- Admin: entitlements / quotas / bounds ----------

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "body/store failures mapped to problems")]
    private async Task<IResult> UpsertEntitlementAsync(
        string planId, string featureId, HttpContext http, CancellationToken cancellationToken)
    {
        var read = await BoundedBodyReader.ReadAsync(http, cancellationToken).ConfigureAwait(false);
        if (!read.Ok)
        {
            return Results.Empty;
        }

        var node = await ParseBodyNodeAsync(read.Text ?? string.Empty, http).ConfigureAwait(false);
        if (node is null)
        {
            return Results.Empty;
        }

        if (!TryReadBool(node, "isIncluded", false, out var isIncluded, out var fieldProblem)
            || !TryReadOptionalString(node, "presentationMode", out var presentationRaw, out fieldProblem)
            || !TryReadOptionalString(node, "upgradeActionKey", out var actionKey, out fieldProblem)
            || !TryReadOptionalString(node, "upgradeMessage", out var upgradeMessage, out fieldProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, fieldProblem!);
            return Results.Empty;
        }

        var presentation = presentationRaw ?? "locked_badge";
        if (!IsPresentationMode(presentation))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                "API-004", "Invalid presentationMode",
                "presentationMode must be one of: locked_badge, interactive_preview, blurred_overlay, hard_redirect."));
            return Results.Empty;
        }

        try
        {
            var result = await _entitlements.UpsertFeatureEntitlementAsync(
                planId, featureId, isIncluded, presentation, actionKey, upgradeMessage,
                cancellationToken).ConfigureAwait(false);
            if (result == SqliteEntitlementRepository.WriteResult.NotFound)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.NotFound("Plan is not registered."));
                return Results.Empty;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStoreFailure(http, exception, "entitlement upsert");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }

        await _audit.RecordAsync("access.entitlement.upsert", $"{planId}/{featureId}", "success",
            payload: new { isIncluded, presentation }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return PlatformApiModuleSupport.Json(new JsonObject { ["planId"] = planId, ["featureId"] = featureId, ["upserted"] = true });
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure mapped to sanitized problem")]
    private async Task<IResult> DeleteEntitlementAsync(
        string planId, string featureId, HttpContext http, CancellationToken cancellationToken)
    {
        try
        {
            var deleted = await _entitlements.DeleteFeatureEntitlementAsync(planId, featureId, cancellationToken)
                .ConfigureAwait(false);
            if (!deleted)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.NotFound("Entitlement row not found."));
                return Results.Empty;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStoreFailure(http, exception, "entitlement delete");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }

        await _audit.RecordAsync("access.entitlement.delete", $"{planId}/{featureId}", "success",
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return PlatformApiModuleSupport.Json(new JsonObject { ["deleted"] = true });
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "body/store failures mapped to problems")]
    private async Task<IResult> UpsertQuotaAsync(
        string planId, string metricId, HttpContext http, CancellationToken cancellationToken)
    {
        var read = await BoundedBodyReader.ReadAsync(http, cancellationToken).ConfigureAwait(false);
        if (!read.Ok)
        {
            return Results.Empty;
        }

        var node = await ParseBodyNodeAsync(read.Text ?? string.Empty, http).ConfigureAwait(false);
        if (node is null)
        {
            return Results.Empty;
        }

        if (!TryReadOptionalInt(node, "maxLimit", out var maxLimit, out var fieldProblem)
            || !TryReadOptionalString(node, "windowKind", out var windowKindRaw, out fieldProblem)
            || !TryReadOptionalString(node, "upgradeActionKey", out var actionKey, out fieldProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, fieldProblem!);
            return Results.Empty;
        }

        var windowKind = windowKindRaw ?? "daily";
        if (maxLimit is null || maxLimit < 0 || !IsWindowKind(windowKind))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                "API-004", "Invalid quota limit",
                "maxLimit (>= 0) and windowKind (none|daily|weekly|monthly|rolling) are required."));
            return Results.Empty;
        }

        try
        {
            var result = await _entitlements.UpsertQuotaLimitAsync(
                planId, metricId, maxLimit.Value, windowKind, actionKey, cancellationToken).ConfigureAwait(false);
            if (result == SqliteEntitlementRepository.WriteResult.NotFound)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.NotFound("Plan is not registered."));
                return Results.Empty;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStoreFailure(http, exception, "quota upsert");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }

        await _audit.RecordAsync("access.quota.upsert", $"{planId}/{metricId}", "success",
            payload: new { maxLimit, windowKind }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return PlatformApiModuleSupport.Json(new JsonObject { ["planId"] = planId, ["metricId"] = metricId, ["upserted"] = true });
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure mapped to sanitized problem")]
    private async Task<IResult> DeleteQuotaAsync(
        string planId, string metricId, HttpContext http, CancellationToken cancellationToken)
    {
        try
        {
            var deleted = await _entitlements.DeleteQuotaLimitAsync(planId, metricId, cancellationToken)
                .ConfigureAwait(false);
            if (!deleted)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.NotFound("Quota row not found."));
                return Results.Empty;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStoreFailure(http, exception, "quota delete");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }

        await _audit.RecordAsync("access.quota.delete", $"{planId}/{metricId}", "success",
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return PlatformApiModuleSupport.Json(new JsonObject { ["deleted"] = true });
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "body/store failures mapped to problems")]
    private async Task<IResult> UpsertBoundAsync(
        string planId, HttpContext http, CancellationToken cancellationToken)
    {
        var read = await BoundedBodyReader.ReadAsync(http, cancellationToken).ConfigureAwait(false);
        if (!read.Ok)
        {
            return Results.Empty;
        }

        var node = await ParseBodyNodeAsync(read.Text ?? string.Empty, http).ConfigureAwait(false);
        if (node is null)
        {
            return Results.Empty;
        }

        if (!TryReadOptionalString(node, "settingKey", out var settingKey, out var fieldProblem)
            || !TryReadOptionalString(node, "surface", out var surface, out fieldProblem)
            || !TryReadOptionalString(node, "sourceId", out var sourceId, out fieldProblem)
            || !TryReadOptionalInt(node, "minValue", out var min, out fieldProblem)
            || !TryReadOptionalInt(node, "maxValue", out var max, out fieldProblem)
            || !TryReadOptionalString(node, "upgradeActionKey", out var actionKey, out fieldProblem)
            || !TryReadOptionalString(node, "upgradeMessage", out var upgradeMessage, out fieldProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, fieldProblem!);
            return Results.Empty;
        }

        if (string.IsNullOrWhiteSpace(settingKey))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                "API-004", "Invalid bound", "settingKey is required."));
            return Results.Empty;
        }

        if (min is not null && max is not null && min > max)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                "API-004", "Invalid bound", "minValue must be <= maxValue."));
            return Results.Empty;
        }

        try
        {
            var result = await _entitlements.UpsertPlanBoundAsync(
                planId, settingKey, surface, sourceId, min, max, actionKey, upgradeMessage,
                cancellationToken).ConfigureAwait(false);
            if (result == SqliteEntitlementRepository.WriteResult.NotFound)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.NotFound("Plan is not registered."));
                return Results.Empty;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStoreFailure(http, exception, "bound upsert");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }

        await _audit.RecordAsync("access.bound.upsert", $"{planId}/{settingKey}", "success",
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return PlatformApiModuleSupport.Json(new JsonObject { ["planId"] = planId, ["settingKey"] = settingKey, ["upserted"] = true });
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure mapped to sanitized problem")]
    private async Task<IResult> DeleteBoundAsync(
        string planId, long boundId, HttpContext http, CancellationToken cancellationToken)
    {
        try
        {
            var deleted = await _entitlements.DeletePlanBoundAsync(planId, boundId, cancellationToken).ConfigureAwait(false);
            if (!deleted)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.NotFound("Bound row not found."));
                return Results.Empty;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStoreFailure(http, exception, "bound delete");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }

        await _audit.RecordAsync("access.bound.delete", $"{planId}/{boundId}", "success",
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return PlatformApiModuleSupport.Json(new JsonObject { ["deleted"] = true });
    }

    // ---------- Admin: subscriptions + intents ----------

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure mapped to sanitized problem")]
    private async Task<IResult> GetSubscriptionAsync(string subjectId, HttpContext http, CancellationToken cancellationToken)
    {
        try
        {
            var row = await _entitlements.GetSubscriptionAsync(subjectId, cancellationToken).ConfigureAwait(false);
            if (row is null)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.NotFound("No subscription recorded."));
                return Results.Empty;
            }

            http.Response.Headers[V1ApiRoutes.Headers.ETag] = $"\"{row.RowVersion}\"";
            return PlatformApiModuleSupport.Json(SubscriptionJson(row));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStoreFailure(http, exception, "subscription get");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "precondition/body/store failures mapped to problems")]
    private async Task<IResult> UpsertSubscriptionAsync(string subjectId, HttpContext http, CancellationToken cancellationToken)
    {
        var read = await BoundedBodyReader.ReadAsync(http, cancellationToken).ConfigureAwait(false);
        if (!read.Ok)
        {
            return Results.Empty;
        }

        var node = await ParseBodyNodeAsync(read.Text ?? string.Empty, http).ConfigureAwait(false);
        if (node is null)
        {
            return Results.Empty;
        }

        if (!TryReadOptionalString(node, "planId", out var planId, out var fieldProblem)
            || !TryReadOptionalString(node, "status", out var statusRaw, out fieldProblem)
            || !TryReadOptionalString(node, "expiresAtUtc", out var expiresAtUtc, out fieldProblem)
            || !TryReadOptionalString(node, "externalProvider", out var externalProvider, out fieldProblem)
            || !TryReadOptionalString(node, "externalRef", out var externalRef, out fieldProblem))
        {
            await PlatformApiProblemMapper.WriteAsync(http, fieldProblem!);
            return Results.Empty;
        }

        var status = statusRaw ?? "active";
        if (string.IsNullOrWhiteSpace(planId) || !IsSubscriptionStatus(status))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                "API-004", "Invalid subscription",
                "planId is required; status must be active|trialing|past_due|canceled|expired."));
            return Results.Empty;
        }

        if (!TryParseIfMatchRowVersion(http, out var expected))
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.PreconditionFailed(
                "If-Match header must be a quoted integer row version."));
            return Results.Empty;
        }

        try
        {
            var result = await _entitlements.UpsertSubscriptionAsync(
                subjectId, planId, status, expiresAtUtc, externalProvider, externalRef,
                expected, cancellationToken).ConfigureAwait(false);
            if (result == SqliteEntitlementRepository.WriteResult.PreconditionFailed)
            {
                await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.PreconditionFailed(
                    "The subscription row changed concurrently; re-read and retry."));
                return Results.Empty;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStoreFailure(http, exception, "subscription upsert");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }

        await _audit.RecordAsync("access.subscription.upsert", subjectId, "success",
            payload: new { planId, status }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return PlatformApiModuleSupport.Json(new JsonObject { ["subjectId"] = subjectId, ["upserted"] = true });
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "store failure mapped to sanitized problem")]
    private async Task<IResult> ListUpgradeIntentsAsync(HttpContext http, CancellationToken cancellationToken)
    {
        var subjectId = PlatformApiModuleSupport.SingleQuery(http, "subjectId");
        try
        {
            var intents = await _entitlements.ListUpgradeIntentsAsync(subjectId, 200, cancellationToken)
                .ConfigureAwait(false);
            return PlatformApiModuleSupport.Json(new JsonObject
            {
                ["intents"] = new JsonArray([.. intents.Select(i => (JsonNode)new JsonObject
                {
                    ["intentId"] = i.IntentId,
                    ["subjectId"] = i.SubjectId,
                    ["featureId"] = i.FeatureId,
                    ["requiredPlanId"] = i.RequiredPlanId,
                    ["actionKey"] = i.ActionKey,
                    ["surface"] = i.Surface,
                    ["decidingSoul"] = i.DecidingSoul,
                    ["createdAtUtc"] = i.CreatedAtUtc,
                })]),
            });
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStoreFailure(http, exception, "intent list");
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable());
            return Results.Empty;
        }
    }

    // ---------- shared helpers ----------

    private static void LogStoreFailure(HttpContext http, Exception exception, string operation)
    {
        var logger = http.RequestServices.GetService<ILogger<AccessApiModule>>();
        logger?.LogError(exception, "Access store failure on {Operation}", operation);
    }

    private static string ComputeEtag(string payload) =>
        $"\"{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(payload))).ToLowerInvariant()[..16]}\"";

    private static bool TryParseIfMatchRowVersion(HttpContext http, out long? version)
    {
        version = null;
        var raw = http.Request.Headers["If-Match"].FirstOrDefault();
        if (raw is null)
        {
            return true;
        }

        var trimmed = raw.Trim().Trim('"');
        if (!long.TryParse(trimmed, System.Globalization.CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
        {
            return false;
        }

        version = parsed;
        return true;
    }

    private static bool TryReadOptionalString(JsonObject node, string field, out string? value, out PlatformApiProblem? problem)
    {
        value = null;
        problem = null;
        if (!node.ContainsKey(field) || node[field] is null)
        {
            return true;
        }

        if (node[field] is not JsonValue jv || !jv.TryGetValue<string>(out var parsed))
        {
            problem = PlatformApiErrors.BadRequest("API-004", $"Invalid {field}", $"{field} must be a string or null.");
            return false;
        }

        value = parsed;
        return true;
    }

    private static bool TryReadOptionalInt(JsonObject node, string field, out int? value, out PlatformApiProblem? problem)
    {
        value = null;
        problem = null;
        if (!node.ContainsKey(field) || node[field] is null)
        {
            return true;
        }

        if (node[field] is not JsonValue jv || !jv.TryGetValue<int>(out var parsed))
        {
            problem = PlatformApiErrors.BadRequest("API-004", $"Invalid {field}", $"{field} must be an integer or null.");
            return false;
        }

        value = parsed;
        return true;
    }

    private static bool TryReadBool(JsonObject node, string field, bool defaultValue, out bool value, out PlatformApiProblem? problem)
    {
        value = defaultValue;
        problem = null;
        if (!node.ContainsKey(field) || node[field] is null)
        {
            return true;
        }

        if (node[field] is not JsonValue jv || !jv.TryGetValue<bool>(out var parsed))
        {
            problem = PlatformApiErrors.BadRequest("API-004", $"Invalid {field}", $"{field} must be a boolean.");
            return false;
        }

        value = parsed;
        return true;
    }

    private static JsonObject PlanJson(SqliteEntitlementRepository.PlanRow row) => new()
    {
        ["planId"] = row.PlanId,
        ["displayName"] = row.DisplayName,
        ["rank"] = row.Rank,
        ["isActive"] = row.IsActive,
        ["rowVersion"] = row.RowVersion,
        ["updatedAtUtc"] = row.UpdatedAtUtc,
    };

    private static JsonObject PlanDetailJson(SqliteEntitlementRepository.PlanDetail detail) => new()
    {
        ["plan"] = PlanJson(detail.Plan),
        ["entitlements"] = new JsonArray([.. detail.Entitlements.Select(e => (JsonNode)new JsonObject
        {
            ["featureId"] = e.FeatureId,
            ["isIncluded"] = e.IsIncluded,
            ["presentationMode"] = e.PresentationMode,
            ["upgradeActionKey"] = e.UpgradeActionKey,
            ["upgradeMessage"] = e.UpgradeMessage,
        })]),
        ["quotaLimits"] = new JsonArray([.. detail.QuotaLimits.Select(q => (JsonNode)new JsonObject
        {
            ["metricId"] = q.MetricId,
            ["maxLimit"] = q.MaxLimit,
            ["windowKind"] = q.WindowKind,
            ["upgradeActionKey"] = q.UpgradeActionKey,
        })]),
        ["bounds"] = new JsonArray([.. detail.Bounds.Select(b => (JsonNode)new JsonObject
        {
            ["boundId"] = b.BoundId,
            ["settingKey"] = b.SettingKey,
            ["surface"] = b.Surface,
            ["sourceId"] = b.SourceId,
            ["minValue"] = b.MinValue,
            ["maxValue"] = b.MaxValue,
            ["upgradeActionKey"] = b.UpgradeActionKey,
            ["upgradeMessage"] = b.UpgradeMessage,
        })]),
    };

    private static JsonObject SubscriptionJson(SqliteEntitlementRepository.SubscriptionRow row) => new()
    {
        ["subjectId"] = row.SubjectId,
        ["planId"] = row.PlanId,
        ["status"] = row.Status,
        ["expiresAtUtc"] = row.ExpiresAtUtc,
        ["externalProvider"] = row.ExternalProvider,
        ["externalRef"] = row.ExternalRef,
        ["rowVersion"] = row.RowVersion,
        ["updatedAtUtc"] = row.UpdatedAtUtc,
    };

    private JsonObject VerdictJson(
        AccessVerdict verdict,
        EntitlementSnapshot? entitlement,
        FeatureSurface surface,
        ReleaseChannel channel,
        SourceId? source,
        bool includeBounds)
    {
        var trail = verdict.GetTrail();
        var node = new JsonObject
        {
            ["usable"] = verdict.IsUsable.Value,
            ["remediation"] = verdict.ToRemediation().ToString(),
            ["kind"] = verdict.Match(
                _ => "allowed",
                _ => "degraded",
                _ => "denied",
                _ => "denied",
                _ => "denied",
                _ => "denied",
                _ => "denied",
                _ => "denied"),
            ["auditTrail"] = trail is null ? null : new JsonArray([.. trail.Steps.Select(s => (JsonNode)new JsonObject
            {
                ["soulId"] = s.Soul.ToString(),
                ["tier"] = s.Tier.Primitive.Value,
                ["outcome"] = s.Outcome.ToString(),
                ["detail"] = s.Detail?.Value,
            })]),
        };

        if (verdict is AccessVerdict.AccessDegraded degraded)
        {
            node["caveats"] = new JsonArray([.. degraded.Caveats.Select(c => (JsonNode)new JsonObject
            {
                ["soulId"] = c.Soul.ToString(),
                ["message"] = c.Message.Value,
            })]);
        }

        if (verdict is AccessVerdict.AccessRequiresUpgrade upgrade)
        {
            node["requiredPlan"] = upgrade.RequiredPlan.ToString();
            node["presentation"] = upgrade.Presentation.ToString();
            node["upgradeActionKey"] = upgrade.UpgradeActionKey.ToString();
        }

        if (verdict is AccessVerdict.AccessQuotaExceeded quota)
        {
            node["metric"] = quota.Metric.ToString();
            node["used"] = quota.Used.Value;
            node["limit"] = quota.Limit.Value;
            node["resetAtUtc"] = quota.ResetAtUtc.ToString();
            node["upgradeActionKey"] = quota.UpgradeActionKey.ToString();
        }

        if (includeBounds && entitlement is not null)
        {
            var boundsJson = new JsonObject();
            foreach (var pair in entitlement.ConfigBounds.OrderBy(p => p.Key.ToString(), StringComparer.Ordinal))
            {
                boundsJson[pair.Key.ToString()] = new JsonObject
                {
                    ["min"] = pair.Value.Min?.Value is { } min ? JsonValue.Create(min) : null,
                    ["max"] = pair.Value.Max?.Value is { } max ? JsonValue.Create(max) : null,
                };
            }

            node["plan"] = entitlement.Plan.ToString();
            node["planBounds"] = boundsJson;

            if (_boundsResolver is not null)
            {
                var effectiveJson = new JsonObject();
                var keys = entitlement.ConfigBounds.Keys
                    .Concat(entitlement.ScopedConfigBounds?.Select(b => b.Key) ?? [])
                    .Distinct()
                    .OrderBy(k => k.ToString(), StringComparer.Ordinal);
                foreach (var key in keys)
                {
                    var res = _boundsResolver.Resolve(new ConfigResolutionRequest(
                        key, PlainInt.From(0), surface, channel, EnvironmentContext.Mode, source,
                        entitlement, ConfigBoundDirection.LowerIsSafer));
                    effectiveJson[key.ToString()] = new JsonObject
                    {
                        ["effectiveMin"] = res.EffectiveMin?.Value is { } eMin ? JsonValue.Create(eMin) : null,
                        ["effectiveMax"] = res.EffectiveMax?.Value is { } eMax ? JsonValue.Create(eMax) : null,
                        ["limitingLayer"] = res.LimitingLayer.ToString(),
                    };
                }

                node["effectiveBounds"] = effectiveJson;
            }
        }

        return node;
    }

    private sealed record IntentBody(
        string SubjectId, string FeatureId, string? RequiredPlanId,
        string ActionKey, string Surface, string DecidingSoul);

    private sealed record PlanBody(string DisplayName, int Rank, bool IsActive);

    private static bool TryParseIntentBody(string json, out IntentBody body, out PlatformApiProblem? problem)
    {
        body = null!;
        problem = null;
        var node = TryParseNode(json);
        if (node is null)
        {
            problem = PlatformApiErrors.BadRequest("API-004", "Invalid intent", "The request body must be a JSON object.");
            return false;
        }

        if (!TryReadOptionalString(node, "featureId", out var featureId, out problem)
            || !TryReadOptionalString(node, "subjectId", out var subjectId, out problem)
            || !TryReadOptionalString(node, "requiredPlanId", out var requiredPlanId, out problem)
            || !TryReadOptionalString(node, "actionKey", out var actionKey, out problem)
            || !TryReadOptionalString(node, "surface", out var surface, out problem)
            || !TryReadOptionalString(node, "decidingSoul", out var decidingSoul, out problem))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(featureId))
        {
            problem = PlatformApiErrors.BadRequest("API-004", "Invalid intent", "featureId is required.");
            return false;
        }

        body = new IntentBody(
            subjectId ?? string.Empty,
            featureId,
            requiredPlanId,
            actionKey ?? "upgrade_plan",
            surface ?? "platform_api",
            decidingSoul ?? "ent.plan");
        return true;
    }

    private static bool TryParsePlanBody(string json, out PlanBody body, out PlatformApiProblem? problem)
    {
        body = null!;
        problem = null;
        var node = TryParseNode(json);
        if (node is null)
        {
            problem = PlatformApiErrors.BadRequest("API-004", "Invalid plan", "The request body must be a JSON object.");
            return false;
        }

        if (!TryReadOptionalString(node, "displayName", out var displayName, out problem)
            || !TryReadOptionalInt(node, "rank", out var rank, out problem)
            || !TryReadBool(node, "isActive", true, out var isActive, out problem))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(displayName) || rank is null)
        {
            problem = PlatformApiErrors.BadRequest("API-004", "Invalid plan", "displayName and rank are required.");
            return false;
        }

        body = new PlanBody(displayName, rank.Value, isActive);
        return true;
    }

    /// <summary>Parses a request body into a <see cref="JsonObject"/>; null on malformed JSON.</summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Ignored, Label = "malformed JSON body returns null so the caller emits API-004")]
    private static JsonObject? TryParseNode(string json)
    {
        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Parses a request body into a <see cref="JsonObject"/>, writing API-004 on malformed JSON.</summary>
    private static async Task<JsonObject?> ParseBodyNodeAsync(string json, HttpContext http)
    {
        var node = TryParseNode(json);
        if (node is null)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.BadRequest(
                "API-004", "Invalid body", "The request body must be a JSON object.")).ConfigureAwait(false);
        }

        return node;
    }

    private static bool IsPresentationMode(string raw) => raw is
        "locked_badge" or "interactive_preview" or "blurred_overlay" or "hard_redirect";

    private static bool IsWindowKind(string raw) => raw is
        "none" or "daily" or "weekly" or "monthly" or "rolling";

    private static bool IsSubscriptionStatus(string raw) => raw is
        "active" or "trialing" or "past_due" or "canceled" or "expired";
}
