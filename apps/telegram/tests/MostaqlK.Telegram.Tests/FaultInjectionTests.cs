using System.Net;
using System.Text;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Telegram.Application;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Infrastructure.Persistence;
using MostaqlK.Telegram.Infrastructure.PlatformApi;
using MostaqlK.Runtime.Features.Flags;
using MostaqlK.Telegram.FeatureFlags;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Tests;

/// <summary>
/// Connection-choke / hostile-path suite: Platform API down or misbehaving (5xx, 4xx,
/// network faults, mid-sync failure), Telegram transport failures (429, 403-blocked,
/// attempt exhaustion), and /ff kill switches — all against the real telegram.sv1.db.
/// </summary>
public sealed class FaultInjectionTests : IAsyncLifetime
{
    private readonly string _dataRoot = Path.Combine(
        Path.GetTempPath(), "mostaqlk-tg-fault", Guid.NewGuid().ToString("N"));

    private SqliteConnectionFactory _factory = null!;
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

        var subscribers = new SqliteSubscriberRepository(_factory);
        var subscriberQueries = new SqliteSubscriberQueryRepository(_factory, subscribers);
        _stores = new SqliteBotStores(_factory);
        _transport = new FakeTransport();
        _api = new FailingPlatformApi();
        var options = new TelegramOptions { DeliveryBatchSize = 50 };
        var flags = new RuntimeFeatureFlagEvaluator(FeatureSurface.TelegramBot, TelegramFlags.Catalog);

        _commands = new BotCommandService(subscribers, subscriberQueries, _api, _transport, new TelegramFeatureFacade(flags));
        _sync = new FeedSyncService(_api, _stores, _stores, _stores, subscriberQueries, new TelegramFeatureFacade(flags), options);
        _worker = new DeliveryWorkerService(_stores, _transport, new FakeFieldSupport(), options, new TelegramFeatureFacade(flags));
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

    private static CachedProject Project() =>
        new(SourceId.Mostaql, "42", "Build an app", "We need a mobile app.",
            "design", "$500", "100", "900", "USD", 5, "7 days", "4.8",
            CanonicalProjectUrl.From(PlainString.From("https://mostaql.com/project/42-build-an-app")),
            "2026-12-20T00:00:00Z", ["design"]);

    private async Task SeedActiveSubscriberAsync(long chatId)
    {
        await new SqliteSubscriberRepository(_factory).SaveAsync(
            new SubscriberSnapshot(Chat(chatId), "User", LanguageTag.English, SubscriberState.Active,
                OnboardingStep.Complete, new HashSet<SourceId>(), new HashSet<string>(StringComparer.Ordinal),
                PendingInputKind.None, 1),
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
    public async Task Api_NetworkFault_ReturnsTransient_NoThrow()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection reset"));
        var client = new PlatformApiHttpClient(
            new HttpClient(handler) { BaseAddress = new Uri("http://api.test") },
            new TelegramOptions { ApiKey = "mk_test" });

        var result = await client.FetchSourcesAsync(CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(TelegramErrors.CodePlatformTransient, result.Error!.Code.Value);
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
        // The contract's default projects mask strips skills/categorySlug — the bot must opt out.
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

        // The subscription vocabulary is /api/v1/skills — /categories serves facet slugs
        // that never match project skills.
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

        Assert.Equal(0, seen);
        Assert.Equal("tok-preserved", await _stores.GetTokenAsync(FeedSyncService.ProjectsFeedName, CancellationToken.None));
    }

    [Fact]
    public async Task Sync_Api404_StopsSync_WithoutThrowing()
    {
        _api.Mode = ApiMode.NotFound;
        var seen = await _sync.SyncOnceAsync(CancellationToken.None);
        Assert.Equal(0, seen);
    }

    [Fact]
    public async Task Commands_ApiDownOnboarding_StillResponds()
    {
        // Catalog calls fail → empty pickers, but the bot must still answer /start.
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
                new SqliteSubscriberRepository(_factory),
                new SqliteSubscriberQueryRepository(_factory, new SqliteSubscriberRepository(_factory)),
                _api, _transport, new TelegramFeatureFacade(flags));

            await commands.HandleUpdateAsync(
                new TelegramUpdate(1, Chat(314), "New", "/start", null, "/start", null,
                    TelegramMessageId.From(PlainInt.From(1))),
                CancellationToken.None);

            Assert.Contains(_transport.Sent, m => m.Text.Contains("sign-up", StringComparison.OrdinalIgnoreCase)
                || m.Text.Contains("التسجيل", StringComparison.Ordinal));
            Assert.Null(await new SqliteSubscriberRepository(_factory).GetAsync(Chat(314), CancellationToken.None));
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
                new TelegramFeatureFacade(new RuntimeFeatureFlagEvaluator(FeatureSurface.TelegramBot, TelegramFlags.Catalog)));
            Assert.Equal(0, await offWorker.DispatchDueAsync(CancellationToken.None));
        }
        finally
        {
            Environment.SetEnvironmentVariable(env, previous);
        }

