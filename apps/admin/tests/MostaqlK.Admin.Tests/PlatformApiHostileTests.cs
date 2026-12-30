using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MostaqlK.Admin.Api.Platform;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using Xunit;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// Shared host for the H-suite: ONE WebApplicationFactory for the whole class so
/// Hangfire's process-static log provider is initialized and disposed exactly once
/// (per-test factories poisoned parallel Hangfire tests via the static provider).
/// </summary>
public sealed class PlatformApiHostileFixture : IAsyncLifetime
{
    public string Root { get; } = Path.Combine(
        Path.GetTempPath(), "mostaqlk-api-hostile-" + Guid.NewGuid().ToString("N"));

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public HttpClient Client { get; private set; } = null!;
    public string FullKey { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "settings.json"),
            """{"global:settings_is_polling_active":false,"global:settings_disabled_platforms":"mostaql,nafezly"}""");
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Admin:DataRoot", Root);
            // Bootstrap credentials are required: without them the host runs
            // health-only mode and never installs the admin schema modules.
            builder.UseSetting("ADMIN_EMAIL", AccountGenerator.AdminEmail.Value);
            builder.UseSetting("ADMIN_PASSWORD", "Hostile-Test-Password-1");
            builder.ConfigureTestServices(RemoveSlowHostedServices);
        });
        Client = Factory.CreateClient(); // starts host → migrations install api_* schema

        FullKey = (await Store().ProvisionAsync(
            ApiConsumerId.From(PlainString.From("hostile-full")),
            NonEmptyString.From(PlainString.From("hostile full")),
            new HashSet<string>(StringComparer.Ordinal)
            {
                ApiConsumerScopes.ProjectsRead, ApiConsumerScopes.SourcesRead,
            },
            PositiveInt.From(PlainInt.From(600)), null)).PlaintextKey;
    }

    public ApiConsumerStore Store() => new(
        new SqliteConnectionFactory(
            FilePathBrand.From(PlainString.From(Path.Combine(Root, "admin_live.db"))),
            ensureSchema: false));

    private static readonly Microsoft.Extensions.Logging.ILoggerFactory SurrogateLoggerFactory =
        Microsoft.Extensions.Logging.LoggerFactory.Create(_ => { });

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        Factory.Dispose();
        // AddHangfire bridges Hangfire's process-static LogProvider to this host's
        // LoggerFactory; disposing the host leaves the static provider pointing at a
        // disposed factory, crashing any later Hangfire storage use in this test
        // process (HangfireExecutionTests). Re-seat it on a surrogate that outlives us.
        global::Hangfire.Logging.LogProvider.SetCurrentLogProvider(
            new global::Hangfire.AspNetCore.AspNetCoreLogProvider(SurrogateLoggerFactory));
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>
    /// Drops hosted services whose shutdown paths stall WebApplicationFactory dispose:
    /// Hangfire's background-job server (15s dispatcher timeout → OperationCanceledException)
    /// and the ingestion worker (15s lease checkpoint). Neither is needed to exercise the
    /// Platform API — endpoints read the migrated schema directly.
    /// </summary>
    private static void RemoveSlowHostedServices(IServiceCollection services)
    {
        var slow = services
            .Where(d => d.ServiceType == typeof(IHostedService) && IsSlowHostedService(d))
            .ToList();
        foreach (var descriptor in slow)
        {
            services.Remove(descriptor);
        }
    }

    private static bool IsSlowHostedService(ServiceDescriptor descriptor)
    {
        static bool NameMatches(Type? type) =>
            type is not null
            && (type.Name.Contains("BackgroundJobServer", StringComparison.Ordinal)
                || type.Name.Contains("IngestionBackgroundService", StringComparison.Ordinal));

        return NameMatches(descriptor.ImplementationType)
            || NameMatches(descriptor.ImplementationInstance?.GetType())
            || (descriptor.ImplementationFactory?.Method.ReturnType is { } factoryType
                && NameMatches(factoryType));
    }
}

