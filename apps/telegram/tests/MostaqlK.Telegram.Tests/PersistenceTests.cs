using MostaqlK.Infrastructure.Database;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Infrastructure.Persistence;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Tests;

/// <summary>
/// Ring 2: real-engine tests against a temp telegram.sv1.db — schema module applies,
/// subscriber prefs round-trip through the 3NF sidecar tables, and the delivery
/// ledger enqueues/claims/marks correctly with post-increment attempt counts.
/// </summary>
public sealed class PersistenceTests : IAsyncLifetime
{
    private readonly string _dataRoot = Path.Combine(
        Path.GetTempPath(), "mostaqlk-tg-tests", Guid.NewGuid().ToString("N"));

    private SqliteConnectionFactory _factory = null!;
    private SqliteSubscriberRepository _subscribers = null!;
    private SqliteSubscriberQueryRepository _queries = null!;
    private SqliteBotStores _stores = null!;

    public ValueTask InitializeAsync()
    {
        _factory = TelegramDatabase.CreateFactory(_dataRoot);
        using var connection = _factory.CreateConnection();
        _subscribers = new SqliteSubscriberRepository(_factory);
        _queries = new SqliteSubscriberQueryRepository(_factory, _subscribers);
        _stores = new SqliteBotStores(_factory);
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
    private static SourceId Src(string wire) => SourceId.From(PlainString.From(wire));
    private static NonEmptyString Ne(string value) => NonEmptyString.From(PlainString.From(value));
    private static PlainString Ps(string value) => PlainString.From(value);

    private static SubscriberSnapshot ActiveSubscriber(long chatId = 111) =>
        new(Chat(chatId), Ne("Test User"), LanguageTag.Arabic, SubscriberState.Active, OnboardingStep.Complete,
            new HashSet<SourceId> { Src("mostaql") },
            new HashSet<NonEmptyString> { Ne("design") },
            PendingInputKind.None,
            PositiveLong.From(PlainLong.From(1)));

    private static CachedProject Project(long siteProjectId = 42, string source = "mostaql") =>
        new(Src(source),
            SiteProjectId.From(PlainLong.From(siteProjectId)),
            ProjectTitle.From(Ps("Build an app")),
            Ps("We need a mobile app. It should be fast."),
            Ps("design"),
            Ps("$500"),
            Ps("100"),
            Ps("900"),
            CurrencyIso.Usd,
            ProposalCount.From(PlainInt.From(5)),
            Ps("7 days"),
            Ps("4.8"),
            CanonicalProjectUrl.From(Ps($"https://mostaql.com/project/{siteProjectId}-build-an-app")),
            UtcTimestamp.From(UtcInstant.From(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero))),
            [SkillName.From(Ps("design")), SkillName.From(Ps("flutter"))]);

    [Fact]
    public async Task Subscriber_RoundTrips_Prefs()
    {
        var sub = ActiveSubscriber();
        await _subscribers.SaveAsync(sub, CancellationToken.None);

        var loaded = await _subscribers.GetAsync(Chat(111), CancellationToken.None);
        Assert.NotNull(loaded);
        Assert.Equal(SubscriberState.Active, loaded.State);
        Assert.Contains(Src("mostaql"), loaded.Sources);
        Assert.Contains(Ne("design"), loaded.Categories);
        Assert.Equal(LanguageTag.Arabic, loaded.LanguageTag);
    }

    [Fact]
    public async Task Subscriber_Missing_ReturnsNull()
    {
        Assert.Null(await _subscribers.GetAsync(Chat(999), CancellationToken.None));
    }

    [Fact]
    public async Task Subscriber_ListActive_FiltersState()
    {
        await _subscribers.SaveAsync(ActiveSubscriber(1), CancellationToken.None);
        await _subscribers.SaveAsync(
            ActiveSubscriber(2) with { State = SubscriberState.Paused }, CancellationToken.None);

        var active = await _subscribers.ListActiveAsync(CancellationToken.None);
        Assert.Single(active);
        Assert.Equal(1, active[0].ChatId.Primitive.Value);
    }

    [Fact]
    public async Task Subscriber_MarkBlocked_StopsMatching()
    {
        await _subscribers.SaveAsync(ActiveSubscriber(7), CancellationToken.None);
        await _subscribers.MarkBlockedAsync(Chat(7), CancellationToken.None);
        var loaded = await _subscribers.GetAsync(Chat(7), CancellationToken.None);
        Assert.Equal(SubscriberState.Blocked, loaded!.State);
    }

