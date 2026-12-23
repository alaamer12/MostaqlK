using MostaqlK.Infrastructure.Database;
using MostaqlK.Telegram.Application;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Infrastructure.Persistence;
using MostaqlK.Telegram.Ports;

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
    private BotCommandService _commands = null!;
    private FeedSyncService _sync = null!;
    private DeliveryWorkerService _worker = null!;

    public ValueTask InitializeAsync()
    {
        _factory = TelegramDatabase.CreateFactory(_dataRoot);
        using var connection = _factory.CreateConnection();

        var subscribers = new SqliteSubscriberRepository(_factory);
        var stores = new SqliteBotStores(_factory);
        _transport = new FakeTransport();
        _api = new FakePlatformApi();
        var options = new TelegramOptions { DeliveryBatchSize = 50 };
        var copy = BuiltInTelegramCopyPacks.Resolve("en");

        _commands = new BotCommandService(subscribers, _api, _transport, copy);
        _sync = new FeedSyncService(_api, stores, stores, stores, options);
        _worker = new DeliveryWorkerService(stores, _transport, options);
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

    [Fact]
    public async Task FullFlow_Onboard_Sync_Deliver()
    {
        const long chatId = 555;

        // /start → source picker
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(1, chatId, "Alice", "/start", null, "/start", null, 100),
            CancellationToken.None);
        Assert.Single(_transport.Sent);
        Assert.NotNull(_transport.Sent[0].Keyboard);

        // Toggle mostaql source, advance to categories, skip categories, confirm.
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(2, chatId, "Alice", null, "tg:src:mostaql", null, null, 101),
            CancellationToken.None);
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(3, chatId, "Alice", null, "tg:next", null, null, 102),
            CancellationToken.None);
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(4, chatId, "Alice", null, "tg:next", null, null, 103),
            CancellationToken.None);
        await _commands.HandleUpdateAsync(
            new TelegramUpdate(5, chatId, "Alice", null, "tg:ok", null, null, 104),
            CancellationToken.None);

        var sub = await new SqliteSubscriberRepository(_factory).GetAsync(chatId, CancellationToken.None);
        Assert.Equal(SubscriberState.Active, sub!.State);
        Assert.Contains("mostaql", sub.Sources);

        // Feed sync: one page, one project, empty next token.
        _api.Projects.Add(Project());
        var seen = await _sync.SyncOnceAsync(CancellationToken.None);
        Assert.Equal(1, seen);

        // Delivery: the active subscriber gets the alert.
        var sent = await _worker.DispatchDueAsync(CancellationToken.None);
        Assert.Equal(1, sent);
        var alert = _transport.Sent.Last();
        Assert.Contains("Build an app", alert.Text);
        Assert.Contains("https://mostaql.com/project/42", alert.Text);

        // Second dispatch: nothing left.
        Assert.Equal(0, await _worker.DispatchDueAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Delivery_RateLimit_SchedulesRetry()
    {
        const long chatId = 777;
        var subscribers = new SqliteSubscriberRepository(_factory);
        var stores = new SqliteBotStores(_factory);
        await subscribers.SaveAsync(
            new SubscriberSnapshot(chatId, "Bob", "en", SubscriberState.Active,
                OnboardingStep.Complete, new HashSet<string>(), new HashSet<string>(), 1),
            CancellationToken.None);
        await stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        await stores.EnqueueMatchesAsync(Project(), CancellationToken.None);

        _transport.NextResult = new TelegramTransportResult<long>(
            false, 0, TelegramErrors.TelegramRateLimited(), RetryAfterSeconds: 30);

        var sent = await _worker.DispatchDueAsync(CancellationToken.None);
        Assert.Equal(0, sent);

        // Row is retryable — immediate re-claim must skip it (next_retry in the future).
        var claimed = await stores.ClaimDueAsync(10, CancellationToken.None);
        Assert.Empty(claimed);
    }

    private static CachedProject Project() =>
        new("mostaql", "42", "Build an app", "We need a mobile app.",
            "design", "$500", "100", "900", "USD", 5, "7 days", "4.8",
            "https://mostaql.com/project/42", "2026-12-20T00:00:00Z", ["design"]);

    private sealed class FakeTransport : ITelegramTransport
    {
        public List<(long ChatId, string Text, object? Keyboard)> Sent { get; } = [];
        public TelegramTransportResult<long> NextResult { get; set; } = new(true, 1, null);

        public Task<TelegramTransportResult<long>> SendMessageAsync(
            long chatId, string htmlText,
            IReadOnlyList<IReadOnlyList<(string Label, string CallbackData)>>? keyboard,
            CancellationToken cancellationToken)
        {
            if (NextResult.Success)
            {
                Sent.Add((chatId, htmlText, keyboard));
            }

            return Task.FromResult(NextResult);
        }

        public Task<TelegramTransportResult<bool>> EditMessageAsync(
            long chatId, long messageId, string htmlText,
            IReadOnlyList<IReadOnlyList<(string Label, string CallbackData)>>? keyboard,
            CancellationToken cancellationToken) =>
            Task.FromResult(new TelegramTransportResult<bool>(true, true, null));

        public Task AnswerCallbackAsync(string callbackQueryId, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
            long offset, int timeoutSeconds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TelegramUpdate>>([]);
    }

    private sealed class FakePlatformApi : IPlatformApiClient
    {
        public List<CachedProject> Projects { get; } = [];

        public Task<PlatformApiResult<ProjectPage>> FetchProjectsPageAsync(
            string? pageToken, string? filter, CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformApiResult<ProjectPage>(
                true, new ProjectPage(Projects, string.Empty), null));

        public Task<PlatformApiResult<SourceList>> FetchSourcesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformApiResult<SourceList>(
                true, new SourceList([new SourceDescriptorDto("mostaql", "Mostaql", "USD", "suffix")]), null));

        public Task<PlatformApiResult<CategoryList>> FetchCategoriesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformApiResult<CategoryList>(
                true, new CategoryList([new CategoryDto("design", "تصميم", "Design")]), null));
    }
}
