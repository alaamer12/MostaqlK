using System.Net;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MostaqlK.Admin.Api.Platform;
using MostaqlK.Admin.Persistence;
using MostaqlK.Admin.Security;
using MostaqlK.Core.Authority;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Runtime.Authority;
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// Ring 3 — /ff operator surface on an isolated <see cref="WebApplication"/>:
/// real routing, real <see cref="ApiConsumerAuthenticationHandler"/> key auth for
/// <c>GET /flags/evaluate</c>, a test auth handler standing in for the Administrator
/// cookie policy, and a real <see cref="SqliteFeatureFlagRepository"/> over a temp
/// database. Covers the consumer zero-delivery-leak matrix and the admin PATCH
/// contract: If-Match ETag → 412, Idempotency-Key replay/409, validateOnly
/// zero-write blast-radius preview, BOPLA unknown-field 400, and kill-switch
/// <c>:override</c>/<c>:clearOverride</c> authority-bus publication.
/// </summary>
public sealed class FlagsApiModuleTests : IAsyncLifetime
{
    private const string OpsFlag = "test.ff.ops_flag";
    private const string ReleaseOn = "test.ff.rel_on";
    private const string ReleaseDraft = "test.ff.rel_draft";
    private const string ReleaseOff = "test.ff.rel_off";
    private const string ParentFlag = "test.ff.parent";
    private const string ChildFlag = "test.ff.child";

    private TestDatabase _db = null!;
    private WebApplication _app = null!;
    private HttpClient _consumer = null!;
    private HttpClient _admin = null!;
    private RecordingAuditService _audit = null!;
    private SqliteFeatureFlagRepository _flags = null!;
    private InProcessAuthorityBus _bus = null!;

    public async ValueTask InitializeAsync()
    {
        _db = TestDatabase.Create(
        [
            new CoreSchemaModule(),
            new AdminIngestionSchemaModule(),
            new AdminPlatformApiSchemaModule(),
            new AdminFeatureFlagSchemaModule(),
        ]);
        var consumers = new ApiConsumerStore(_db.Factory);
        _flags = new SqliteFeatureFlagRepository(_db.Factory, TimeProvider.System);
        _audit = new RecordingAuditService();
        _bus = new InProcessAuthorityBus();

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
        builder.Services.AddSingleton(_flags);
        builder.Services.AddSingleton<IAdminAuditService>(_audit);
        builder.Services.AddSingleton<IAuthorityBus>(_bus);
        builder.Services.AddSingleton<IFeatureFlagEvaluator>(new StaticFeatureFlagEvaluator());
        builder.Services.AddSingleton(new ApiConsumerRateLimiter(TimeProvider.System));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddLogging(logging => logging.ClearProviders());

        var module = new FlagsApiModule(_flags, consumers, _bus, _audit, TimeProvider.System);
        builder.Services.AddSingleton<IPlatformApiModule>(module);
        builder.Services.AddSingleton(module);

        _app = builder.Build();
        _app.MapPlatformApiV1();
        var adminGroup = _app.MapGroup("/api/v1/admin").RequireAuthorization("Administrator");
        module.MapAdminEndpoints(adminGroup);
        await _app.StartAsync();

        await SeedFlagsAsync();

        _consumer = _app.GetTestClient();
        _admin = _app.GetTestClient();
        var key = await consumers.ProvisionAsync(
            ApiConsumerId.From(PlainString.From("flags-consumer")),
            NonEmptyString.From(PlainString.From("flags consumer")),
            new HashSet<string>(StringComparer.Ordinal) { ApiConsumerScopes.FlagsRead },
            PositiveInt.From(PlainInt.From(600)), null);
        _consumer.DefaultRequestHeaders.Add(ApiConsumerAuthentication.ApiKeyHeader, key.PlaintextKey);
    }

    public async ValueTask DisposeAsync()
    {
        _consumer.Dispose();
        _admin.Dispose();
        await _app.DisposeAsync();
        _db.Dispose();
    }

    // ---------- consumer: GET /api/v1/flags/evaluate ----------

    [Fact]
    public async Task Evaluate_DeliversOnlyDeliverableFlags()
    {
        var response = await _consumer.GetAsync("/api/v1/flags/evaluate");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var flags = doc.RootElement.GetProperty("flags");
        var names = flags.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

        Assert.Contains(OpsFlag, names);
        Assert.Contains(ReleaseOn, names);
        Assert.Contains(ParentFlag, names);
        Assert.Contains(ChildFlag, names);
        Assert.DoesNotContain(ReleaseDraft, names);
        Assert.DoesNotContain(ReleaseOff, names);
    }

    [Fact]
    public async Task Evaluate_ReturnsEtag_304_AndCacheControl()
    {
        var first = await _consumer.GetAsync("/api/v1/flags/evaluate");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var etag = first.Headers.ETag?.Tag;
        Assert.False(string.IsNullOrEmpty(etag));
        Assert.Contains("max-age=60", first.Headers.CacheControl?.ToString() ?? string.Empty);

        using var replay = new HttpRequestMessage(HttpMethod.Get, "/api/v1/flags/evaluate");
        replay.Headers.TryAddWithoutValidation("If-None-Match", etag);
        var second = await _consumer.SendAsync(replay);
        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
    }

