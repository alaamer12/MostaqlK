using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services.Pipeline;
using MostaqlK.Services.Pipeline.DiffEngine;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using EngineDiffEngine = MostaqlK.Services.Pipeline.DiffEngine.DiffEngine;

namespace MostaqlK.Engine.Tests;

public sealed class BacklogPersistenceTests
{
    private static readonly SiteProjectId SiteProjectId = SiteProjectId.From(PlainLong.From(1001));
    private static readonly SourceProjectId ProjectKey = new(SourceId.Mostaql, SiteProjectId);

    [Fact]
    public async Task Backlog_failure_prevents_summary_and_enqueue_and_releases_in_flight()
    {
        await WithDatabaseAsync(async context =>
        {
            await context.ExecuteSqlAsync("""
                CREATE TRIGGER fail_backlog_insert
                BEFORE INSERT ON discovery_backlog
                BEGIN
                    SELECT RAISE(FAIL, 'synthetic backlog failure');
                END;
                """);

            var result = await context.Poll.PollOnceAsync();

            Assert.True(result.IsError.Value);
            Assert.Equal("DB-004", result.Error.Code.Value);
            Assert.Contains(nameof(ProjectRepository.AddToBacklogAsync), result.Error.InternalMessage.Value);
            Assert.Equal(0, context.Queue.Count.Value);
            Assert.False(context.Tracker.IsInFlight(ProjectKey).Value);
            await AssertNoProjectAsync(context);
            await AssertBacklogAsync(context, expected: false);
            Assert.True(context.Status.LastScanFailed.Value);
            Assert.Equal("DB-004", context.Status.LastScanErrorCode?.Value);
        });
    }

    [Fact]
    public async Task Summary_failure_releases_in_flight_and_preserves_durable_backlog()
    {
        await WithDatabaseAsync(async context =>
        {
            await context.ExecuteSqlAsync("""
                CREATE TRIGGER fail_summary_insert
                BEFORE INSERT ON projects
                BEGIN
                    SELECT RAISE(FAIL, 'synthetic summary failure');
                END;
                """);

            var result = await context.Poll.PollOnceAsync();

            Assert.True(result.IsError.Value);
            Assert.Equal("DB-002", result.Error.Code.Value);
            Assert.Contains(nameof(ProjectRepository.InsertSummaryAsync), result.Error.InternalMessage.Value);
            Assert.Equal(0, context.Queue.Count.Value);
            Assert.False(context.Tracker.IsInFlight(ProjectKey).Value);
            await AssertNoProjectAsync(context);
            await AssertBacklogAsync(context, expected: true);
            Assert.True(context.Status.LastScanFailed.Value);
            Assert.Equal("DB-002", context.Status.LastScanErrorCode?.Value);
        });
    }

    [Fact]
    public async Task Enqueue_failure_releases_in_flight_and_preserves_durable_backlog()
    {
        await WithDatabaseAsync(async context =>
        {
            context.Queue.Complete();

            var result = await context.Poll.PollOnceAsync();

            Assert.True(result.IsError.Value);
            Assert.IsType<ChannelClosedException>(result.Error.Cause);
            Assert.False(context.Tracker.IsInFlight(ProjectKey).Value);
            await AssertBacklogAsync(context, expected: true);
            var known = await context.Repository.GetKnownProjectIdsAsync(SourceId.Mostaql, [SiteProjectId]);
            Assert.True(known.IsOk.Value);
            Assert.Contains(ProjectKey, known.Value);
            Assert.True(context.Status.LastScanFailed.Value);
        });
    }

