using MostaqlK.Types.Brands;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Centralized typed route registry for Platform API v1. Every literal lives here —
/// <c>H6</c> statically forbids <c>"/api/v1/...</c>" strings anywhere else, and dynamic
/// segments always pass through <see cref="Uri.EscapeDataString"/>.
/// The admin analytics group (<c>/api/v1/dashboard</c>, <c>/api/v1/exports</c>) shares the
/// prefix but a disjoint route space and a different auth scheme.
/// </summary>
public static class V1ApiRoutes
{
    /// <summary>Mounted exactly once via <c>app.MapGroup(V1ApiRoutes.Prefix)</c>.</summary>
    public const string Prefix = "/api/v1";

    /// <summary>
    /// Declared <c>Content-Length</c> ceiling for mutating requests (contract §5.8 / API-011).
    /// Every v1 body is a small DTO (largest legal payload is a 4 KB query text), so 64 KiB is
    /// generous; chunked bodies without a declared length still fall under the Kestrel limit.
    /// </summary>
    public const long MaxMutatingBodyBytes = 64 * 1024;

    public const string Projects = "/projects";
    public const string ProjectById = "/projects/{projectId}";
    public const string Sources = "/sources";
    public const string Categories = "/categories";
    public const string Skills = "/skills";
    public const string Queries = "/queries";
    public const string QuerySubscribers = "/queries/{queryId}/subscribers";
    public const string QueryProjects = "/queries/{queryId}/projects";
    public const string FlagsEvaluate = "/flags/evaluate";
    public const string AccessEvaluate = "/access/evaluate";
    public const string AccessUpgradeIntents = "/access/upgrade-intents";
    public const string DevicesPushToken = "/devices/push-token";
    public const string FlowTelemetry = "/flow/telemetry";

    /// <summary>Routes under the Administrator-policy <c>/api/v1/admin</c> group.</summary>
    public const string AdminFlags = "/flags";
    public const string AdminFlagByKey = "/flags/{flagKey}";
    public const string AdminFlagOverride = "/flags/{flagKey}:override";
    public const string AdminFlagClearOverride = "/flags/{flagKey}:clearOverride";

    /// <summary>Access-vessel admin routes (ADR-0021 entitlement authority).</summary>
    public const string AdminPlans = "/plans";
    public const string AdminPlanById = "/plans/{planId}";
    public const string AdminPlanEntitlement = "/plans/{planId}/entitlements/{featureId}";
    public const string AdminPlanQuota = "/plans/{planId}/quotas/{metricId}";
    public const string AdminPlanBounds = "/plans/{planId}/bounds";
    public const string AdminPlanBoundById = "/plans/{planId}/bounds/{boundId}";
    public const string AdminSubjectSubscription = "/subjects/{subjectId}/subscription";
    public const string AdminUpgradeIntents = "/access/upgrade-intents";

    /// <summary>Builds the canonical <c>/api/v1/projects/{id}</c> path with an escaped segment.</summary>
    public static string ProjectDetail(ApiProjectId projectId) =>
        $"{Prefix}{Projects}/{Uri.EscapeDataString(projectId.ToString())}";

    /// <summary>Query keys (contract §7) — camelCase, single spelling.</summary>
    public static class Query
    {
        public const string MaxPageSize = "maxPageSize";
        public const string PageToken = "pageToken";
        public const string Filter = "filter";
        public const string FieldMask = "fieldMask";
    }

    /// <summary>Response/cache header names used across modules.</summary>
    public static class Headers
    {
        public const string CacheControl = "Cache-Control";
        public const string Vary = "Vary";
        public const string ETag = "ETag";
        public const string IfNoneMatch = "If-None-Match";
        public const string RequestId = "X-Request-Id";
        public const string RetryAfter = "Retry-After";
        public const string RateLimit = "RateLimit";
        public const string RateLimitPolicy = "RateLimit-Policy";
    }
}
