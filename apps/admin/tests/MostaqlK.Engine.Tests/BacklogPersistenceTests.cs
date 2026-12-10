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
using EngineDiffEngine = MostaqlK.Services.Pipeline.DiffEngine.DiffEngine;

namespace MostaqlK.Engine.Tests;

public sealed class BacklogPersistenceTests
{
    private const long SiteProjectId = 1001;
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

            Assert.True(result.IsError);
            Assert.Equal("DB-004", result.Error.Code);
            Assert.Contains(nameof(ProjectRepository.AddToBacklogAsync), result.Error.InternalMessage);
            Assert.Equal(0, context.Queue.Count);
            Assert.False(context.Tracker.IsInFlight(ProjectKey));
            await AssertNoProjectAsync(context);
            await AssertBacklogAsync(context, expected: false);
            Assert.True(context.Status.LastScanFailed);
            Assert.Equal("DB-004", context.Status.LastScanErrorCode);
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

            Assert.True(result.IsError);
            Assert.Equal("DB-002", result.Error.Code);
            Assert.Contains(nameof(ProjectRepository.InsertSummaryAsync), result.Error.InternalMessage);
            Assert.Equal(0, context.Queue.Count);
            Assert.False(context.Tracker.IsInFlight(ProjectKey));
            await AssertNoProjectAsync(context);
            await AssertBacklogAsync(context, expected: true);
            Assert.True(context.Status.LastScanFailed);
            Assert.Equal("DB-002", context.Status.LastScanErrorCode);
        });
    }

    [Fact]
    public async Task Enqueue_failure_releases_in_flight_and_preserves_durable_backlog()
    {
        await WithDatabaseAsync(async context =>
        {
            context.Queue.Complete();

            var result = await context.Poll.PollOnceAsync();

            Assert.True(result.IsError);
            Assert.IsType<ChannelClosedException>(result.Error.Cause);
            Assert.False(context.Tracker.IsInFlight(ProjectKey));
            await AssertBacklogAsync(context, expected: true);
            var known = await context.Repository.GetKnownProjectIdsAsync(SourceId.Mostaql, [SiteProjectId]);
            Assert.True(known.IsOk);
            Assert.Contains(ProjectKey, known.Value);
            Assert.True(context.Status.LastScanFailed);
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

            Assert.Equal(0, context.Queue.Count);
            Assert.False(context.Tracker.IsInFlight(ProjectKey));
            Assert.False(context.Status.IsScanning);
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
        var factory = new SqliteConnectionFactory(databasePath);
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
            Title = "Synthetic project",
            Url = "https://mostaql.com/project/1001",
            Description = "Synthetic listing summary",
            DiscoveredAt = DateTimeOffset.UtcNow,
        });
        var limiter = new TokenBucketRateLimiter(requestsPerMinute: 60, safeRequests: false);
        var poll = new PollService(discovery, diffEngine, queue, tracker, repository, status, limiter);

        return new TestContext(databasePath, registry, repository, queue, tracker, status, poll, factory);
    }

    private static async Task AssertNoProjectAsync(TestContext context)
    {
        var known = await context.Repository.GetKnownProjectIdsAsync(SourceId.Mostaql, [SiteProjectId]);
        Assert.True(known.IsOk);
        Assert.DoesNotContain(ProjectKey, known.Value);
    }

    private static async Task AssertBacklogAsync(TestContext context, bool expected)
    {
        var restartedRepository = new ProjectRepository(
            new SqliteConnectionFactory(context.DatabasePath), context.Registry);
        var backlog = await restartedRepository.GetBacklogPageAsync(SourceId.Mostaql, null, 10);
        Assert.True(backlog.IsOk);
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
        public string DatabasePath { get; } = databasePath;
        public SourceRegistry Registry { get; } = registry;
        public ProjectRepository Repository { get; } = repository;
        public DiscoveryQueue Queue { get; } = queue;
        public InFlightTracker Tracker { get; } = tracker;
        public SourcePipelineStatus Status { get; } = status;
        public PollService Poll { get; } = poll;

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
            string? queryParams,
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