/// <summary>
/// H-suite hostile coverage for Platform API v1 against a real host + real
/// <c>admin_live.db</c>: authN/authZ matrix, injection-shaped inputs, rate limiting,
/// revocation, feature-flag kill switch, and id/route abuse. Zero mocks — the
/// WebApplicationFactory host runs the production pipeline end to end.
/// </summary>
public sealed class PlatformApiHostileTests(PlatformApiHostileFixture fixture)
    : IClassFixture<PlatformApiHostileFixture>
{
    private HttpClient Client => fixture.Client;

    private HttpRequestMessage Authed(HttpMethod method, string url, string? key = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("X-Api-Key", key ?? fixture.FullKey);
        return request;
    }

    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    // ---------- H-auth: authentication & authorization ----------

    [Fact]
    public async Task Auth_MissingGarbageAndRevokedKeys_AllRejected()
    {
        // No key at all.
        var anonymous = await Client.GetAsync("/api/v1/sources");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        // Garbage key — fast-rejected before DB.
        var garbage = Authed(HttpMethod.Get, "/api/v1/sources", "mk_not-a-real-key");
        var garbageResponse = await Client.SendAsync(garbage);
        Assert.Equal(HttpStatusCode.Unauthorized, garbageResponse.StatusCode);

        // Revoked consumer (own id — tests share the host).
        var revokedKey = (await fixture.Store().ProvisionAsync(
            ApiConsumerId.From(PlainString.From("hostile-revoked")),
            NonEmptyString.From(PlainString.From("revoked consumer")),
            new HashSet<string>(StringComparer.Ordinal) { ApiConsumerScopes.SourcesRead },
            PositiveInt.From(PlainInt.From(600)), null)).PlaintextKey;
        await fixture.Store().RevokeAsync(ApiConsumerId.From(PlainString.From("hostile-revoked")));

        var revoked = Authed(HttpMethod.Get, "/api/v1/sources", revokedKey);
        var revokedResponse = await Client.SendAsync(revoked);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedResponse.StatusCode);
    }

    [Fact]
    public async Task Auth_ScopeIsolation_ProjectsRequiresProjectsRead()
    {
        // sources:read-only consumer: sources+categories pass, projects+skills denied 403.
        var sourcesOnlyKey = (await fixture.Store().ProvisionAsync(
            ApiConsumerId.From(PlainString.From("hostile-scope-src")),
            NonEmptyString.From(PlainString.From("scope isolation")),
            new HashSet<string>(StringComparer.Ordinal) { ApiConsumerScopes.SourcesRead },
            PositiveInt.From(PlainInt.From(600)), null)).PlaintextKey;

        var sources = Authed(HttpMethod.Get, "/api/v1/sources", sourcesOnlyKey);
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(sources)).StatusCode);

        var categories = Authed(HttpMethod.Get, "/api/v1/categories", sourcesOnlyKey);
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(categories)).StatusCode);

        var projects = Authed(HttpMethod.Get, "/api/v1/projects", sourcesOnlyKey);
        var denied = await Client.SendAsync(projects);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var problem = await ReadProblemAsync(denied);
        Assert.Equal("API-003", problem.GetProperty("code").GetString());

        var skills = Authed(HttpMethod.Get, "/api/v1/skills", sourcesOnlyKey);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client.SendAsync(skills)).StatusCode);
    }

    // ---------- H-input: hostile query shapes ----------

    [Fact]
    public async Task Input_MaxPageSizeBounds_Enforced()
    {
        foreach (var bad in new[] { "0", "-1", "101", "abc", "1.5" })
        {
            var response = await Client.SendAsync(Authed(HttpMethod.Get, $"/api/v1/projects?maxPageSize={bad}"));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var ok = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/projects?maxPageSize=100"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Input_TamperedPageToken_Rejected()
    {
        var response = await Client.SendAsync(
            Authed(HttpMethod.Get, "/api/v1/projects?pageToken=AAAA-forged-token"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadProblemAsync(response);
        Assert.Equal("API-005", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Input_FilterInjectionAndUnknownFields_Rejected()
    {
        var injection = Uri.EscapeDataString("sourceId = \"x' OR '1'='1\" AND 1=1--");
        var response = await Client.SendAsync(
            Authed(HttpMethod.Get, $"/api/v1/projects?filter={injection}"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var unknown = Uri.EscapeDataString("passwordHash = \"x\"");
        var unknownResponse = await Client.SendAsync(
            Authed(HttpMethod.Get, $"/api/v1/projects?filter={unknown}"));
        Assert.Equal(HttpStatusCode.BadRequest, unknownResponse.StatusCode);
        var problem = await ReadProblemAsync(unknownResponse);
        Assert.Equal("API-004", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Input_FieldMaskBracketSyntax_Rejected()
    {
        var response = await Client.SendAsync(
            Authed(HttpMethod.Get, "/api/v1/projects?fieldMask=results[0].title"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Input_DuplicateSingleValueQueryParam_Rejected400()
    {
        var response = await Client.SendAsync(
            Authed(HttpMethod.Get, "/api/v1/projects?maxPageSize=10&maxPageSize=20"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadProblemAsync(response);
        Assert.Equal("API-004", problem.GetProperty("code").GetString());
    }

    [Fact]
    public void HermeticFilterParser_BudgetBindsAsReal_NormalizesDigitsAndUtc()
    {
        Assert.True(HermeticFilterParser.TryCompile(
            "budgetMin >= ١٥٠.٥ AND publishedAtUtc >= 2026-12-01T02:00:00+02:00",
            out var whereSql, out var parameters, out var errors),
            string.Join(", ", errors.Select(e => e.Detail)));

        Assert.Contains("CAST(f.budget_min AS REAL)", whereSql);
        Assert.IsType<double>(parameters[0].Value);
        Assert.Equal(150.5, (double)parameters[0].Value);
        Assert.Equal("2026-12-01T00:00:00.0000000+00:00", parameters[1].Value);

        // Non-NFC filter rejected directly by parser as well.
        Assert.False(HermeticFilterParser.TryCompile(
            "sourceId=mostaql\u0301", out _, out _, out var nfcErrors));
        Assert.Contains(nfcErrors, e => e.Reason == "non_nfc");
    }

    [Fact]
    public async Task Input_NonNfcQuery_Rejected()
    {
        // "é" as e + combining acute (NFD) — must be rejected, never silently normalized.
        var nfd = "filter=" + Uri.EscapeDataString("sourceId=mostaql\u0301");
        var response = await Client.SendAsync(Authed(HttpMethod.Get, $"/api/v1/projects?{nfd}"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Input_ProjectIdChecksumAndAbsence()
    {
        // Malformed id → API-007.
        var bad = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/projects/!!!not-an-id!!!"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("API-007", (await ReadProblemAsync(bad)).GetProperty("code").GetString());

        // Valid checksum, absent row → API-008 404.
        var absentId = CrockfordBase32Id.Encode(987654321L);
        var missing = await Client.SendAsync(Authed(HttpMethod.Get, $"/api/v1/projects/{absentId}"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("API-008", (await ReadProblemAsync(missing)).GetProperty("code").GetString());
    }

    [Fact]
    public void CrockfordBase32Id_RoundTripsAll37ChecksumRemainders()
    {
        // Previously Normalize() mapped I/L->1 and O->0 across index 12 (the Mod-37 checksum char),
        // corrupting 3/37 (~8.1%) of valid encoded IDs (including remainders 18='I', 21='L', 24='O').
        var seenRemainders = new HashSet<char>();
        for (long value = 0; seenRemainders.Count < CrockfordBase32Id.ChecksumAlphabet.Length && value < 10_000; value++)
        {
            var encoded = CrockfordBase32Id.Encode(value);
            seenRemainders.Add(encoded[^1]);
            Assert.True(CrockfordBase32Id.TryDecode(PlainString.From(encoded), out var decoded),
                $"Failed to decode '{encoded}' (checksum='{encoded[^1]}', value={value})");
            Assert.Equal(value, decoded);
            // Lowercase + dashes must also round-trip cleanly.
            var formatted = $"{encoded[..4]}-{encoded[4..8]}-{encoded[8..]}".ToLowerInvariant();
            Assert.True(CrockfordBase32Id.TryDecode(PlainString.From(formatted), out var decodedFormatted),
                $"Failed to decode formatted '{formatted}' (value={value})");
            Assert.Equal(value, decodedFormatted);
        }

        Assert.Equal(CrockfordBase32Id.ChecksumAlphabet.Length, seenRemainders.Count);
    }

    // ---------- H-rate: per-consumer throttle ----------

    [Fact]
    public async Task RateLimit_PerConsumer_429WithRetryAfter()
    {
        var limited = (await fixture.Store().ProvisionAsync(
            ApiConsumerId.From(PlainString.From("hostile-ratelimit")),
            NonEmptyString.From(PlainString.From("rate limited")),
            new HashSet<string>(StringComparer.Ordinal) { ApiConsumerScopes.SourcesRead },
            PositiveInt.From(PlainInt.From(2)), null)).PlaintextKey;

        // rpm=2: third request inside the window must 429.
        for (var i = 0; i < 2; i++)
        {
            var ok = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/sources", limited));
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        var throttled = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/sources", limited));
        Assert.Equal((HttpStatusCode)429, throttled.StatusCode);
        Assert.True(int.TryParse(throttled.Headers.GetValues("Retry-After").FirstOrDefault(),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out var retry)
            && retry > 0);
        var problem = await ReadProblemAsync(throttled);
        Assert.Equal("API-010", problem.GetProperty("code").GetString());
    }

    // ---------- H-flag: kill switch ----------

    [Fact]
    public async Task FlagOff_PlatformApiV1_Returns404Problem()
    {
        // The evaluator reads the env override per request — no second host needed.
        const string env = "MOSTAQLK_FF_PLATFORM_API_V1";
        var previous = Environment.GetEnvironmentVariable(env);
        Environment.SetEnvironmentVariable(env, "false");
        try
        {
            var response = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/sources"));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            var problem = await ReadProblemAsync(response);
            Assert.Equal("API-008", problem.GetProperty("code").GetString());
        }
        finally
        {
            Environment.SetEnvironmentVariable(env, previous);
        }
    }

    // ---------- H-shape: happy-path wire sanity under auth ----------

    [Fact]
    public async Task HappyPath_EmptyFeed_TerminatesAndSourcesDiscoverable()
    {
        var projects = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/projects"));
        Assert.Equal(HttpStatusCode.OK, projects.StatusCode);
        using var doc = JsonDocument.Parse(await projects.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        Assert.True(root.GetProperty("nextPageToken").GetString() is { Length: 0 } or null);

        var sources = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/sources"));
        Assert.Equal(HttpStatusCode.OK, sources.StatusCode);
        using var sourcesDoc = JsonDocument.Parse(await sources.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Array, sourcesDoc.RootElement.GetProperty("sources").ValueKind);
    }

    // ---------- H-queries: saved-search registration ----------

    private static string MostaqlProjectsUrl => UrlFixtureGenerator.MostaqlProjectsUrl;

    private async Task<string> ProvisionQueriesKeyAsync(string consumerId)
    {
        return (await fixture.Store().ProvisionAsync(
            ApiConsumerId.From(PlainString.From(consumerId)),
            NonEmptyString.From(PlainString.From($"queries consumer {consumerId}")),
            new HashSet<string>(StringComparer.Ordinal) { ApiConsumerScopes.QueriesWrite },
            PositiveInt.From(PlainInt.From(600)), null)).PlaintextKey;
    }

    private static HttpRequestMessage PostJson(string url, string key, string json)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Api-Key", key);
        return request;
    }

    [Fact]
    public async Task Queries_Unauthenticated_AndScopeIsolation()
    {
        var anonymous = await Client.SendAsync(
            PostJson("/api/v1/queries", "irrelevant", """{"text":"category=design"}"""));
        // anonymous carries a garbage key → 401 before scope is even evaluated.
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        // Read-only consumer (fixture FullKey: projects:read + sources:read) → 403 API-003.
        var denied = await Client.SendAsync(PostJson(
            "/api/v1/queries", fixture.FullKey, """{"text":"category=design","sourceId":"mostaql"}"""));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var problem = await ReadProblemAsync(denied);
        Assert.Equal("API-003", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Queries_InvalidShapes_RejectedBeforeAnyFetch()
    {
        var key = await ProvisionQueriesKeyAsync("hostile-queries-shape");

        foreach (var (name, body) in new (string, string)[]
        {
            ("empty text", """{"text":"  "}"""),
            ("missing text", """{"sourceId":"mostaql"}"""),
            ("foreign host", $$"""{"text":"{{UrlFixtureGenerator.ExampleInvalidUrl}}?x=1"}"""),
            ("bare query no source", """{"text":"category=design"}"""),
            ("unknown source", """{"text":"category=design","sourceId":"freelancer"}"""),
            ("non-http scheme", $$"""{"text":"{{UrlFixtureGenerator.MostaqlBaseUrl.Replace("https", "ftp")}}/x?a=b","sourceId":"mostaql"}"""),
            ("url source mismatch", $$"""{"text":"{{MostaqlProjectsUrl}}?category=design","sourceId":"nafezly"}"""),
            ("url no query", $$"""{"text":"{{MostaqlProjectsUrl}}"}"""),
            ("not json", """this is not json"""),
        })
        {
            var response = await Client.SendAsync(PostJson("/api/v1/queries", key, body));
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest,
                $"{name}: expected 400, got {(int)response.StatusCode}");
            var problem = await ReadProblemAsync(response);
            Assert.Equal("API-004", problem.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Queries_PlatformsDisabled_ValidShape_ReturnsQueryRejected()
    {
        // The fixture disables mostaql+nafezly — a well-formed query passes canonicalization
        // and gets an immediate 202 while the off-request ping runs; the ping fails closed
        // (source disabled) and the coordinator's refused cache turns the NEXT poll into
        // API-016. Never store an unvalidated query as active.
        var key = await ProvisionQueriesKeyAsync("hostile-queries-disabled");
        var body = $$"""{"text":"{{MostaqlProjectsUrl}}?category=development&sort=latest"}""";

        HttpResponseMessage? response = null;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            response = await Client.SendAsync(PostJson("/api/v1/queries", key, body));
            if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
            {
                break;
            }

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            await Task.Delay(250);
        }

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response!.StatusCode);
        var problem = await ReadProblemAsync(response);
        Assert.Equal("API-016", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task QuerySubscribers_ScopeAndDeltaValidation()
    {
        var key = await ProvisionQueriesKeyAsync("hostile-queries-delta");

        // Read-only consumer denied.
        var denied = await Client.SendAsync(PostJson(
            "/api/v1/queries/q1/subscribers", fixture.FullKey, """{"delta":1}"""));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        // delta=0 and oversized deltas are contract violations.
        foreach (var delta in new[] { "0", "101", "-101", "\"one\"" })
        {
            var response = await Client.SendAsync(PostJson(
                "/api/v1/queries/q1/subscribers", key, $$"""{"delta":{{delta}}}"""));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        // Unknown query id → API-008.
        var missing = await Client.SendAsync(PostJson(
            "/api/v1/queries/no-such-query/subscribers", key, """{"delta":1}"""));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var problem = await ReadProblemAsync(missing);
        Assert.Equal("API-008", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task QueryProjects_ScopeIsolation_AndUnknownQuery()
    {
        // queries:write alone does NOT imply projects:read — the feed stays scope-bound.
        var writeOnly = await ProvisionQueriesKeyAsync("hostile-query-feed-scope");
        var denied = await Client.SendAsync(Authed(HttpMethod.Get,
            "/api/v1/queries/q1/projects", writeOnly));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var deniedProblem = await ReadProblemAsync(denied);
        Assert.Equal("API-003", deniedProblem.GetProperty("code").GetString());

        // projects:read consumer, unknown query id → API-008 (not an empty page — the
        // consumer must be able to tell "no such search" from "search with no hits").
        var missing = await Client.SendAsync(Authed(HttpMethod.Get,
            "/api/v1/queries/no-such-query/projects"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var problem = await ReadProblemAsync(missing);
        Assert.Equal("API-008", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Input_OversizedMutatingBody_Rejected413()
    {
        // API-011 (contract §5.8): a declared Content-Length beyond the cap is rejected by the
        // shared request filter before routing reaches the handler — transport-level, so it
        // fires even for a key that would fail the endpoint's own scope check.
        var oversized = new string('x', (int)V1ApiRoutes.MaxMutatingBodyBytes);
        var body = $$"""{"text":"{{oversized}}"}""";
        var response = await Client.SendAsync(PostJson("/api/v1/queries", fixture.FullKey, body));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        var problem = await ReadProblemAsync(response);
        Assert.Equal("API-011", problem.GetProperty("code").GetString());
    }

    // ---------- /ff Ring 3: consumer evaluate + admin boundary ----------

    private async Task<string> ProvisionFlagsKeyAsync(string consumerId)
    {
        return (await fixture.Store().ProvisionAsync(
            ApiConsumerId.From(PlainString.From(consumerId)),
            NonEmptyString.From(PlainString.From("flags consumer")),
            new HashSet<string>(StringComparer.Ordinal) { ApiConsumerScopes.FlagsRead },
            PositiveInt.From(PlainInt.From(600)), null)).PlaintextKey;
    }

    /// <summary>
    /// Seeds <c>ff_definitions</c> rows directly — the host boots with an empty flag
    /// authority, so the leak matrix needs known draft/off/on states to prove against.
    /// </summary>
    private async Task SeedFlagDefinitionsAsync()
    {
        var dbPath = Path.Combine(fixture.Root, "admin_live.db");
        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();
        var now = DateTimeOffset.UtcNow.ToString("O");
        var rows = new[]
        {
            ("test.ff.ops_on", "ops", "on"),
            ("test.ff.rel_draft", "release", "draft"),
            ("test.ff.rel_off", "release", "off"),
            ("test.ff.rel_rollout", "release", "rolling_out"),
        };
        foreach (var (key, type, status) in rows)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT OR REPLACE INTO ff_definitions
                    (flag_key, type, mode, status, parent_key, owner, safe_default,
                     review_by_utc, cleanup_ticket, description, updated_at_utc)
                VALUES ($key, $type, 'soft_gate', $status, NULL, 'hostile-tests', 1,
                        '2027-01-01T00:00:00.0000000+00:00', NULL, 'hostile seed', $now);
                """;
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$type", type);
            command.Parameters.AddWithValue("$status", status);
            command.Parameters.AddWithValue("$now", now);
            await command.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task FlagsEvaluate_RequiresFlagsReadScope()
    {
        // FullKey carries projects:read+sources:read only — flags:read is a separate scope.
        var denied = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/flags/evaluate"));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var flagsKey = await ProvisionFlagsKeyAsync("hostile-flags-read");
        var allowed = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/flags/evaluate", flagsKey));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task FlagsEvaluate_ZeroDeliveryLeak_DraftAndOffNeverDelivered()
    {
        await SeedFlagDefinitionsAsync();
        var flagsKey = await ProvisionFlagsKeyAsync("hostile-flags-leak");

        var response = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/flags/evaluate", flagsKey));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var flags = doc.RootElement.GetProperty("flags");
        var delivered = flags.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

        // Deliverable: ops flags always; release flags only while on/rolling_out.
        Assert.Contains("test.ff.ops_on", delivered);
        Assert.Contains("test.ff.rel_rollout", delivered);
        // Hidden: draft + off release flags must be indistinguishable from nonexistent.
        Assert.DoesNotContain("test.ff.rel_draft", delivered);
        Assert.DoesNotContain("test.ff.rel_off", delivered);
        // Admin seeds the registered catalog flags at startup (W3.1); ensure no unregistered keys leak.
        var catalogKeys = MostaqlK.Admin.FeatureFlags.AdminFlags.Catalog.Definitions
            .Select(d => d.Key.ToString())
            .ToHashSet(StringComparer.Ordinal);
        Assert.All(delivered, key => Assert.True(
            key.StartsWith("test.ff.", StringComparison.Ordinal) || catalogKeys.Contains(key),
            $"Unexpected delivered flag key '{key}'"));
    }

    [Fact]
    public async Task FlagsEvaluate_ETag_304_And_InvalidSurface_400()
    {
        var flagsKey = await ProvisionFlagsKeyAsync("hostile-flags-etag");

        var first = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/flags/evaluate", flagsKey));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var etag = first.Headers.ETag?.ToString();
        Assert.False(string.IsNullOrEmpty(etag));

        var conditional = Authed(HttpMethod.Get, "/api/v1/flags/evaluate", flagsKey);
        conditional.Headers.TryAddWithoutValidation("If-None-Match", etag);
        var notModified = await Client.SendAsync(conditional);
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);

        var badSurface = await Client.SendAsync(Authed(
            HttpMethod.Get, "/api/v1/flags/evaluate?surface=not-a-surface", flagsKey));
        Assert.Equal(HttpStatusCode.BadRequest, badSurface.StatusCode);
        var problem = await ReadProblemAsync(badSurface);
        Assert.Equal("API-004", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task FlagOff_404_IsByteIdentical_ToUnknownRoute()
    {
        // /ff non-negotiable: an OFF surface must be indistinguishable from a route
        // that never existed — same status, same problem body, same content type.
        // Baseline is an unknown /api/v1 route while the flag is ON (status-code-pages
        // 404); the kill-switch must produce the identical bytes, not a flavored 404.
        var unknown = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/never-existed-route"));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        var unknownBody = await unknown.Content.ReadAsStringAsync();
        var unknownContentType = unknown.Content.Headers.ContentType?.ToString();

        const string env = "MOSTAQLK_FF_PLATFORM_API_V1";
        var previous = Environment.GetEnvironmentVariable(env);
        Environment.SetEnvironmentVariable(env, "false");
        try
        {
            var flagOff = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/projects"));
            Assert.Equal(HttpStatusCode.NotFound, flagOff.StatusCode);
            var flagOffBody = await flagOff.Content.ReadAsStringAsync();

            // Byte-identity modulo the two per-request fields every problem carries:
            // `instance` echoes the request path and `traceId` is a fresh GUID — an
            // attacker must not be able to distinguish OFF-surface from no-route by
            // any other byte.
            static JsonElement Normalize(string body)
            {
                using var doc = JsonDocument.Parse(body);
                var clone = doc.RootElement.Clone();
                var dict = clone.EnumerateObject()
                    .Where(p => p.Name is not ("instance" or "traceId"))
                    .ToDictionary(p => p.Name, p => p.Value.GetRawText(), StringComparer.Ordinal);
                return JsonDocument.Parse(JsonSerializer.Serialize(dict)).RootElement.Clone();
            }

            Assert.Equal(
                Normalize(unknownBody).GetRawText(),
                Normalize(flagOffBody).GetRawText());
            Assert.Equal(unknownContentType, flagOff.Content.Headers.ContentType?.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable(env, previous);
        }
    }

    [Fact]
    public async Task AdminFlagRoutes_ConsumerKeys_NeverReachAdministratorPolicy()
    {
        // The /api/v1/admin group is cookie-Administrator only: a valid consumer key —
        // even one holding every scope — must not satisfy it.
        var allScopes = new HashSet<string>(StringComparer.Ordinal)
        {
            ApiConsumerScopes.ProjectsRead, ApiConsumerScopes.SourcesRead,
            ApiConsumerScopes.QueriesRead, ApiConsumerScopes.QueriesWrite,
            ApiConsumerScopes.ConsumersManage, ApiConsumerScopes.WebhooksManage,
            ApiConsumerScopes.FlagsRead, ApiConsumerScopes.AccessRead, ApiConsumerScopes.AccessWrite,
        };
        var omnipotent = (await fixture.Store().ProvisionAsync(
            ApiConsumerId.From(PlainString.From("hostile-omni")),
            NonEmptyString.From(PlainString.From("omni consumer")),
            allScopes, PositiveInt.From(PlainInt.From(600)), null)).PlaintextKey;

        var list = await Client.SendAsync(Authed(HttpMethod.Get, "/api/v1/admin/flags", omnipotent));
        Assert.True(list.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"expected 401/403, got {(int)list.StatusCode}");

        var patch = new HttpRequestMessage(HttpMethod.Patch, "/api/v1/admin/flags/test.ff.ops_on");
        patch.Headers.Add("X-Api-Key", omnipotent);
        patch.Content = JsonContent.Create(new { status = "off" });
        var patched = await Client.SendAsync(patch);
        Assert.True(patched.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"expected 401/403, got {(int)patched.StatusCode}");
    }
}
