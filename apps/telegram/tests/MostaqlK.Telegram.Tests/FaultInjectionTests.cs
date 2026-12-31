using System.Net;
using System.Net.Http.Headers;
using System.Text;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Runtime.Features.Flags;
using MostaqlK.Telegram.Application;
using MostaqlK.Telegram.Application.Adapters;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.FeatureFlags;
using MostaqlK.Telegram.Infrastructure.Persistence;
using MostaqlK.Telegram.Infrastructure.PlatformApi;
using MostaqlK.Telegram.Localization;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Tests;

/// <summary>
/// Connection-choke / hostile-path suite: Platform API down or misbehaving (5xx, 4xx,
/// 304 ETag cache hit, long encrypted page token, expired-token reset, kill-switch preservation),
/// Telegram transport failures (429, 403-blocked marking subscriber Blocked, attempt exhaustion),
/// and /ff kill switches — all against the real telegram.sv1.db.
/// </summary>
public sealed class FaultInjectionTests : IAsyncLifetime
{
    private readonly string _dataRoot = Path.Combine(
        Path.GetTempPath(), "mostaqlk-tg-fault", Guid.NewGuid().ToString("N"));

    private SqliteConnectionFactory _factory = null!;
    private SqliteSubscriberRepository _subscribers = null!;
    private SqliteSubscriberQueryRepository _queries = null!;
    private FakeTransport _transport = null!;
    private FailingPlatformApi _api = null!;
    private BotCommandService _commands = null!;
    private FeedSyncService _sync = null!;
    private DeliveryWorkerService _worker = null!;
    private SqliteBotStores _stores = null!;

