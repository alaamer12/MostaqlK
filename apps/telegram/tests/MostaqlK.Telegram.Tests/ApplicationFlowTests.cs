using Microsoft.Extensions.Logging.Abstractions;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Runtime.Features.Flags;
using MostaqlK.Telegram.Application;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.FeatureFlags;
using MostaqlK.Telegram.Infrastructure.Persistence;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Tests;

/// <summary>
/// TG-E2E style: fake transport + fake Platform API + real telegram.sv1.db —
/// drives /start onboarding callbacks through BotCommandService, syncs a feed page,
/// and dispatches the resulting ledger delivery end to end.
/// </summary>
public sealed class ApplicationFlowTests : IAsyncLifetime
{
    private readonly string _dataRoot = Path.Combine(
        Path.GetTempPath(), "mostaqlk-tg-e2e", Guid.NewGuid().ToString("N"));

    private SqliteConnectionFactory _factory = null!;
    private FakeTransport _transport = null!;
    private FakePlatformApi _api = null!;
    private ISubscriberQueryRepository _subscriberQueries = null!;
    private BotCommandService _commands = null!;
    private FeedSyncService _sync = null!;
    private DeliveryWorkerService _worker = null!;
    private RuntimeFeatureFlagEvaluator _flags = null!;

    public ValueTask InitializeAsync()
    {
        _factory = TelegramDatabase.CreateFactory(_dataRoot);
        using var connection = _factory.CreateConnection();

        var subscribers = new SqliteSubscriberRepository(_factory);
        var subscriberQueries = new SqliteSubscriberQueryRepository(_factory, subscribers);
        _subscriberQueries = subscriberQueries;
        var stores = new SqliteBotStores(_factory);
        _transport = new FakeTransport();
        _api = new FakePlatformApi();
        var options = new TelegramOptions { DeliveryBatchSize = 50 };

        _flags = new RuntimeFeatureFlagEvaluator(FeatureSurface.TelegramBot, TelegramFlags.Catalog,
            runtimeOverrides: new Dictionary<FeatureFlagKey, PlainBool>
            {
                [TelegramFlags.RelTelegramSavedQueries] = PlainBool.True,
            });
        _commands = new BotCommandService(subscribers, subscriberQueries, _api, _transport, new TelegramFeatureFacade(_flags));
        _sync = new FeedSyncService(_api, stores, stores, stores, subscriberQueries, new TelegramFeatureFacade(_flags), options);
        _worker = new DeliveryWorkerService(stores, _transport, new FakeFieldSupport(), options, new TelegramFeatureFacade(_flags), subscribers: subscribers);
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
    private static TelegramMessageId MsgId(int id) => TelegramMessageId.From(PlainInt.From(id));
    private static TelegramCallbackData Cb(string wire) => TelegramCallbackData.From(PlainString.From(wire));
    private static NonEmptyString Ne(string value) => NonEmptyString.From(PlainString.From(value));
    private static PlainString Ps(string value) => PlainString.From(value);

    [Fact]
    public async Task FullFlow_Onboard_Sync_Deliver()
    {
        var chatId = Chat(555);

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(1, chatId, "Alice", "/start", null, "/start", null, MsgId(100)),
            CancellationToken.None);
        Assert.Single(_transport.Sent);
        Assert.NotNull(_transport.Sent[0].Keyboard);

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(2, chatId, "Alice", null, Cb("tg:src:mostaql"), null, null, MsgId(101)),
            CancellationToken.None);
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(3, chatId, "Alice", null, Cb("tg:next"), null, null, MsgId(102)),
            CancellationToken.None);
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(4, chatId, "Alice", null, Cb("tg:next"), null, null, MsgId(103)),
            CancellationToken.None);
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(5, chatId, "Alice", null, Cb("tg:ok"), null, null, MsgId(104)),
            CancellationToken.None);

        var sub = await new SqliteSubscriberRepository(_factory).GetAsync(chatId, CancellationToken.None);
        Assert.Equal(SubscriberState.Active, sub!.State);
        Assert.Contains(SourceId.Mostaql, sub.Sources);

        _api.Projects.Add(Project());
        var seen = await _sync.SyncOnceAsync(CancellationToken.None);
        Assert.Equal(1, seen.Value);

        var sent = await _worker.DispatchDueAsync(CancellationToken.None);
        Assert.Equal(1, sent.Value);
        var alert = _transport.Sent[^1];
        Assert.Contains("Build an app", alert.Text);
        Assert.Contains("https://mostaql.com/project/42-build-an-app", alert.Text);
        Assert.NotNull(alert.UrlButtons);

        Assert.Equal(0, (await _worker.DispatchDueAsync(CancellationToken.None)).Value);
    }

    [Fact]
    public async Task UpgradeCallback_RecordsUpgradeIntent()
    {
        var chatId = Chat(601);
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(1, chatId, "U", null,
                TelegramCallbackCodec.Upgrade(UpgradeActionKey.From(Ps("upgrade_pro"))), null, null, MsgId(150)),
            CancellationToken.None);

        Assert.Equal(1, _api.UpgradeIntentCalls);
        Assert.NotEmpty(_transport.Sent);
    }

    [Fact]
    public async Task Delivery_RateLimit_SchedulesRetry()
    {
        var chatId = Chat(777);
        var subscribers = new SqliteSubscriberRepository(_factory);
        var stores = new SqliteBotStores(_factory);
        await subscribers.SaveAsync(
            new SubscriberSnapshot(chatId, Ne("Bob"), LanguageTag.English, SubscriberState.Active,
                OnboardingStep.Complete, new HashSet<SourceId>(), new HashSet<NonEmptyString>(),
                PendingInputKind.None, PositiveLong.From(PlainLong.From(1))),
            CancellationToken.None);
        await stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        await stores.EnqueueMatchesAsync(Project(), CancellationToken.None);

        _transport.NextResult = TelegramTransportResult<TelegramMessageId>.Fail(
            TelegramErrors.TelegramRateLimited(), retryAfterSeconds: 30);

        var sent = await _worker.DispatchDueAsync(CancellationToken.None);
        Assert.Equal(0, sent.Value);

        var claimed = await stores.ClaimDueAsync(10, CancellationToken.None);
        Assert.Empty(claimed);
    }

    [Fact]
    public async Task NonPickerInputs_DoNotFetchCatalog()
    {
        var chatId = Chat(888);

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(1, chatId, "Cy", "/help", null, "/help", null, MsgId(200)),
            CancellationToken.None);
        Assert.Equal(0, _api.SourceFetches);
        Assert.Equal(0, _api.CategoryFetches);

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(2, chatId, "Cy", null, null, "hello there", null, MsgId(201)),
            CancellationToken.None);
        Assert.Equal(0, _api.SourceFetches);
        Assert.Equal(0, _api.CategoryFetches);

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(3, chatId, "Cy", "/start", null, "/start", null, MsgId(202)),
            CancellationToken.None);
        Assert.Equal(1, _api.SourceFetches);
        Assert.Equal(1, _api.CategoryFetches);
    }

    [Fact]
    public async Task CommandMenu_RegistersAllLanguageScopes_FromCatalog()
    {
        var registrar = new CommandMenuRegistrar(_transport, new TelegramFeatureFacade(_flags), NullLogger<CommandMenuRegistrar>.Instance);
        await registrar.RegisterAsync(CancellationToken.None);

        Assert.Equal(3, _transport.CommandMenus.Count);
        Assert.Contains(_transport.CommandMenus, m => m.LanguageCode is null);
        Assert.Contains(_transport.CommandMenus, m => string.Equals(m.LanguageCode, "ar", StringComparison.Ordinal));
        Assert.Contains(_transport.CommandMenus, m => string.Equals(m.LanguageCode, "en", StringComparison.Ordinal));

        var expectedNames = TelegramBotCommands.Catalog.Select(i => i.WireName.Value).ToArray();
        foreach (var (_, commands) in _transport.CommandMenus)
        {
            Assert.Equal(TelegramBotCommands.Catalog.Count, commands.Count);
            Assert.Equal(expectedNames, commands.Select(c => c.Name).ToArray(), StringComparer.Ordinal);
            Assert.All(commands, c => Assert.False(string.IsNullOrWhiteSpace(c.Description)));
        }
    }

    [Fact]
    public async Task Filter_SetsPending_ThenText_RegistersQuery_AndConfirms()
    {
        var chatId = Chat(9001);

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(1, chatId, "Salem", "/filter", null, "/filter", null, MsgId(300)),
            CancellationToken.None);
        Assert.Contains(_transport.Sent, m => m.Text.Contains("category=development", StringComparison.Ordinal));

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(2, chatId, "Salem", null, null,
                "https://mostaql.com/projects?category=development&sort=latest", null, MsgId(301)),
            CancellationToken.None);

        Assert.Equal(1, _api.RegisterCalls);
        Assert.Equal(1, _api.AdjustCalls);
        var links = await _subscriberQueries.ListAsync(chatId, CancellationToken.None);
        Assert.Single(links);
        Assert.Equal("q1", links[0].QueryId);
        Assert.Equal("category=design", links[0].QueryText);
        Assert.Contains(_transport.Sent, m => m.Text.Contains("✅", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Filter_ValidatingThenActive_PollsUntilSaved()
    {
        var chatId = Chat(9003);
        _api.RegisterSequence = new Queue<PlatformApiResult<SavedQueryRegistration>>(
        [
            PlatformApiResult<SavedQueryRegistration>.Ok(
                new SavedQueryRegistration(string.Empty, "mostaql", "category=design", "validating", 0, 0, false, false)),
        ]);

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(1, chatId, "Salem", "/filter", null, "/filter", null, MsgId(320)),
            CancellationToken.None);
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(2, chatId, "Salem", null, null, "category=design&sort=latest", null, MsgId(321)),
            CancellationToken.None);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var links = await _subscriberQueries.ListAsync(chatId, CancellationToken.None);
            if (links.Count == 1
                && _transport.Sent.Any(m => m.Text.Contains("✅", StringComparison.Ordinal)))
            {
                break;
            }

            await Task.Delay(100);
        }

        Assert.Equal(2, _api.RegisterCalls);
        Assert.Contains(_transport.Sent, m => m.Text.Contains("⏳", StringComparison.Ordinal));
        var savedLinks = await _subscriberQueries.ListAsync(chatId, CancellationToken.None);
        Assert.Single(savedLinks);
        Assert.Equal("q1", savedLinks[0].QueryId);
        Assert.Contains(_transport.Sent, m => m.Text.Contains("✅", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Filter_InvalidRegistration_ReportsError_AndStoresNothing()
    {
        var chatId = Chat(9002);
        _api.RegisterResult = new PlatformApiResult<SavedQueryRegistration>(false, null, null);

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(1, chatId, "Nour", "/filter", null, "/filter", null, MsgId(310)),
            CancellationToken.None);
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(2, chatId, "Nour", null, null, "not a query", null, MsgId(311)),
            CancellationToken.None);

        Assert.Empty(await _subscriberQueries.ListAsync(chatId, CancellationToken.None));
        Assert.Equal(0, _api.AdjustCalls);
    }

    [Fact]
    public async Task Filter_CancelCallback_ClearsPending_WithoutCallingApi()
    {
        var chatId = Chat(9003);

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(1, chatId, "Omar", "/filter", null, "/filter", null, MsgId(320)),
            CancellationToken.None);
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(2, chatId, "Omar", null, Cb("tg:cancelq"), null, null, MsgId(321)),
            CancellationToken.None);

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(3, chatId, "Omar", null, null, "category=design", null, MsgId(322)),
            CancellationToken.None);

        Assert.Equal(0, _api.RegisterCalls);
        var snapshot = await GetSubscriberSnapshotAsync(chatId);
        Assert.Equal(PendingInputKind.None, snapshot.PendingInput);
    }

    [Fact]
    public async Task Filter_CommandConsumesPending()
    {
        var chatId = Chat(9004);

        await _commands.HandleUpdateAsync(
            new TelegramUpdate(1, chatId, "Lina", "/filter", null, "/filter", null, MsgId(330)),
            CancellationToken.None);
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(2, chatId, "Lina", "/help", null, null, null, MsgId(331)),
            CancellationToken.None);
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(3, chatId, "Lina", null, null, "category=design", null, MsgId(332)),
            CancellationToken.None);

        Assert.Equal(0, _api.RegisterCalls);
    }

    [Fact]
    public async Task Filter_ResaveSameQuery_DoesNotDoubleCountSubscribers()
    {
        var chatId = Chat(9005);

        for (var i = 0; i < 2; i++)
        {
            await _commands.HandleUpdateAsync(
                new TelegramUpdate(i * 2 + 1, chatId, "Hany", "/filter", null, "/filter", null, MsgId(340 + i * 2)),
                CancellationToken.None);
            await _commands.HandleUpdateAsync(
                new TelegramUpdate(i * 2 + 2, chatId, "Hany", null, null, "category=design", null, MsgId(341 + i * 2)),
                CancellationToken.None);
        }

        Assert.Equal(1, _api.AdjustCalls);
        Assert.Single(await _subscriberQueries.ListAsync(chatId, CancellationToken.None));
    }

    [Fact]
    public async Task QueryFeed_Sync_EnqueuesAndDelivers_RegardlessOfPrefs()
    {
        var chatId = Chat(9100);
        var subscribers = new SqliteSubscriberRepository(_factory);

        await subscribers.SaveAsync(
            new SubscriberSnapshot(chatId, Ne("QueryUser"), LanguageTag.English, SubscriberState.Active,
                OnboardingStep.Complete, new HashSet<SourceId>(), new HashSet<NonEmptyString>(),
                PendingInputKind.None, PositiveLong.From(PlainLong.From(1))),
            CancellationToken.None);
        Assert.True(await _subscriberQueries.AddAsync(chatId,
            new SavedQueryRef("q1", SourceId.Mostaql, "category=design"), CancellationToken.None));

        _api.QueryProjects["q1"] = [Project()];

        var seen = await _sync.SyncOnceAsync(CancellationToken.None);
        Assert.Equal(1, seen.Value);
        Assert.Equal(1, _api.QueryFeedFetches);

        var sent = await _worker.DispatchDueAsync(CancellationToken.None);
        Assert.Equal(1, sent.Value);
        Assert.Contains("Build an app", _transport.Sent[^1].Text);
    }

    [Fact]
    public async Task QueryFeed_FlagOff_SkipsQuerySync()
    {
        var chatId = Chat(9101);
        var subscribers = new SqliteSubscriberRepository(_factory);
        var stores = new SqliteBotStores(_factory);
        var offFlags = new RuntimeFeatureFlagEvaluator(FeatureSurface.TelegramBot, TelegramFlags.Catalog);
        var sync = new FeedSyncService(_api, stores, stores, stores, _subscriberQueries, new TelegramFeatureFacade(offFlags),
            new TelegramOptions { DeliveryBatchSize = 50 });

        await subscribers.SaveAsync(
            new SubscriberSnapshot(chatId, Ne("OffUser"), LanguageTag.English, SubscriberState.Active,
                OnboardingStep.Complete, new HashSet<SourceId>(), new HashSet<NonEmptyString>(),
                PendingInputKind.None, PositiveLong.From(PlainLong.From(1))),
            CancellationToken.None);
        await _subscriberQueries.AddAsync(chatId,
            new SavedQueryRef("q1", SourceId.Mostaql, "category=design"), CancellationToken.None);
        _api.QueryProjects["q1"] = [Project()];

        await sync.SyncOnceAsync(CancellationToken.None);

        Assert.Equal(0, _api.QueryFeedFetches);
    }

    private async Task<SubscriberSnapshot> GetSubscriberSnapshotAsync(TelegramChatId chatId)
    {
        var repo = new SqliteSubscriberRepository(_factory);
        return (await repo.GetAsync(chatId, CancellationToken.None))!;
    }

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

    private sealed class FakeFieldSupport : IFieldSupportResolver
    {
        public IReadOnlyDictionary<TelegramProjectField, FieldSupport> ForSource(SourceId sourceId) =>
            Enum.GetValues<TelegramProjectField>().ToDictionary(f => f, _ => FieldSupport.Full);

        public Task RefreshAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeTransport : ITelegramTransport
    {
        public List<(TelegramChatId ChatId, string Text, object? Keyboard, object? UrlButtons)> Sent { get; } = [];
        public TelegramTransportResult<TelegramMessageId> NextResult { get; set; } =
            TelegramTransportResult<TelegramMessageId>.Ok(TelegramMessageId.From(PlainInt.From(1)));

        public Task<TelegramTransportResult<TelegramMessageId>> SendMessageAsync(
            TelegramChatId chatId, string htmlText,
            IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? keyboard,
            CancellationToken cancellationToken)
        {
            if (NextResult.Success)
            {
                Sent.Add((chatId, htmlText, keyboard, null));
            }

            return Task.FromResult(NextResult);
        }

        public Task<TelegramTransportResult<TelegramMessageId>> SendMessageWithButtonsAsync(
            TelegramChatId chatId, string htmlText,
            IReadOnlyList<IReadOnlyList<InlineButtonCell>>? keyboard,
            CancellationToken cancellationToken)
        {
            if (NextResult.Success)
            {
                Sent.Add((chatId, htmlText, keyboard, keyboard));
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

        public List<(string? LanguageCode, IReadOnlyList<BotCommandSpec> Commands)> CommandMenus { get; } = [];

        public Task<TelegramTransportResult<bool>> SetMyCommandsAsync(
            IReadOnlyList<BotCommandSpec> commands, string? languageCode, CancellationToken cancellationToken)
        {
            CommandMenus.Add((languageCode, commands));
            return Task.FromResult(TelegramTransportResult<bool>.Ok(true));
        }

        public Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
            long offset, int timeoutSeconds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TelegramUpdate>>([]);
    }

    private sealed class FakePlatformApi : IPlatformApiClient
    {
        public List<CachedProject> Projects { get; } = [];
        public Dictionary<string, List<CachedProject>> QueryProjects { get; } = new(StringComparer.Ordinal);
        public int SourceFetches { get; private set; }
        public int CategoryFetches { get; private set; }
        public int QueryFeedFetches { get; private set; }
        public int UpgradeIntentCalls { get; private set; }

        public Task<PlatformApiResult<ProjectPage>> FetchProjectsPageAsync(
            string? pageToken, string? filter, CancellationToken cancellationToken) =>
            Task.FromResult(PlatformApiResult<ProjectPage>.Ok(new ProjectPage(Projects, string.Empty)));

        public Task<PlatformApiResult<ProjectPage>> FetchQueryProjectsPageAsync(
            string queryId, string? pageToken, CancellationToken cancellationToken)
        {
            QueryFeedFetches++;
            var projects = QueryProjects.TryGetValue(queryId, out var list) ? list : [];
            return Task.FromResult(PlatformApiResult<ProjectPage>.Ok(new ProjectPage(projects, string.Empty)));
        }

        public Task<PlatformApiResult<SourceList>> FetchSourcesAsync(CancellationToken cancellationToken)
        {
            SourceFetches++;
            return Task.FromResult(PlatformApiResult<SourceList>.Ok(new SourceList([
                new SourceDescriptorDto(SourceId.Mostaql, Ne("Mostaql"), CurrencyIso.Usd, CurrencyPlacement.Suffix),
            ])));
        }

        public Task<PlatformApiResult<CategoryList>> FetchCategoriesAsync(CancellationToken cancellationToken)
        {
            CategoryFetches++;
            return Task.FromResult(PlatformApiResult<CategoryList>.Ok(new CategoryList([
                new CategoryDto("design", "تصميم", "Design"),
            ])));
        }

        public PlatformApiResult<SavedQueryRegistration>? RegisterResult { get; set; }
        public int RegisterCalls { get; private set; }
        public int AdjustCalls { get; private set; }
        public Queue<PlatformApiResult<SavedQueryRegistration>>? RegisterSequence { get; set; }

        public Task<PlatformApiResult<SavedQueryRegistration>> RegisterQueryAsync(
            string text, string? sourceId, string idempotencyKey, CancellationToken cancellationToken)
        {
            RegisterCalls++;
            if (RegisterSequence is { Count: > 0 } sequence)
            {
                return Task.FromResult(sequence.Dequeue());
            }

            return Task.FromResult(RegisterResult ?? PlatformApiResult<SavedQueryRegistration>.Ok(
                new SavedQueryRegistration("q1", "mostaql", "category=design", "active", 3, 1, true, false)));
        }

        public Task<PlatformApiResult<int>> AdjustQuerySubscribersAsync(
            string queryId, int delta, CancellationToken cancellationToken)
        {
            AdjustCalls++;
            return Task.FromResult(PlatformApiResult<int>.Ok(1));
        }

        public Task<PlatformApiResult<bool>> RecordUpgradeIntentAsync(
            TelegramChatId chatId, UpgradeActionKey actionKey, string idempotencyKey, CancellationToken cancellationToken)
        {
            UpgradeIntentCalls++;
            return Task.FromResult(PlatformApiResult<bool>.Ok(true));
        }
    }
}