    [Fact]
    public async Task Ledger_EnqueueOnlyMatchingSubscribers()
    {
        await _subscribers.SaveAsync(ActiveSubscriber(1), CancellationToken.None);
        await _subscribers.SaveAsync(
            ActiveSubscriber(2) with
            {
                Sources = new HashSet<SourceId> { Src("nafezly") },
                Categories = new HashSet<NonEmptyString> { Ne("design") },
            },
            CancellationToken.None);
        await _subscribers.SaveAsync(
            ActiveSubscriber(3) with { Categories = new HashSet<NonEmptyString> { Ne("writing") } },
            CancellationToken.None);

        await _stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        var enqueued = await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);
        Assert.Equal(1, enqueued);

        var again = await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);
        Assert.Equal(0, again);
    }

    [Fact]
    public async Task Ledger_ClaimAndMarkSent()
    {
        await _subscribers.SaveAsync(ActiveSubscriber(1), CancellationToken.None);
        await _stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);

        var claimed = await _stores.ClaimDueAsync(10, CancellationToken.None);
        Assert.Single(claimed);
        Assert.Equal(1, claimed[0].ChatId.Primitive.Value);
        Assert.Equal("Build an app", claimed[0].Project.Title.Primitive.Value);
        Assert.Equal(LanguageTag.Arabic, claimed[0].LanguageTag);
        Assert.Equal(1, claimed[0].AttemptCount);

        await _stores.MarkSentAsync(Chat(1), Src("mostaql"), "42",
            TelegramMessageId.From(PlainInt.From(555)), CancellationToken.None);

        var second = await _stores.ClaimDueAsync(10, CancellationToken.None);
        Assert.Empty(second);
    }

    [Fact]
    public async Task Ledger_ClaimedRow_IsInvisible_UntilLeaseExpires()
    {
        await _subscribers.SaveAsync(ActiveSubscriber(1), CancellationToken.None);
        await _stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);

        var first = await _stores.ClaimDueAsync(10, CancellationToken.None);
        Assert.Single(first);
        Assert.Equal(1, first[0].AttemptCount);

        var second = await _stores.ClaimDueAsync(10, CancellationToken.None);
        Assert.Empty(second);

        using (var connection = _factory.CreateConnection())
        using (var expire = connection.CreateCommand())
        {
            expire.CommandText = "UPDATE telegram_delivery_ledger SET next_retry_at_utc = $past;";
            expire.Parameters.AddWithValue("$past", "2000-01-01T00:00:00.0000000+00:00");
            await expire.ExecuteNonQueryAsync();
        }

        var third = await _stores.ClaimDueAsync(10, CancellationToken.None);
        Assert.Single(third);
        Assert.Equal(2, third[0].AttemptCount); // post-increment attempt count
    }

    [Fact]
    public async Task Ledger_Retryable_ReappearsAfterDue()
    {
        await _subscribers.SaveAsync(ActiveSubscriber(1), CancellationToken.None);
        await _stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);
        await _stores.ClaimDueAsync(10, CancellationToken.None);

        var past = DateTimeOffset.UtcNow.AddMinutes(-1);
        await _stores.MarkRetryableAsync(Chat(1), Src("mostaql"), "42", 1, past, "TG-004", CancellationToken.None);

        var claimed = await _stores.ClaimDueAsync(10, CancellationToken.None);
        Assert.Single(claimed);
        Assert.Equal(2, claimed[0].AttemptCount);
    }

    [Fact]
    public async Task Ledger_Permanent_NeverReappears()
    {
        await _subscribers.SaveAsync(ActiveSubscriber(1), CancellationToken.None);
        await _stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);
        await _stores.ClaimDueAsync(10, CancellationToken.None);

        await _stores.MarkPermanentAsync(Chat(1), Src("mostaql"), "42", 5, "TG-003", CancellationToken.None);
        var claimed = await _stores.ClaimDueAsync(10, CancellationToken.None);
        Assert.Empty(claimed);
    }

    [Fact]
    public async Task Cursor_RoundTrips_AndResets()
    {
        Assert.Null(await _stores.GetTokenAsync("projects", CancellationToken.None));
        await _stores.SaveTokenAsync("projects", "tok-123", CancellationToken.None);
        Assert.Equal("tok-123", await _stores.GetTokenAsync("projects", CancellationToken.None));
        await _stores.SaveTokenAsync("projects", "tok-456", CancellationToken.None);
        Assert.Equal("tok-456", await _stores.GetTokenAsync("projects", CancellationToken.None));
        await _stores.ResetTokenAsync("projects", CancellationToken.None);
        Assert.Null(await _stores.GetTokenAsync("projects", CancellationToken.None));
    }

    [Fact]
    public async Task Skills_RoundTrip_ThroughSidecar()
    {
        await _stores.UpsertProjectsAsync([Project()], CancellationToken.None);
        var claimed = await PrepareClaimAsync();
        Assert.Contains(SkillName.From(Ps("flutter")), claimed.Project.Skills);
    }

    [Fact]
    public async Task SubscriberQueries_AddListCountRemove_RoundTrip()
    {
        var chat = Chat(21);
        await _subscribers.SaveAsync(ActiveSubscriber(21), CancellationToken.None);
        var query = new SavedQueryRef("q1", Src("mostaql"), "category=design&sort=latest");

        Assert.True(await _queries.AddAsync(chat, query, CancellationToken.None));
        Assert.False(await _queries.AddAsync(chat, query, CancellationToken.None));

        var listed = await _queries.ListAsync(chat, CancellationToken.None);
        Assert.Single(listed);
        Assert.Equal("q1", listed[0].QueryId);
        Assert.Equal("category=design&sort=latest", listed[0].QueryText);
        Assert.Equal(1, await _queries.CountAsync(chat, CancellationToken.None));

        Assert.True(await _queries.RemoveAsync(chat, "q1", CancellationToken.None));
        Assert.False(await _queries.RemoveAsync(chat, "q1", CancellationToken.None));
        Assert.Empty(await _queries.ListAsync(chat, CancellationToken.None));
    }

    [Fact]
    public async Task SubscriberQueries_DistinctIds_AndActiveSubscribers()
    {
        var chatA = Chat(31);
        var chatB = Chat(32);
        var pausedChat = Chat(33);
        await _subscribers.SaveAsync(ActiveSubscriber(31), CancellationToken.None);
        await _subscribers.SaveAsync(ActiveSubscriber(32), CancellationToken.None);
        await _subscribers.SaveAsync(
            ActiveSubscriber(33) with { State = SubscriberState.Paused }, CancellationToken.None);

        await _queries.AddAsync(chatA, new SavedQueryRef("q1", Src("mostaql"), "a=1"), CancellationToken.None);
        await _queries.AddAsync(chatA, new SavedQueryRef("q2", Src("nafezly"), "b=2"), CancellationToken.None);
        await _queries.AddAsync(chatB, new SavedQueryRef("q1", Src("mostaql"), "a=1"), CancellationToken.None);
        await _queries.AddAsync(pausedChat, new SavedQueryRef("q1", Src("mostaql"), "a=1"), CancellationToken.None);

        var distinct = await _queries.ListDistinctQueryIdsAsync(CancellationToken.None);
        Assert.Equal(2, distinct.Count);
        Assert.Contains("q1", distinct, StringComparer.Ordinal);
        Assert.Contains("q2", distinct, StringComparer.Ordinal);

        var holders = await _queries.ListSubscribersAsync("q1", CancellationToken.None);
        Assert.Equal(2, holders.Count);
        Assert.All(holders, h => Assert.Equal(SubscriberState.Active, h.State));
    }

    [Fact]
    public async Task Subscriber_PendingInput_RoundTrips()
    {
        var pending = ActiveSubscriber(41) with { PendingInput = PendingInputKind.Query };
        await _subscribers.SaveAsync(pending, CancellationToken.None);

        var loaded = await _subscribers.GetAsync(Chat(41), CancellationToken.None);
        Assert.Equal(PendingInputKind.Query, loaded!.PendingInput);
    }

    private async Task<DeliveryRow> PrepareClaimAsync()
    {
        await _subscribers.SaveAsync(ActiveSubscriber(9), CancellationToken.None);
        await _stores.EnqueueMatchesAsync(Project(), CancellationToken.None);
        var rows = await _stores.ClaimDueAsync(10, CancellationToken.None);
        return rows.Single(r => r.ChatId.Primitive.Value == 9);
    }
}
