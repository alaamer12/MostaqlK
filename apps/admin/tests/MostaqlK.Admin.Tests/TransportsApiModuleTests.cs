using System.Net;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MostaqlK.Admin.Api.Platform;
using MostaqlK.Admin.Persistence;
using MostaqlK.Admin.Security;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Transport;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// Ring 3 — <see cref="TransportsApiModule"/> hostile surface on an isolated
/// <see cref="WebApplication"/>: real routing + real <see cref="ApiConsumerStore"/>
/// idempotency + real <see cref="SqliteTransportLadderStateStore"/>, with a test
/// auth handler standing in for the Administrator cookie policy.
/// </summary>
public sealed class TransportsApiModuleTests : IAsyncLifetime
{
    private TestDatabase _db = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private RecordingAuditService _audit = null!;
    private SqliteTransportLadderStateStore _store = null!;

    public async ValueTask InitializeAsync()
    {
        _db = TestDatabase.Create(
        [
            new CoreSchemaModule(),
            new TransportStateSchemaModule(),
            new AdminIngestionSchemaModule(),
            new AdminPlatformApiSchemaModule(),
        ]);
        _store = new SqliteTransportLadderStateStore(_db.Factory);
        _audit = new RecordingAuditService();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication("Test")
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { });
        builder.Services.AddAuthorization(options => options.AddPolicy(
            "Administrator", policy => policy.RequireRole("Administrator")));
        builder.Services.AddSingleton(new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]));
        builder.Services.AddSingleton<ITransportLadderStateStore>(_store);
        builder.Services.AddSingleton(new ApiConsumerStore(_db.Factory));
        builder.Services.AddSingleton<IAdminAuditService>(_audit);
        builder.Services.AddSingleton<ICffiHttpEngine>(UnavailableCffiHttpEngine.Instance);
        builder.Services.AddLogging(logging => logging.ClearProviders());

        _app = builder.Build();
        _app.MapAdminTransportEndpoints();
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        _db.Dispose();
    }

    [Fact]
    public async Task Anonymous_caller_is_denied()
    {
        using var anon = _app.GetTestClient();
        anon.DefaultRequestHeaders.Add("X-Test-Anonymous", "1");

        var response = await anon.GetAsync("/api/v1/admin/transports");
        using var postRequest = new HttpRequestMessage(
            HttpMethod.Post, "/api/v1/admin/transports/mostaql:resetLadder")
        {
            Content = JsonContent.Create(new { }),
        };
        postRequest.Headers.Add("Idempotency-Key", "anon-key");
        var post = await anon.SendAsync(postRequest);

        Assert.True((int)response.StatusCode is 401 or 403, $"GET returned {(int)response.StatusCode}");
        Assert.True((int)post.StatusCode is 401 or 403, $"POST returned {(int)post.StatusCode}");
    }

    [Fact]
    public async Task List_returns_declared_tiers_state_and_engine_availability()
    {
        var response = await _client.GetAsync("/api/v1/admin/transports");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var transports = doc.RootElement.GetProperty("transports").EnumerateArray().ToArray();
        Assert.Equal(2, transports.Length);

        var mostaql = transports.Single(t =>
            string.Equals(t.GetProperty("sourceId").GetString(), "mostaql", StringComparison.Ordinal));
        Assert.Equal("requests", mostaql.GetProperty("declaredTier").GetString());
        Assert.True(mostaql.GetProperty("registered").GetBoolean());
        Assert.False(mostaql.GetProperty("cffiAvailable").GetBoolean());

        var nafezly = transports.Single(t =>
            string.Equals(t.GetProperty("sourceId").GetString(), "nafezly", StringComparison.Ordinal));
        Assert.Equal("auto", nafezly.GetProperty("declaredTier").GetString());
    }

    [Fact]
    public async Task Reset_requires_idempotency_key_and_valid_source()
    {
        var noKey = await _client.PostAsync(
            "/api/v1/admin/transports/mostaql:resetLadder", JsonContent.Create(new { }));
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);

        var badSource = await PostResetAsync("NOT A SOURCE!!", "key-1", new { });
        Assert.Equal(HttpStatusCode.BadRequest, badSource.StatusCode);

        var unknown = await PostResetAsync("ghostsource", "key-2", new { });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Validate_only_previews_without_writing_state_or_audit()
    {
        await SeedCffiStateAsync();
        var before = await _store.GetAsync(SourceId.Mostaql, CancellationToken.None);
        Assert.Equal(EffectiveTransportTier.Cffi, before!.ActiveTier);

        var response = await PostResetAsync("mostaql", "preview-key", new { validateOnly = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("validateOnly").GetBoolean());
        Assert.Equal("cffi", doc.RootElement.GetProperty("current")
            .GetProperty("activeTier").GetString());

        var after = await _store.GetAsync(SourceId.Mostaql, CancellationToken.None);
        Assert.Equal(EffectiveTransportTier.Cffi, after!.ActiveTier); // untouched
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task Reset_writes_once_replays_verbatim_and_conflicts_on_fingerprint_change()
    {
        await SeedCffiStateAsync();

        var first = await PostResetAsync("mostaql", "reset-key", new { });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstBody = await first.Content.ReadAsStringAsync();
        Assert.Contains("\"reset\":true", firstBody.Replace(" ", ""));

        var after = await _store.GetAsync(SourceId.Mostaql, CancellationToken.None);
        Assert.Null(after); // row deleted by reset
        Assert.Single(_audit.Entries);
        Assert.Equal("transport.reset_ladder", _audit.Entries.First().Action);

        // Same key + same body → stored response replayed, no second audit write.
        var replay = await PostResetAsync("mostaql", "reset-key", new { });
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replay").Single());
        Assert.Equal(firstBody, await replay.Content.ReadAsStringAsync());
        Assert.Single(_audit.Entries);

        // Same key + different body → fingerprint mismatch → 409.
        var conflict = await PostResetAsync("mostaql", "reset-key", new { validateOnly = false });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    private async Task SeedCffiStateAsync()
    {
        var now = UtcInstant.Now();
        await _store.RecordOutcomeAsync(SourceId.Mostaql, null,
            TransportSignalKind.TlsOrWafBlocked, PlainBool.False, now, CancellationToken.None);
        await _store.RecordOutcomeAsync(SourceId.Mostaql, null,
            TransportSignalKind.TlsOrWafBlocked, PlainBool.False, now, CancellationToken.None);
    }

    private async Task<HttpResponseMessage> PostResetAsync(string sourceId, string key, object body)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"/api/v1/admin/transports/{sourceId}:resetLadder")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("Idempotency-Key", key);
        return await _client.SendAsync(request);
    }

    /// <summary>Test auth handler: authenticates as Administrator unless X-Test-Anonymous is set.</summary>
    private sealed class TestAuthHandler(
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
}
