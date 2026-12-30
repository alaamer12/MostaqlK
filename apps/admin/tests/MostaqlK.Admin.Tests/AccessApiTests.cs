using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MostaqlK.Admin.Api.Platform;
using MostaqlK.Admin.Persistence;
using MostaqlK.Admin.Security;
using MostaqlK.Core.Access;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// Ring 3 — access-vessel API surface (ADR-0021) on an isolated
/// <see cref="WebApplication"/>: real routing, real
/// <see cref="ApiConsumerAuthenticationHandler"/> key auth, real
/// <see cref="SqliteEntitlementRepository"/> over a temp database, and a test
/// auth handler standing in for the Administrator cookie policy. Covers the
/// consumer evaluate/upgrade-intent endpoints and the admin CRUD + concurrency
/// surface, including the zero-leak Hidden mapping, ETag/304, idempotency
/// replay/409, the 413 body cap, If-Match 412, and audit recording.
/// </summary>
public sealed class AccessApiTests : IAsyncLifetime
{
    private const string GatedFeature = "test.gated.feature";
    private const string OpenFeature = "test.open.feature";

    private TestDatabase _db = null!;
    private WebApplication _app = null!;
    private HttpClient _consumer = null!;
    private HttpClient _admin = null!;
    private HttpClient _limited = null!;
    private RecordingAuditService _audit = null!;
    private SqliteEntitlementRepository _entitlements = null!;
    private string _consumerId = string.Empty;