    public ValueTask InitializeAsync()
    {
        _factory = TelegramDatabase.CreateFactory(_dataRoot);
        using var connection = _factory.CreateConnection();

        _subscribers = new SqliteSubscriberRepository(_factory);
        _queries = new SqliteSubscriberQueryRepository(_factory, _subscribers);
        _stores = new SqliteBotStores(_factory);
        _transport = new FakeTransport();
        _api = new FailingPlatformApi();
        var options = new TelegramOptions { DeliveryBatchSize = 50 };
        var flags = new RuntimeFeatureFlagEvaluator(FeatureSurface.TelegramBot, TelegramFlags.Catalog);

        _commands = new BotCommandService(_subscribers, _queries, _api, _transport, new TelegramFeatureFacade(flags));
        _sync = new FeedSyncService(_api, _stores, _stores, _stores, _queries, new TelegramFeatureFacade(flags), options);
        _worker = new DeliveryWorkerService(_stores, _transport, new FakeFieldSupport(), options, new TelegramFeatureFacade(flags), subscribers: _subscribers);
        return ValueTask.CompletedTask;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Ignored)]
    public ValueTask DisposeAsync()
    {
        try
        {
            if (Directory.Exists(_dataRoot))
            {
                Directory.Delete(_dataRoot, recursive: true);
            }
        }
        catch (IOException)
        {
        }

        return ValueTask.CompletedTask;
    }

    private static TelegramChatId Chat(long id) => TelegramChatId.From(PlainLong.From(id));
    private static TelegramCallbackData Cb(string wire) => TelegramCallbackData.From(PlainString.From(wire));
    private static BotCallback BotCb(string wire) => TelegramCallbackCodec.Parse(Cb(wire));
    private static NonEmptyString Ne(string value) => NonEmptyString.From(PlainString.From(value));
    private static PlainString Ps(string value) => PlainString.From(value);

    private static CachedProject Project() =>
        new(SourceId.Mostaql,
            SiteProjectId.From(PlainLong.From(42)),
            ProjectTitle.From(Ps("Build an app")),
            Ps("We need a mobile app."),
            Ps("design"),
            Ps("$500"),
            Ps("100"),
            Ps("900"),
            CurrencyIso.Usd,
            ProposalCount.From(PlainInt.From(5)),
            Ps("7 days"),
            Ps("4.8"),
            CanonicalProjectUrl.From(Ps("https://mostaql.com/project/42-build-an-app")),
            UtcTimestamp.From(UtcInstant.From(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero))),
            [SkillName.From(Ps("design"))]);

    private async Task SeedActiveSubscriberAsync(long chatId)
    {
        await _subscribers.SaveAsync(
            new SubscriberSnapshot(Chat(chatId), Ne("User"), LanguageTag.English, SubscriberState.Active,
                OnboardingStep.Complete, new HashSet<SourceId>(), new HashSet<NonEmptyString>(),
                PendingInputKind.None, PositiveLong.From(PlainLong.From(1))),
            CancellationToken.None);
    }

    // ---------- PlatformApiHttpClient against hostile HTTP ----------

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, TelegramErrors.CodePlatformTransient)]
    [InlineData(HttpStatusCode.BadGateway, TelegramErrors.CodePlatformTransient)]
    [InlineData(HttpStatusCode.TooManyRequests, TelegramErrors.CodePlatformTransient)]
    [InlineData(HttpStatusCode.BadRequest, TelegramErrors.CodePlatformBadRequest)]
    [InlineData(HttpStatusCode.Unauthorized, TelegramErrors.CodePlatformBadRequest)]
    [InlineData(HttpStatusCode.NotFound, TelegramErrors.CodePlatformDisabled)]
    public async Task Api_HostileStatus_MapsToTypedError(HttpStatusCode status, string expectedCode)
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent("{\"title\":\"nope\"}", Encoding.UTF8, "application/json"),
        });
        var client = new PlatformApiHttpClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://api.test") },
            new TelegramOptions { ApiKey = "mk_test" });

        var result = await client.FetchProjectsPageAsync(null, null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(expectedCode, result.Error!.Code.Value);
        Assert.Equal(status == HttpStatusCode.NotFound, result.NotFound);
    }

    [Fact]
    public async Task Api_NetworkFault_PreservesCauseInDomainError()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection reset"));
        var client = new PlatformApiHttpClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://api.test") },
            new TelegramOptions { ApiKey = "mk_test" });

        var result = await client.FetchSourcesAsync(CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(TelegramErrors.CodePlatformTransient, result.Error!.Code.Value);
        Assert.IsType<HttpRequestException>(result.Error.Cause);
    }

    [Fact]
    public async Task Api_DoesNotTruncateLongEncryptedPageToken()
    {
        var longToken = new string('A', 3000);
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($"{{\"results\":[],\"nextPageToken\":\"{longToken}\"}}", Encoding.UTF8, "application/json"),
        });
        var client = new PlatformApiHttpClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://api.test") },
            new TelegramOptions { ApiKey = "mk_test" });

        var result = await client.FetchProjectsPageAsync(null, null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(longToken, result.Value!.NextPageToken);
    }

    [Fact]
    public async Task Api_Sources_Handles304NotModified_AsCacheHit()
    {
        var fakeTime = new ManualTimeProvider(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
        var call = 0;
        var handler = new StubHandler(req =>
        {
            call++;
            if (call == 1)
            {
                var ok = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"sources\":[{\"sourceId\":\"mostaql\",\"displayName\":\"مستقل\",\"displayNameEn\":\"Mostaql\",\"currencyIso\":\"USD\",\"currencyPlacement\":\"prefix\"}]}",
                        Encoding.UTF8, "application/json"),
                };
                ok.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
                ok.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromSeconds(60) };
                return ok;
            }

            Assert.Contains(req.Headers.IfNoneMatch, t => t.Tag == "\"v1\"");
            return new HttpResponseMessage(HttpStatusCode.NotModified);
        });

        var cachedHandler = InternalApiHttpClientBuilder.CreateCachedHandler(handler, fakeTime);
        var client = new PlatformApiHttpClient(
            new HttpClient(cachedHandler) { BaseAddress = new Uri("http://api.test") },
            new TelegramOptions { ApiKey = "mk_test" });

        // First call populates RFC 9111 cache from origin.
        var first = await client.FetchSourcesAsync(CancellationToken.None);
        Assert.True(first.Success);
        Assert.Equal(1, call);
        Assert.Equal(CurrencyPlacement.Prefix, first.Value!.Sources[0].CurrencyPlacement);
        Assert.Equal("Mostaql", first.Value.Sources[0].DisplayNameEn?.Value);

        // Within max-age TTL, served directly from bounded cache with zero origin call.
        var withinTtl = await client.FetchSourcesAsync(CancellationToken.None);
        Assert.True(withinTtl.Success);
        Assert.Equal(1, call);
        Assert.Single(withinTtl.Value!.Sources);

        // After TTL expiry, sends If-None-Match and revalidates 304 transparently.
        fakeTime.Advance(TimeSpan.FromSeconds(61));
        var revalidated = await client.FetchSourcesAsync(CancellationToken.None);
        Assert.True(revalidated.Success);
        Assert.Equal(2, call);
        Assert.Single(revalidated.Value!.Sources);
    }

    [Fact]
    public async Task Api_Request_CarriesKeyCursorAndFilter()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"results\":[],\"nextPageToken\":\"\"}", Encoding.UTF8, "application/json"),
        });
        var client = new PlatformApiHttpClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://api.test") },
            new TelegramOptions { ApiKey = "mk_secret" });

        var result = await client.FetchProjectsPageAsync("tok-9", "sourceId=mostaql", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("mk_secret", handler.LastRequest!.Headers.GetValues("X-Api-Key").Single());
        Assert.Contains("pageToken=tok-9", handler.LastRequest.RequestUri!.Query);
        Assert.Contains("filter=sourceId%3Dmostaql", handler.LastRequest.RequestUri.Query);
        Assert.Contains("fieldMask=*", handler.LastRequest.RequestUri.Query);
        Assert.Contains("maxPageSize=100", handler.LastRequest.RequestUri.Query);
    }

    [Fact]
    public async Task Api_Skills_ParsesNestedLabels_AndRequestsSkillsEndpoint()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "{\"skills\":[{\"slug\":\"design\",\"labels\":{\"ar\":\"تصميم\",\"en\":\"Design\"}}]}",
                Encoding.UTF8, "application/json"),
        });
        var client = new PlatformApiHttpClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://api.test") },
            new TelegramOptions { ApiKey = "mk_test" });

        var result = await client.FetchCategoriesAsync(CancellationToken.None);

        Assert.Equal("/api/v1/skills", handler.LastRequest!.RequestUri!.AbsolutePath);
        Assert.True(result.Success);
        var category = Assert.Single(result.Value!.Categories);
        Assert.Equal("design", category.Slug);
        Assert.Equal("تصميم", category.LabelAr);
        Assert.Equal("Design", category.LabelEn);
    }

    // ---------- Feed sync under API failure ----------

    [Fact]
    public async Task Sync_ApiDown_ReturnsZero_PreservesCursor()
    {
        await _stores.SaveTokenAsync(FeedSyncService.ProjectsFeedName, "tok-preserved", CancellationToken.None);
        _api.Mode = ApiMode.Down;

        var seen = await _sync.SyncOnceAsync(CancellationToken.None);

        Assert.Equal(0, seen.Value);
        Assert.Equal("tok-preserved", await _stores.GetTokenAsync(FeedSyncService.ProjectsFeedName, CancellationToken.None));
    }

    [Fact]
    public async Task Sync_Api404_StopsSync_AndPreservesSavedQueries()
    {
        await SeedActiveSubscriberAsync(51);
        await _queries.AddAsync(Chat(51), new SavedQueryRef("q-keep", SourceId.Mostaql, "category=design"), CancellationToken.None);
        _api.Mode = ApiMode.NotFound;

        var seen = await _sync.SyncOnceAsync(CancellationToken.None);

        Assert.Equal(0, seen.Value);
        Assert.Single(await _queries.ListAsync(Chat(51), CancellationToken.None));
    }

    [Fact]
    public async Task Sync_ExpiredToken400_ResetsCursorAndRecovers()
    {
        await _stores.SaveTokenAsync(FeedSyncService.ProjectsFeedName, "expired-tok", CancellationToken.None);
        _api.Mode = ApiMode.RejectTokenOnce;

        var seen = await _sync.SyncOnceAsync(CancellationToken.None);

        Assert.Equal(1, seen.Value);
        Assert.Null(await _stores.GetTokenAsync(FeedSyncService.ProjectsFeedName, CancellationToken.None));
    }

    [Fact]
    public async Task Commands_ApiDownOnboarding_StillResponds()
    {
        _api.Mode = ApiMode.Down;

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(1, Chat(42), "Sara", "/start", null, "/start", null,
                TelegramMessageId.From(PlainInt.From(1))),
            CancellationToken.None);

        Assert.NotEmpty(_transport.Sent);
    }

    // ---------- /ff kill switches ----------

    [Fact]
    public async Task Flag_NewSignupsOff_FirstContact_NoticeNoRow()
    {
        var env = FeatureFlagKeyMapping.ToEnvironmentVariableName(TelegramFlags.OpsTelegramSignups).Value;
        var previous = Environment.GetEnvironmentVariable(env);
        Environment.SetEnvironmentVariable(env, "false");
        try
        {
            var flags = new RuntimeFeatureFlagEvaluator(FeatureSurface.TelegramBot, TelegramFlags.Catalog);
            var commands = new BotCommandService(
                _subscribers, _queries, _api, _transport, new TelegramFeatureFacade(flags));

            await commands.HandleUpdateAsync(
                new TelegramUpdate(1, Chat(314), "New", "/start", null, "/start", null,
                    TelegramMessageId.From(PlainInt.From(1))),
                CancellationToken.None);

            Assert.Contains(_transport.Sent, m => m.Text.Contains("sign-up", StringComparison.OrdinalIgnoreCase)
                || m.Text.Contains("التسجيل", StringComparison.Ordinal));
            Assert.Null(await _subscribers.GetAsync(Chat(314), CancellationToken.None));
        }
        finally
        {
            Environment.SetEnvironmentVariable(env, previous);
        }
    }

    [Fact]
    public async Task Flag_DeliveryOff_ZeroSent_ThenDrainsOnEnable()
    {
        await SeedActiveSubscriberAsync(88);
        await _stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);

        var env = FeatureFlagKeyMapping.ToEnvironmentVariableName(TelegramFlags.OpsTelegramDelivery).Value;
        var previous = Environment.GetEnvironmentVariable(env);
        Environment.SetEnvironmentVariable(env, "false");
        try
        {
            var offWorker = new DeliveryWorkerService(
                _stores, _transport, new FakeFieldSupport(), new TelegramOptions { DeliveryBatchSize = 50 },
                new TelegramFeatureFacade(new RuntimeFeatureFlagEvaluator(FeatureSurface.TelegramBot, TelegramFlags.Catalog)),
                subscribers: _subscribers);
            Assert.Equal(0, (await offWorker.DispatchDueAsync(CancellationToken.None)).Value);
        }
        finally
        {
            Environment.SetEnvironmentVariable(env, previous);
        }

        Assert.Equal(1, (await _worker.DispatchDueAsync(CancellationToken.None)).Value);
        Assert.Single(_transport.Sent);
    }

    // ---------- Telegram transport failures ----------

    [Fact]
    public async Task Delivery_Blocked403_MarksSubscriberBlocked_AndLedgerPermanent()
    {
        await SeedActiveSubscriberAsync(99);
        await _stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);

        _transport.NextResult = TelegramTransportResult<TelegramMessageId>.Fail(TelegramErrors.TelegramBlocked());

        Assert.Equal(0, (await _worker.DispatchDueAsync(CancellationToken.None)).Value);
        Assert.Empty(await _stores.ClaimDueAsync(10, CancellationToken.None));
        var subscriber = await _subscribers.GetAsync(Chat(99), CancellationToken.None);
        Assert.Equal(SubscriberState.Blocked, subscriber!.State);
    }

    [Fact]
    public async Task Delivery_AttemptExhaustion_MarksPermanent()
    {
        await SeedActiveSubscriberAsync(100);
        await _stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);

        using (var connection = _factory.CreateConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                UPDATE telegram_delivery_ledger SET attempt_count = $n
                WHERE chat_id = 100;
                """;
            command.Parameters.AddWithValue("$n", DeliverySchedulerPolicy.MaxAttempts - 1);
            await command.ExecuteNonQueryAsync();
        }

        _transport.NextResult = TelegramTransportResult<TelegramMessageId>.Fail(TelegramErrors.PlatformApiTransient());

        Assert.Equal(0, (await _worker.DispatchDueAsync(CancellationToken.None)).Value);
        Assert.Empty(await _stores.ClaimDueAsync(10, CancellationToken.None));
    }

    [Fact]
    public async Task Delivery_TransportThrows_PropagatesNotSwallowed()
    {
        await SeedActiveSubscriberAsync(101);
        await _stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);

        _transport.ThrowOnSend = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _worker.DispatchDueAsync(CancellationToken.None));
    }

    // ---------- State machine hostile inputs ----------

    [Fact]
    public void StateMachine_Prefs_FromPaused_EntersOnboarding()
    {
        var paused = new SubscriberSnapshot(Chat(1), Ne("U"), LanguageTag.English, SubscriberState.Paused,
            OnboardingStep.Complete, new HashSet<SourceId> { SourceId.Mostaql },
            new HashSet<NonEmptyString> { Ne("design") }, PendingInputKind.None, PositiveLong.From(PlainLong.From(3)));
        var copy = BuiltInTelegramCopyPacks.Resolve(LanguageTag.English);

        var (next, _) = OnboardingStateMachine.Reduce(
            paused, new BotInput(Chat(1), TelegramBotCommand.Prefs, null, null), copy,
            [SourceId.Mostaql], [Ne("design")]);

        Assert.Equal(SubscriberState.Onboarding, next.State);
        Assert.Equal(OnboardingStep.Sources, next.OnboardingStep);
        Assert.Contains(SourceId.Mostaql, next.Sources);
        Assert.Contains(Ne("design"), next.Categories);
    }

    [Fact]
    public void StateMachine_CraftedSourceCallback_Ignored()
    {
        var active = new SubscriberSnapshot(Chat(1), Ne("U"), LanguageTag.English, SubscriberState.Onboarding,
            OnboardingStep.Sources, new HashSet<SourceId>(), new HashSet<NonEmptyString>(),
            PendingInputKind.None, PositiveLong.From(PlainLong.From(1)));
        var copy = BuiltInTelegramCopyPacks.Resolve(LanguageTag.English);

        var (next, actions) = OnboardingStateMachine.Reduce(
            active, new BotInput(Chat(1), null, BotCb("tg:src:evil-injected"), null), copy,
            [SourceId.Mostaql], [Ne("design")]);

        Assert.Empty(next.Sources);
        Assert.Empty(actions);
    }

    [Fact]
    public void StateMachine_CraftedCategoryCallback_Ignored()
    {
        var onboarding = new SubscriberSnapshot(Chat(1), Ne("U"), LanguageTag.English, SubscriberState.Onboarding,
            OnboardingStep.Categories, new HashSet<SourceId> { SourceId.Mostaql },
            new HashSet<NonEmptyString>(), PendingInputKind.None, PositiveLong.From(PlainLong.From(1)));
        var copy = BuiltInTelegramCopyPacks.Resolve(LanguageTag.English);

        var (next, actions) = OnboardingStateMachine.Reduce(
            onboarding, new BotInput(Chat(1), null, BotCb("tg:cat:../../etc"), null), copy,
            [SourceId.Mostaql], [Ne("design")]);

        Assert.Empty(next.Categories);
        Assert.Empty(actions);
    }

    // ---------- Formatter wire safety ----------

    [Fact]
    public void Formatter_HugeEmojiTitle_StaysUnderCap_NoLoneSurrogate()
    {
        var emoji = string.Concat(Enumerable.Repeat("😀", 1200));
        var project = Project() with { Title = ProjectTitle.From(Ps(emoji + new string('x', 4000))) };
        var copy = BuiltInTelegramCopyPacks.Resolve(LanguageTag.English);
        var support = Enum.GetValues<TelegramProjectField>()
            .ToDictionary(f => f, _ => FieldSupport.Full);

        var html = TelegramMessageFormatter.Format(
            project, TelegramMessageProfile.StandardCard, copy, LanguageTag.English, support).Value;

        Assert.True(html.Length <= TelegramMessageFormatter.MaxUtf16Units);
        Assert.False(char.IsHighSurrogate(html[^1]), "output must not end on a lone high surrogate");
    }

    [Fact]
    public void ChatPaceTracker_EnforcesBoundedLruCap()
    {
        var tracker = new TelegramChatPaceTracker(PositiveInt.From(PlainInt.From(3)));
        var t0 = UtcInstant.From(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));

        tracker.RecordSend(Chat(1), t0);
        tracker.RecordSend(Chat(2), t0);
        tracker.RecordSend(Chat(3), t0);
        tracker.RecordSend(Chat(1), UtcInstant.From(t0.Value.AddSeconds(1))); // Promote chat 1.
        tracker.RecordSend(Chat(4), UtcInstant.From(t0.Value.AddSeconds(2))); // Evicts LRU chat 2.

        Assert.Equal(3, tracker.Count.Value);
        Assert.Equal(DateTimeOffset.MinValue, tracker.EarliestNextSend(Chat(2)).Value);
        Assert.True(tracker.EarliestNextSend(Chat(1)).Value > t0.Value);
    }

    [Fact]
    public async Task Delivery_MultiChat_InterleavesWithoutHeadOfLineBlocking()
    {
        const int chatCount = 10;
        const int projectsPerChat = 5;

        for (var i = 0; i < chatCount; i++)
        {
            await SeedActiveSubscriberAsync(5000 + i);
        }

        var projects = Enumerable.Range(1, projectsPerChat)
            .Select(pid => Project() with
            {
                SiteProjectId = SiteProjectId.From(PlainLong.From(1000 + pid)),
                Url = CanonicalProjectUrl.From(Ps($"https://mostaql.com/project/{1000 + pid}-build-an-app")),
            })
            .ToArray();
        await _stores.UpsertProjectsAsync(projects, CancellationToken.None);
        await _stores.EnqueueMatchesBatchAsync(projects, CancellationToken.None);

        var worker = new DeliveryWorkerService(
            _stores, _transport, new FakeFieldSupport(),
            new TelegramOptions { DeliveryBatchSize = 50 },
            new TelegramFeatureFacade(new RuntimeFeatureFlagEvaluator(FeatureSurface.TelegramBot, TelegramFlags.Catalog)),
            subscribers: _subscribers);

        var sent = await worker.DispatchDueAsync(CancellationToken.None);
        Assert.Equal(chatCount * projectsPerChat, sent.Value);
        // First wave of 10 sends must cover all 10 distinct chats (zero HoL blocking).
        Assert.Equal(chatCount, _transport.Sent.Take(chatCount).Select(m => m.ChatId).Distinct().Count());
    }

    // ---------- fakes ----------

    private sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow += delta;
    }

    private enum ApiMode { Ok, Down, NotFound, RejectTokenOnce }

    private sealed class FailingPlatformApi : IPlatformApiClient
    {
        public ApiMode Mode { get; set; } = ApiMode.Ok;

        public Task<PlatformApiResult<ProjectPage>> FetchProjectsPageAsync(
            string? pageToken, string? filter, CancellationToken cancellationToken)
        {
            if (Mode == ApiMode.RejectTokenOnce && pageToken is not null)
            {
                return Task.FromResult(PlatformApiResult<ProjectPage>.Fail(TelegramErrors.PlatformApiBadRequest()));
            }

            return Mode switch
            {
                ApiMode.Down => Task.FromResult(PlatformApiResult<ProjectPage>.Fail(TelegramErrors.PlatformApiTransient())),
                ApiMode.NotFound => Task.FromResult(PlatformApiResult<ProjectPage>.Fail(TelegramErrors.PlatformApiDisabled(), notFound: true)),
                _ => Task.FromResult(PlatformApiResult<ProjectPage>.Ok(new ProjectPage([Project()], string.Empty))),
            };
        }

        public Task<PlatformApiResult<ProjectPage>> FetchQueryProjectsPageAsync(
            string queryId, string? pageToken, CancellationToken cancellationToken) =>
            FetchProjectsPageAsync(pageToken, null, cancellationToken);

        public Task<PlatformApiResult<SourceList>> FetchSourcesAsync(CancellationToken cancellationToken) =>
            Mode == ApiMode.Down
                ? Task.FromResult(PlatformApiResult<SourceList>.Fail(TelegramErrors.PlatformApiTransient()))
                : Task.FromResult(PlatformApiResult<SourceList>.Ok(new SourceList([
                    new SourceDescriptorDto(SourceId.Mostaql, Ne("Mostaql"), CurrencyIso.Usd, CurrencyPlacement.Suffix),
                ])));

        public Task<PlatformApiResult<CategoryList>> FetchCategoriesAsync(CancellationToken cancellationToken) =>
            Mode == ApiMode.Down
                ? Task.FromResult(PlatformApiResult<CategoryList>.Fail(TelegramErrors.PlatformApiTransient()))
                : Task.FromResult(PlatformApiResult<CategoryList>.Ok(new CategoryList([
                    new CategoryDto("design", "تصميم", "Design"),
                ])));

        public Task<PlatformApiResult<SavedQueryRegistration>> RegisterQueryAsync(
            string text, string? sourceId, string idempotencyKey, CancellationToken cancellationToken) =>
            Mode == ApiMode.Down
                ? Task.FromResult(PlatformApiResult<SavedQueryRegistration>.Fail(TelegramErrors.PlatformApiTransient()))
                : Task.FromResult(PlatformApiResult<SavedQueryRegistration>.Ok(
                    new SavedQueryRegistration("q1", "mostaql", "category=design", "active", 3, 1, true, false)));

        public Task<PlatformApiResult<int>> AdjustQuerySubscribersAsync(
            string queryId, int delta, CancellationToken cancellationToken) =>
            Mode == ApiMode.Down
                ? Task.FromResult(PlatformApiResult<int>.Fail(TelegramErrors.PlatformApiTransient()))
                : Task.FromResult(PlatformApiResult<int>.Ok(1));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(respond(request));
        }
    }

    private sealed class FakeFieldSupport : IFieldSupportResolver
    {
        public IReadOnlyDictionary<TelegramProjectField, FieldSupport> ForSource(SourceId sourceId) =>
            Enum.GetValues<TelegramProjectField>().ToDictionary(f => f, _ => FieldSupport.Full);

        public Task RefreshAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeTransport : ITelegramTransport
    {
        public List<(TelegramChatId ChatId, string Text, object? Keyboard)> Sent { get; } = [];
        public TelegramTransportResult<TelegramMessageId> NextResult { get; set; } =
            TelegramTransportResult<TelegramMessageId>.Ok(TelegramMessageId.From(PlainInt.From(1)));
        public bool ThrowOnSend { get; set; }

        public Task<TelegramTransportResult<TelegramMessageId>> SendMessageAsync(
            TelegramChatId chatId, string htmlText,
            IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? keyboard,
            CancellationToken cancellationToken)
        {
            if (ThrowOnSend)
            {
                throw new InvalidOperationException("transport exploded");
            }

            if (NextResult.Success)
            {
                Sent.Add((chatId, htmlText, keyboard));
            }

            return Task.FromResult(NextResult);
        }

        public Task<TelegramTransportResult<bool>> EditMessageAsync(
            TelegramChatId chatId, TelegramMessageId messageId, string htmlText,
            IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? keyboard,
            CancellationToken cancellationToken) =>
            Task.FromResult(TelegramTransportResult<bool>.Ok(true));

        public Task AnswerCallbackAsync(string callbackQueryId, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<TelegramTransportResult<bool>> SetMyCommandsAsync(
            IReadOnlyList<BotCommandSpec> commands, string? languageCode, CancellationToken cancellationToken) =>
            Task.FromResult(TelegramTransportResult<bool>.Ok(true));

        public Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
            long offset, int timeoutSeconds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TelegramUpdate>>([]);
    }
}