    [Fact]
    public async Task Evaluate_RejectsUnknownSurface_AndRequiresScope()
    {
        var badSurface = await _consumer.GetAsync("/api/v1/flags/evaluate?surface=not-a-surface");
        Assert.Equal(HttpStatusCode.BadRequest, badSurface.StatusCode);

        using var anon = _app.GetTestClient();
        anon.DefaultRequestHeaders.Add("X-Test-Anonymous", "1");
        var anonymous = await anon.GetAsync("/api/v1/flags/evaluate");
        Assert.True((int)anonymous.StatusCode is 401 or 403, $"got {(int)anonymous.StatusCode}");
    }

    // ---------- admin: PATCH /api/v1/admin/flags/{key} ----------

    [Fact]
    public async Task Patch_RequiresMatchingIfMatch_Etag()
    {
        var etag = await CurrentRegistryEtagAsync();

        // Missing If-Match → 412.
        var missing = await PatchAsync(OpsFlag, """{"safeDefault":false}""", ifMatch: null);
        Assert.Equal(HttpStatusCode.PreconditionFailed, missing.StatusCode);

        // Stale If-Match → 412.
        var stale = await PatchAsync(OpsFlag, """{"safeDefault":false}""", ifMatch: "\"deadbeef\"");
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);

        // Matching If-Match → 200 and bumps row_version (ETag rotates).
        var ok = await PatchAsync(OpsFlag, """{"safeDefault":false}""", ifMatch: etag);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var newEtag = await CurrentRegistryEtagAsync();
        Assert.NotEqual(etag, newEtag, StringComparer.Ordinal);
    }

    [Fact]
    public async Task Patch_IdempotencyKey_Replays_AndConflicts()
    {
        var etag = await CurrentRegistryEtagAsync();

        using var firstRequest = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/admin/flags/{OpsFlag}")
        {
            Content = JsonContent.Create(new { description = "first write" }),
        };
        firstRequest.Headers.TryAddWithoutValidation("If-Match", etag);
        firstRequest.Headers.Add("Idempotency-Key", "patch-key-1");
        var first = await _admin.SendAsync(firstRequest);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstBody = await first.Content.ReadAsStringAsync();

        // Replay: same key + same body → verbatim response, Idempotent-Replay header.
        // If-Match must still match — the first write rotated the ETag, so re-read it.
        var etag2 = await CurrentRegistryEtagAsync();
        using var replayRequest = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/admin/flags/{OpsFlag}")
        {
            Content = JsonContent.Create(new { description = "first write" }),
        };
        replayRequest.Headers.TryAddWithoutValidation("If-Match", etag2);
        replayRequest.Headers.Add("Idempotency-Key", "patch-key-1");
        var replay = await _admin.SendAsync(replayRequest);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replay").Single());
        Assert.Equal(firstBody, await replay.Content.ReadAsStringAsync());

        // Same key + different body → fingerprint mismatch → 409.
        var etag3 = await CurrentRegistryEtagAsync();
        using var conflictRequest = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/admin/flags/{OpsFlag}")
        {
            Content = JsonContent.Create(new { description = "different write" }),
        };
        conflictRequest.Headers.TryAddWithoutValidation("If-Match", etag3);
        conflictRequest.Headers.Add("Idempotency-Key", "patch-key-1");
        var conflict = await _admin.SendAsync(conflictRequest);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task Patch_IdempotencyKey_TwentyWayRace_WritesExactlyOnce()
    {
        var etag = await CurrentRegistryEtagAsync();
        var versionBefore = (await _flags.LoadAdminStoreAsync()).DefinitionRows
            .Single(d => string.Equals(d.FlagKey.ToString(), OpsFlag, StringComparison.Ordinal)).RowVersion;

        // 20 concurrent PATCHes, same key + same body + same If-Match: exactly one
        // claim wins the write; the rest replay the stored response or collide 409.
        var requests = Enumerable.Range(0, 20).Select(_ =>
        {
            var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/admin/flags/{OpsFlag}")
            {
                Content = JsonContent.Create(new { description = "race write" }),
            };
            request.Headers.TryAddWithoutValidation("If-Match", etag);
            request.Headers.Add("Idempotency-Key", "race-key-1");
            return _admin.SendAsync(request);
        });
        var responses = await Task.WhenAll(requests);

        Assert.All(responses, r => Assert.True(
            r.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict,
            $"unexpected {(int)r.StatusCode}"));
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);

        // Exactly one write landed: row_version advanced once and the stored
        // description is the race payload.
        var storeAfter = await _flags.LoadAdminStoreAsync();
        var row = storeAfter.DefinitionRows.Single(d => string.Equals(d.FlagKey.ToString(), OpsFlag, StringComparison.Ordinal));
        Assert.Equal("race write", row.Description);
        Assert.Equal(versionBefore + 1, row.RowVersion);
    }

    [Fact]
    public async Task Patch_ValidateOnly_ReturnsBlastRadius_WithZeroWrites()
    {
        var etag = await CurrentRegistryEtagAsync();
        var before = await CurrentRegistryEtagAsync();

        var response = await PatchAsync(ParentFlag, """{"status":"off","validateOnly":true}""", etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("true", response.Headers.GetValues("X-Validate-Only").Single());
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        // Blast radius must name the flag and its descendant.
        var text = root.GetRawText();
        Assert.Contains(ParentFlag, text);
        Assert.Contains(ChildFlag, text);

        // Zero writes: registry ETag and stored status are untouched.
        Assert.Equal(before, await CurrentRegistryEtagAsync());
        var store = await _flags.LoadAdminStoreAsync();
        Assert.Equal(FlagStatus.On,
            store.Definitions[FeatureFlagKey.From(PlainString.From(ParentFlag))].Status);
        Assert.Contains(_audit.Entries, e =>
            string.Equals(e.Action, "flags.patch.validateOnly", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Patch_UnknownField_AndBadStatus_Return400()
    {
        var etag = await CurrentRegistryEtagAsync();

        var unknown = await PatchAsync(OpsFlag, """{"owner":"mallory"}""", etag);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        var badStatus = await PatchAsync(OpsFlag, """{"status":"maybe"}""", etag);
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);
    }

    [Fact]
    public async Task Patch_UnknownFlagKey_Returns404()
    {
        var etag = await CurrentRegistryEtagAsync();
        var response = await PatchAsync("test.ff.never_registered", """{"safeDefault":false}""", etag);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- admin: :override / :clearOverride kill switch ----------

    [Fact]
    public async Task Override_PublishesAuthoritySignal_AndClearRemovesIt()
    {
        FeatureFlagOverridden? seen = null;
        FeatureFlagOverrideCleared? cleared = null;
        using var sub1 = _bus.Subscribe<FeatureFlagOverridden>(e => seen = e.Signal);
        using var sub2 = _bus.Subscribe<FeatureFlagOverrideCleared>(e => cleared = e.Signal);

        var enabled = await PostVerbAsync($"/api/v1/admin/flags/{OpsFlag}:override",
            """{"enabled":true,"reason":"drill"}""");
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        Assert.Equal(OpsFlag, seen?.Flag.ToString());
        Assert.True(seen?.IsEnabled.Value);

        var disabled = await PostVerbAsync($"/api/v1/admin/flags/{OpsFlag}:override",
            """{"enabled":false,"reason":"drill-off"}""");
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        Assert.False(seen?.IsEnabled.Value);

        var clear = await PostVerbAsync($"/api/v1/admin/flags/{OpsFlag}:clearOverride", """{}""");
        Assert.Equal(HttpStatusCode.OK, clear.StatusCode);
        Assert.Equal(OpsFlag, cleared?.Flag.ToString());
    }

    // ---------- helpers ----------

    private async Task SeedFlagsAsync()
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var rows = new (string Key, string Type, string Status, string? Parent)[]
        {
            (OpsFlag, "ops", "on", null),
            (ReleaseOn, "release", "on", null),
            (ReleaseDraft, "release", "draft", null),
            (ReleaseOff, "release", "off", null),
            (ParentFlag, "ops", "on", null),
            (ChildFlag, "ops", "on", ParentFlag),
        };
        await using var connection = _db.Factory.CreateConnection();
        await connection.OpenAsync();
        foreach (var (key, type, status, parent) in rows)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO ff_definitions
                    (flag_key, type, mode, status, parent_key, owner, safe_default,
                     review_by_utc, cleanup_ticket, description, updated_at_utc)
                VALUES ($key, $type, 'soft_gate', $status, $parent, 'flags-tests', 1,
                        '2027-01-01T00:00:00.0000000+00:00', NULL, 'seed', $now);
                """;
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$type", type);
            command.Parameters.AddWithValue("$status", status);
            command.Parameters.AddWithValue("$parent", (object?)parent ?? DBNull.Value);
            command.Parameters.AddWithValue("$now", now);
            await command.ExecuteNonQueryAsync();
        }
    }

    private async Task<string> CurrentRegistryEtagAsync()
    {
        var store = await _flags.LoadAdminStoreAsync();
        return $"\"{SqliteFeatureFlagRepository.AdminEtag(store)}\"";
    }

    private Task<HttpResponseMessage> PatchAsync(string key, string json, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/admin/flags/{key}")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return _admin.SendAsync(request);
    }

    private Task<HttpResponseMessage> PostVerbAsync(string path, string json)
    {
        return _admin.PostAsync(path, new StringContent(json, System.Text.Encoding.UTF8, "application/json"));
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

    /// <summary>Flag evaluator stub: the consumer chokepoint only needs platform.api_v1 = on.</summary>
    private sealed class StaticFeatureFlagEvaluator : IFeatureFlagEvaluator
    {
        public FeatureSurface Surface => FeatureSurface.PlatformApi;

        public PlainBool IsEnabled(FeatureFlagKey flagKey) => PlainBool.True;

        public FlagEvaluationResult Evaluate(FeatureFlagKey flagKey) =>
            new(PlainBool.True, FlagDecisionOrigin.SafeDefault);
    }
}