        // Re-enable → the same pending row drains.
        Assert.Equal(1, await _worker.DispatchDueAsync(CancellationToken.None));
        Assert.Single(_transport.Sent);
    }

    // ---------- Telegram transport failures ----------

    [Fact]
    public async Task Delivery_Blocked_MarksPermanent_AndStops()
    {
        await SeedActiveSubscriberAsync(99);
        await _stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);

        _transport.NextResult = new TelegramTransportResult<TelegramMessageId>(
            false, default, TelegramErrors.TelegramBlocked());

        Assert.Equal(0, await _worker.DispatchDueAsync(CancellationToken.None));
        Assert.Empty(await _stores.ClaimDueAsync(10, CancellationToken.None));
    }

    [Fact]
    public async Task Delivery_AttemptExhaustion_MarksPermanent()
    {
        await SeedActiveSubscriberAsync(100);
        await _stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);

        // Burn the retry budget directly: attempt_count = MaxAttempts - 1 → next claim hits the cap.
        using (var connection = _factory.CreateConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                UPDATE telegram_delivery_ledger SET attempt_count = $n
                WHERE chat_id = '100';
                """;
            command.Parameters.AddWithValue("$n", DeliverySchedulerPolicy.MaxAttempts - 1);
            await command.ExecuteNonQueryAsync();
        }

        _transport.NextResult = new TelegramTransportResult<TelegramMessageId>(
            false, default, TelegramErrors.PlatformApiTransient());

        Assert.Equal(0, await _worker.DispatchDueAsync(CancellationToken.None));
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
        var paused = new SubscriberSnapshot(Chat(1), "U", LanguageTag.English, SubscriberState.Paused,
            OnboardingStep.Complete, new HashSet<SourceId> { SourceId.Mostaql },
            new HashSet<string>(StringComparer.Ordinal) { "design" }, PendingInputKind.None, 3);
        var copy = BuiltInTelegramCopyPacks.Resolve(LanguageTag.English);

        var (next, _) = OnboardingStateMachine.Reduce(
            paused, new BotInput(Chat(1), TelegramBotCommand.Prefs, null, null), copy,
            [SourceId.Mostaql], ["design"]);

        Assert.Equal(SubscriberState.Onboarding, next.State);
        Assert.Equal(OnboardingStep.Sources, next.OnboardingStep);
        Assert.Contains(SourceId.Mostaql, next.Sources);   // selections preserved
        Assert.Contains("design", next.Categories);
    }

    [Fact]
    public void StateMachine_CraftedSourceCallback_Ignored()
    {
        var active = new SubscriberSnapshot(Chat(1), "U", LanguageTag.English, SubscriberState.Onboarding,
            OnboardingStep.Sources, new HashSet<SourceId>(), new HashSet<string>(StringComparer.Ordinal),
            PendingInputKind.None, 1);
        var copy = BuiltInTelegramCopyPacks.Resolve(LanguageTag.English);

        var (next, actions) = OnboardingStateMachine.Reduce(
            active, new BotInput(Chat(1), null, BotCb("tg:src:evil-injected"), null), copy,
            [SourceId.Mostaql], ["design"]);

        Assert.Empty(next.Sources);
        Assert.Empty(actions);
    }

    [Fact]
    public void StateMachine_CraftedCategoryCallback_Ignored()
    {
        var onboarding = new SubscriberSnapshot(Chat(1), "U", LanguageTag.English, SubscriberState.Onboarding,
            OnboardingStep.Categories, new HashSet<SourceId> { SourceId.Mostaql },
            new HashSet<string>(StringComparer.Ordinal), PendingInputKind.None, 1);
        var copy = BuiltInTelegramCopyPacks.Resolve(LanguageTag.English);

        var (next, actions) = OnboardingStateMachine.Reduce(
            onboarding, new BotInput(Chat(1), null, BotCb("tg:cat:../../etc"), null), copy,
            [SourceId.Mostaql], ["design"]);

        Assert.Empty(next.Categories);
        Assert.Empty(actions);
    }

    // ---------- Formatter wire safety ----------

    [Fact]
    public void Formatter_HugeEmojiTitle_StaysUnderCap_NoLoneSurrogate()
    {
        var emoji = string.Concat(Enumerable.Repeat("😀", 1200)); // surrogate pairs — stresses the UTF-16 boundary
        var project = Project() with { Title = emoji + new string('x', 4000) };
        var copy = BuiltInTelegramCopyPacks.Resolve(LanguageTag.English);
        var support = Enum.GetValues<TelegramProjectField>()
            .ToDictionary(f => f, _ => FieldSupport.Full);

        var html = TelegramMessageFormatter.Format(
            project, TelegramMessageProfile.StandardCard, copy, LanguageTag.English, support);

        Assert.True(html.Length <= TelegramMessageFormatter.MaxUtf16Units);
        Assert.False(char.IsHighSurrogate(html[^1]), "output must not end on a lone high surrogate");
    }

    // ---------- fakes ----------

    private enum ApiMode { Ok, Down, NotFound }

    private sealed class FailingPlatformApi : IPlatformApiClient
    {
        public ApiMode Mode { get; set; } = ApiMode.Ok;

        public Task<PlatformApiResult<ProjectPage>> FetchProjectsPageAsync(
            string? pageToken, string? filter, CancellationToken cancellationToken) =>
            Mode switch
            {
                ApiMode.Down => Task.FromResult(new PlatformApiResult<ProjectPage>(
                    false, null, TelegramErrors.PlatformApiTransient())),
                ApiMode.NotFound => Task.FromResult(new PlatformApiResult<ProjectPage>(
                    false, null, TelegramErrors.PlatformApiDisabled(), NotFound: true)),
                _ => Task.FromResult(new PlatformApiResult<ProjectPage>(
                    true, new ProjectPage([Project()], string.Empty), null)),
            };

        public Task<PlatformApiResult<ProjectPage>> FetchQueryProjectsPageAsync(
            string queryId, string? pageToken, CancellationToken cancellationToken) =>
            FetchProjectsPageAsync(pageToken, null, cancellationToken);

        public Task<PlatformApiResult<SourceList>> FetchSourcesAsync(CancellationToken cancellationToken) =>
            Mode == ApiMode.Down
                ? Task.FromResult(new PlatformApiResult<SourceList>(
                    false, null, TelegramErrors.PlatformApiTransient()))
                : Task.FromResult(new PlatformApiResult<SourceList>(
                    true, new SourceList([new SourceDescriptorDto(SourceId.Mostaql, "Mostaql", "USD", "suffix")]), null));

        public Task<PlatformApiResult<CategoryList>> FetchCategoriesAsync(CancellationToken cancellationToken) =>
            Mode == ApiMode.Down
                ? Task.FromResult(new PlatformApiResult<CategoryList>(
                    false, null, TelegramErrors.PlatformApiTransient()))
                : Task.FromResult(new PlatformApiResult<CategoryList>(
                    true, new CategoryList([new CategoryDto("design", "تصميم", "Design")]), null));

        public Task<PlatformApiResult<SavedQueryRegistration>> RegisterQueryAsync(
            string text, string? sourceId, string idempotencyKey, CancellationToken cancellationToken) =>
            Mode == ApiMode.Down
                ? Task.FromResult(new PlatformApiResult<SavedQueryRegistration>(false, null, null))
                : Task.FromResult(new PlatformApiResult<SavedQueryRegistration>(
                    true, new SavedQueryRegistration("q1", "mostaql", "category=design", "active", 3, 1, true, false), null));

        public Task<PlatformApiResult<int>> AdjustQuerySubscribersAsync(
            string queryId, int delta, CancellationToken cancellationToken) =>
            Mode == ApiMode.Down
                ? Task.FromResult(new PlatformApiResult<int>(false, 0, null))
                : Task.FromResult(new PlatformApiResult<int>(true, 1, null));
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
            new(true, TelegramMessageId.From(PlainInt.From(1)), null);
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
            Task.FromResult(new TelegramTransportResult<bool>(true, true, null));

        public Task AnswerCallbackAsync(string callbackQueryId, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<TelegramTransportResult<bool>> SetMyCommandsAsync(
            IReadOnlyList<BotCommandSpec> commands, string? languageCode, CancellationToken cancellationToken) =>
            Task.FromResult(new TelegramTransportResult<bool>(true, true, null));

        public Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
            long offset, int timeoutSeconds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TelegramUpdate>>([]);
    }
}