    [Fact]
    public async Task Cancellation_during_backlog_persistence_rethrows_and_releases_in_flight()
    {
        using var cancellation = new CancellationTokenSource();

        await WithDatabaseAsync(async context =>
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                context.Poll.PollOnceAsync(cancellation.Token));

            Assert.Equal(0, context.Queue.Count.Value);
            Assert.False(context.Tracker.IsInFlight(ProjectKey).Value);
            Assert.False(context.Status.IsScanning.Value);
            await AssertNoProjectAsync(context);
            await AssertBacklogAsync(context, expected: false);
        }, cancellation);
    }

    private static async Task WithDatabaseAsync(
        Func<TestContext, Task> test,
        CancellationTokenSource? cancelDuringDiff = null)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-backlog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var context = CreateContext(directory, cancelDuringDiff);
            await test(context);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private static TestContext CreateContext(string directory, CancellationTokenSource? cancelDuringDiff)
    {
        var databasePath = Path.Combine(directory, "test.db");
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(databasePath)));
        using (factory.CreateConnection()) { }

        var descriptor = MostaqlSource.Instance;
        var registry = new SourceRegistry([descriptor]);
        var repository = new ProjectRepository(factory, registry);
        var queue = new DiscoveryQueue();
        var tracker = new InFlightTracker();
        var status = new SourcePipelineStatus(descriptor.Id, registry);
        IKnownStateProvider inFlightProvider = cancelDuringDiff is null
            ? new InFlightSetProvider(tracker)
            : new CancelDuringDiffProvider(cancelDuringDiff);
        var diffEngine = new EngineDiffEngine(new SqliteCommittedProvider(repository), inFlightProvider);
        var discovery = new StubDiscovery(new ProjectSummary
        {
            Source = descriptor.Id,
            ProjectId = SiteProjectId,
            Title = ProjectTitle.From(PlainString.From("Synthetic project")),
            Url = ProjectUrl.From(PlainString.From("https://mostaql.com/project/1001-x")),
            Description = PlainString.From("Synthetic listing summary"),
            DiscoveredAt = UtcTimestamp.Now(),
        });
        var limiter = new TokenBucketRateLimiter(requestsPerMinute: RateLimitRpm.From(PlainInt.From(60)), safeRequests: PlainBool.False);
        var poll = new PollService(discovery, diffEngine, queue, tracker, repository, status, limiter);

        return new TestContext(databasePath, registry, repository, queue, tracker, status, poll, factory);
    }

    private static async Task AssertNoProjectAsync(TestContext context)
    {
        var known = await context.Repository.GetKnownProjectIdsAsync(SourceId.Mostaql, [SiteProjectId]);
        Assert.True(known.IsOk.Value);
        Assert.DoesNotContain(ProjectKey, known.Value);
    }

    private static async Task AssertBacklogAsync(TestContext context, bool expected)
    {
        var restartedRepository = new ProjectRepository(
            new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(context.DatabasePath))), context.Registry);
        var backlog = await restartedRepository.GetBacklogPageAsync(SourceId.Mostaql, null, PositiveInt.From(PlainInt.From(10)));
        Assert.True(backlog.IsOk.Value);
        if (expected)
        {
            Assert.Equal(ProjectKey, Assert.Single(backlog.Value.Items));
        }
        else
        {
            Assert.Empty(backlog.Value.Items);
        }
    }

    private sealed class TestContext(
        string databasePath,
        SourceRegistry registry,
        ProjectRepository repository,
        DiscoveryQueue queue,
        InFlightTracker tracker,
        SourcePipelineStatus status,
        PollService poll,
        SqliteConnectionFactory factory)
    {
        // boundary: file-system path consumed by System.IO/SQLite APIs
        public string DatabasePath { get; } = databasePath;
        public SourceRegistry Registry { get; } = registry;
        public ProjectRepository Repository { get; } = repository;
        public DiscoveryQueue Queue { get; } = queue;
        public InFlightTracker Tracker { get; } = tracker;
        public SourcePipelineStatus Status { get; } = status;
        public PollService Poll { get; } = poll;

        // boundary: ADO.NET/SQLite helper
        public async Task ExecuteSqlAsync(string sql)
        {
            using var connection = factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
    }

    private sealed class StubDiscovery(ProjectSummary summary) : ISourceDiscovery
    {
        public SourceId Source => summary.Source;

        public Task<Result<IReadOnlyList<ProjectSummary>>> DiscoverAsync(
            QueryString? queryParams,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<IReadOnlyList<ProjectSummary>>.Ok([summary]));
    }

    private sealed class CancelDuringDiffProvider(CancellationTokenSource cancellation) : IKnownStateProvider
    {
        public Task<IReadOnlySet<SourceProjectId>> GetKnownProjectIdsAsync(
            IReadOnlyCollection<SourceProjectId> candidates,
            CancellationToken cancellationToken = default)
        {
            cancellation.Cancel();
            return Task.FromResult<IReadOnlySet<SourceProjectId>>(new HashSet<SourceProjectId>());
        }
    }
}