    public async ValueTask InitializeAsync()
    {
        _db = TestDatabase.Create(
        [
            new CoreSchemaModule(),
            new AdminIngestionSchemaModule(),
            new AdminPlatformApiSchemaModule(),
            new AdminEntitlementSchemaModule(),
        ]);
        var consumers = new ApiConsumerStore(_db.Factory);
        _entitlements = new SqliteEntitlementRepository(_db.Factory);
        _audit = new RecordingAuditService();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication("Test")
            .AddScheme<AuthenticationSchemeOptions, AdminTestAuthHandler>("Test", _ => { })
            .AddScheme<AuthenticationSchemeOptions, ApiConsumerAuthenticationHandler>(
                ApiConsumerAuthentication.SchemeName, _ => { });
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("Administrator", policy => policy.RequireRole("Administrator"));
            options.AddPolicy(ApiConsumerPrincipal.AuthenticationType, policy => policy
                .AddAuthenticationSchemes(ApiConsumerAuthentication.SchemeName)
                .RequireAuthenticatedUser());
        });
        builder.Services.AddSingleton(consumers);
        builder.Services.AddSingleton(_entitlements);
        builder.Services.AddSingleton<IEntitlementSnapshotSource>(_entitlements);
        builder.Services.AddSingleton<IQuotaSnapshotSource>(_entitlements);
        builder.Services.AddSingleton<IEntitlementPolicy>(_entitlements);
        builder.Services.AddSingleton<IAdminAuditService>(_audit);
        builder.Services.AddSingleton<IFeatureFlagEvaluator>(new StaticFeatureFlagEvaluator());
        builder.Services.AddSingleton(new ApiConsumerRateLimiter(TimeProvider.System));
        builder.Services.AddSingleton(TimeProvider.System);

        var module = new AccessApiModule(
            _entitlements, consumers, _audit, new StaticFeatureFlagEvaluator(), TimeProvider.System);
        builder.Services.AddSingleton<IPlatformApiModule>(module);
        builder.Services.AddSingleton(module);
        builder.Services.AddLogging(logging => logging.ClearProviders());

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.UseWhen(
            ctx => ctx.Request.Path.StartsWithSegments(V1ApiRoutes.Prefix, StringComparison.Ordinal)
                && !ctx.Request.Path.StartsWithSegments($"{V1ApiRoutes.Prefix}/admin", StringComparison.Ordinal),
            branch => branch.UseMiddleware<IdempotencyMiddleware>());
        _app.MapPlatformApiV1();
        var adminGroup = _app.MapGroup("/api/v1/admin").RequireAuthorization("Administrator");
        module.MapAdminEndpoints(adminGroup);
        await _app.StartAsync();

        _consumer = _app.GetTestClient();
        _admin = _app.GetTestClient();
        _limited = _app.GetTestClient();

        _consumerId = "access-consumer";
        var full = await consumers.ProvisionAsync(
            ApiConsumerId.From(PlainString.From(_consumerId)),
            NonEmptyString.From(PlainString.From("access consumer")),
            new HashSet<string>(StringComparer.Ordinal)
            {
                ApiConsumerScopes.AccessRead, ApiConsumerScopes.AccessWrite,
            },
            PositiveInt.From(PlainInt.From(600)), null);
        _consumer.DefaultRequestHeaders.Add(ApiConsumerAuthentication.ApiKeyHeader, full.PlaintextKey);

        var narrow = await consumers.ProvisionAsync(
            ApiConsumerId.From(PlainString.From("narrow-consumer")),
            NonEmptyString.From(PlainString.From("narrow consumer")),
            new HashSet<string>(StringComparer.Ordinal) { ApiConsumerScopes.ProjectsRead },
            PositiveInt.From(PlainInt.From(600)), null);
        _limited.DefaultRequestHeaders.Add(ApiConsumerAuthentication.ApiKeyHeader, narrow.PlaintextKey);
    }

    public async ValueTask DisposeAsync()
    {
        _consumer.Dispose();
        _admin.Dispose();
        _limited.Dispose();
        await _app.DisposeAsync();
        _db.Dispose();
    }

    // ---------- consumer: GET /api/v1/access/evaluate ----------

    [Fact]
    public async Task Evaluate_WithoutAccessScope_Returns403()
    {
        var response = await _limited.GetAsync($"/api/v1/access/evaluate?feature={OpenFeature}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Evaluate_MissingOrInvalidFeature_Returns400()
    {
        var missing = await _consumer.GetAsync("/api/v1/access/evaluate");
        var invalid = await _consumer.GetAsync("/api/v1/access/evaluate?feature=NOT A FEATURE!!");

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task Evaluate_UnGatedFeature_Returns200_WithEtag_And304OnReplay()
    {
        var first = await _consumer.GetAsync($"/api/v1/access/evaluate?feature={OpenFeature}");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var etag = first.Headers.ETag?.Tag;
        Assert.False(string.IsNullOrEmpty(etag));
        using var doc = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("usable").GetBoolean());
        Assert.Equal("allowed", doc.RootElement.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Array, doc.RootElement.GetProperty("auditTrail").ValueKind);

        using var replay = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/access/evaluate?feature={OpenFeature}");
        replay.Headers.TryAddWithoutValidation("If-None-Match", etag);
        var second = await _consumer.SendAsync(replay);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
        Assert.Equal(etag, second.Headers.ETag?.Tag);
    }

    [Fact]
    public async Task Evaluate_PlanGatedFeature_FreeSubject_Returns402UpgradeRequired()
    {
        // Seed the commercial gate: 'pro' is the lowest-rank plan granting the feature.
        await _entitlements.UpsertFeatureEntitlementAsync(
            "pro", GatedFeature, true, "locked_badge", "upgrade_pro", null, CancellationToken.None);

        var response = await _consumer.GetAsync($"/api/v1/access/evaluate?feature={GatedFeature}");

        Assert.Equal((HttpStatusCode)402, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("API-018", doc.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Evaluate_IncludeBounds_ReturnsPlanBounds()
    {
        await _entitlements.UpsertPlanBoundAsync(
            "pro", "settings_max_requests_per_minute", null, null, null, 4, null, null,
            CancellationToken.None);
        await _entitlements.UpsertSubscriptionAsync(
            _consumerId, "pro", "active", null, null, null, null, CancellationToken.None);

        var response = await _consumer.GetAsync(
            $"/api/v1/access/evaluate?feature={OpenFeature}&includeBounds=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("pro", doc.RootElement.GetProperty("plan").GetString());
        Assert.True(doc.RootElement.GetProperty("planBounds")
            .TryGetProperty("settings_max_requests_per_minute", out _));
    }

    // ---------- consumer: POST /api/v1/access/upgrade-intents ----------

    [Fact]
    public async Task UpgradeIntent_MissingKey_Returns400()
    {
        var response = await _consumer.PostAsJsonAsync("/api/v1/access/upgrade-intents",
            new { featureId = GatedFeature });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpgradeIntent_Records_ThenReplays_ThenConflicts()
    {
        using var firstRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/access/upgrade-intents")
        {
            Content = JsonContent.Create(new { featureId = GatedFeature, requiredPlanId = "pro" }),
        };
        firstRequest.Headers.Add("Idempotency-Key", "intent-key-1");
        var first = await _consumer.SendAsync(firstRequest);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstBody = await first.Content.ReadAsStringAsync();
        Assert.Contains($"intent_{_consumerId}_intent-key-1", firstBody);

        // Same key + same body → verbatim replay, no second write.
        using var replayRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/access/upgrade-intents")
        {
            Content = JsonContent.Create(new { featureId = GatedFeature, requiredPlanId = "pro" }),
        };
        replayRequest.Headers.Add("Idempotency-Key", "intent-key-1");
        var replay = await _consumer.SendAsync(replayRequest);

        // IdempotencyMiddleware replays the first 201 Created response verbatim with Idempotent-Replay: true.
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replay").Single());
        Assert.Equal(firstBody, await replay.Content.ReadAsStringAsync());

        // Same key + different body → fingerprint mismatch → 409.
        using var conflictRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/access/upgrade-intents")
        {
            Content = JsonContent.Create(new { featureId = OpenFeature }),
        };
        conflictRequest.Headers.Add("Idempotency-Key", "intent-key-1");
        var conflict = await _consumer.SendAsync(conflictRequest);

        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        var intents = await _admin.GetAsync("/api/v1/admin/access/upgrade-intents");
        Assert.Equal(HttpStatusCode.OK, intents.StatusCode);
        using var doc = JsonDocument.Parse(await intents.Content.ReadAsStringAsync());
        Assert.Single(doc.RootElement.GetProperty("intents").EnumerateArray());
    }

    [Fact]
    public async Task UpgradeIntent_OversizedBody_Returns413()
    {
        var oversized = new string('x', (int)V1ApiRoutes.MaxMutatingBodyBytes + 1);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/access/upgrade-intents")
        {
            Content = new StringContent($"{{\"featureId\":\"{oversized}\"}}", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", "big-body");
        var response = await _consumer.SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    // ---------- admin: CRUD + concurrency ----------

    [Fact]
    public async Task Admin_ListsSeededPlans_AndGetsPlanDetail()
    {
        var list = await _admin.GetAsync("/api/v1/admin/plans");

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var doc = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        var plans = doc.RootElement.GetProperty("plans").EnumerateArray().ToArray();
        Assert.Contains(plans, p => string.Equals(p.GetProperty("planId").GetString(), "free", StringComparison.Ordinal));
        Assert.Contains(plans, p => string.Equals(p.GetProperty("planId").GetString(), "pro", StringComparison.Ordinal));
        Assert.Contains(plans, p => string.Equals(p.GetProperty("planId").GetString(), "enterprise", StringComparison.Ordinal));

        var detail = await _admin.GetAsync("/api/v1/admin/plans/pro");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        using var detailDoc = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
        Assert.Equal("pro", detailDoc.RootElement.GetProperty("plan").GetProperty("planId").GetString());
    }

    [Fact]
    public async Task Admin_Subscription_IfMatch_PreconditionFlow()
    {
        // Create the row (no If-Match → unconditional upsert, row_version 1).
        var create = await PutSubscriptionAsync(_consumerId, "pro", ifMatch: null);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);

        // Conditional write at the current version succeeds and bumps row_version.
        var conditional = await PutSubscriptionAsync(_consumerId, "enterprise", ifMatch: "1");
        Assert.Equal(HttpStatusCode.OK, conditional.StatusCode);

        // Replaying the same stale version now fails the precondition → 412.
        var stale = await PutSubscriptionAsync(_consumerId, "free", ifMatch: "1");
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);

        // Read the live row version and verify a matching If-Match still succeeds.
        var get = await _admin.GetAsync($"/api/v1/admin/subjects/{_consumerId}/subscription");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var getDoc = JsonDocument.Parse(await get.Content.ReadAsStringAsync());
        var current = getDoc.RootElement.GetProperty("rowVersion").GetInt64();
        Assert.Equal(2, current);

        var ok = await PutSubscriptionAsync(_consumerId, "free", ifMatch: current.ToString(CultureInfo.InvariantCulture));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Admin_Writes_AreAudited()
    {
        await _admin.PutAsJsonAsync("/api/v1/admin/plans/pro",
            new { displayName = "Pro", rank = 10, isActive = true });
        await PutSubscriptionAsync("audit-subject", "pro", ifMatch: null);

        Assert.Contains(_audit.Entries, e => string.Equals(e.Action, "access.plan.upsert", StringComparison.Ordinal));
        Assert.Contains(_audit.Entries, e => string.Equals(e.Action, "access.subscription.upsert", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Anonymous_ConsumerRequest_IsRejected()
    {
        using var anon = _app.GetTestClient();
        anon.DefaultRequestHeaders.Add("X-Test-Anonymous", "1");

        var response = await anon.GetAsync($"/api/v1/access/evaluate?feature={OpenFeature}");

        Assert.True((int)response.StatusCode is 401 or 403, $"got {(int)response.StatusCode}");
    }

    // ---------- pure mapper: Hidden → 404 zero-leak ----------

    [Fact]
    public void HiddenVerdict_MapsTo404_Problem()
    {
        var problem = AccessHttpProblemMapper.ToProblem(new AccessVerdict.AccessHidden());

        Assert.Equal(StatusCodes.Status404NotFound, problem.Status);
    }

    [Fact]
    public void RequiresUpgrade_MapsTo402_QuotaExceeded_To429()
    {
        var upgrade = AccessHttpProblemMapper.ToProblem(new AccessVerdict.AccessRequiresUpgrade(
            PlanTierId.From(PlainString.From("pro")),
            UpgradePresentationMode.LockedBadge,
            UpgradeActionKey.From(PlainString.From("upgrade_plan")),
            null,
            AccessAuditTrail.Empty));
        Assert.Equal(StatusCodes.Status402PaymentRequired, upgrade.Status);

        var quota = AccessHttpProblemMapper.ToProblem(new AccessVerdict.AccessQuotaExceeded(
            QuotaMetricId.From(PlainString.From("metric.fetches")),
            NonNegativeInt.From(PlainInt.From(5)),
            NonNegativeInt.From(PlainInt.From(5)),
            UtcTimestamp.Now(),
            UpgradeActionKey.From(PlainString.From("upgrade_plan")),
            AccessAuditTrail.Empty));
        Assert.Equal(StatusCodes.Status429TooManyRequests, quota.Status);
    }

    [Fact]
    public async Task UpgradeIntent_PinsSubjectToAuthenticatedConsumer_ClosingBola()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/access/upgrade-intents")
        {
            Content = JsonContent.Create(new { featureId = GatedFeature, subjectId = "victim-subject" }),
        };
        request.Headers.Add("Idempotency-Key", "bola-key-1");

        var response = await _consumer.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var intents = await _entitlements.ListUpgradeIntentsAsync(null, 50);
        var recorded = Assert.Single(intents);
        Assert.Equal(_consumerId, recorded.SubjectId);
    }

    [Fact]
    public async Task Admin_MalformedIfMatch_Returns412()
    {
        var response = await PutSubscriptionAsync(_consumerId, "pro", ifMatch: "not-a-number");
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
    }

    [Fact]
    public async Task Admin_HostileJsonTypes_Return400_Not500()
    {
        var badPlan = await _admin.PutAsJsonAsync("/api/v1/admin/plans/pro",
            new { displayName = "Pro", rank = "ten", isActive = true });
        Assert.Equal(HttpStatusCode.BadRequest, badPlan.StatusCode);

        var badEntitlement = await _admin.PutAsJsonAsync($"/api/v1/admin/plans/pro/entitlements/{GatedFeature}",
            new { isIncluded = "yes" });
        Assert.Equal(HttpStatusCode.BadRequest, badEntitlement.StatusCode);

        var badQuota = await _admin.PutAsJsonAsync("/api/v1/admin/plans/pro/quotas/metric.fetches",
            new { maxLimit = "99", windowKind = "daily" });
        Assert.Equal(HttpStatusCode.BadRequest, badQuota.StatusCode);
    }

    [Fact]
    public async Task Admin_CrossPlanBoundDelete_Returns404_AndPreservesRow()
    {
        await _entitlements.UpsertPlanBoundAsync(
            "pro", "settings_max_requests_per_minute", null, null, null, 20, null, null,
            CancellationToken.None);
        var proDetail = await _entitlements.GetPlanAsync("pro");
        var boundId = Assert.Single(proDetail!.Bounds).BoundId;

        var wrongPlanDelete = await _admin.DeleteAsync($"/api/v1/admin/plans/free/bounds/{boundId}");
        Assert.Equal(HttpStatusCode.NotFound, wrongPlanDelete.StatusCode);

        var stillPresent = await _entitlements.GetPlanAsync("pro");
        Assert.Single(stillPresent!.Bounds);
    }

    [Fact]
    public async Task QuotaExceeded_WriteAsync_SetsRetryAfterBeforeBodyWrite()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero));
        var resetAt = UtcTimestamp.From(UtcInstant.From(clock.GetUtcNow().AddSeconds(120)));

        var problem = await AccessHttpProblemMapper.WriteAsync(
            context,
            new AccessVerdict.AccessQuotaExceeded(
                QuotaMetricId.From(PlainString.From("metric.fetches")),
                NonNegativeInt.From(PlainInt.From(10)),
                NonNegativeInt.From(PlainInt.From(10)),
                resetAt,
                UpgradeActionKey.From(PlainString.From("upgrade_plan")),
                AccessAuditTrail.Empty),
            clock);

        Assert.Equal(StatusCodes.Status429TooManyRequests, problem.Status);
        Assert.Equal("120", context.Response.Headers[V1ApiRoutes.Headers.RetryAfter].ToString());
    }

    private sealed class TestTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private async Task<HttpResponseMessage> PutSubscriptionAsync(
        string subjectId, string planId, string? ifMatch)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Put, $"/api/v1/admin/subjects/{subjectId}/subscription")
        {
            Content = JsonContent.Create(new { planId, status = "active" }),
        };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{ifMatch}\"");
        }

        return await _admin.SendAsync(request);
    }

    /// <summary>Test auth handler: authenticates as Administrator unless X-Test-Anonymous is set.</summary>
    private sealed class AdminTestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers.ContainsKey("X-Test-Anonymous"))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim(
                    System.Security.Claims.ClaimTypes.Role, "Administrator")],
                authenticationType: "Test");
            var ticket = new AuthenticationTicket(
                new System.Security.Claims.ClaimsPrincipal(identity), "Test");
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }

    /// <summary>Flag evaluator stub: the access module resolves flagResolver → null, so values never matter.</summary>
    private sealed class StaticFeatureFlagEvaluator : IFeatureFlagEvaluator
    {
        public FeatureSurface Surface => FeatureSurface.PlatformApi;

        public PlainBool IsEnabled(FeatureFlagKey flagKey) => PlainBool.True;

        public FlagEvaluationResult Evaluate(FeatureFlagKey flagKey) =>
            new(PlainBool.True, FlagDecisionOrigin.SafeDefault);
    }
}
