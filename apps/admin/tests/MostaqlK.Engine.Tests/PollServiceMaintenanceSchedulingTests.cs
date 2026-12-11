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

/// <summary>
/// The desktop's maintenance step is <c>AppPaths.PurgeOldLogs(7)</c>, which walks every sibling
/// version folder under the app-data root — dozens of directories on a machine that has been rebuilt
/// through many tags. The baseline poll loop handed it to the thread pool; the extraction inlined it,
/// so a slow disk stalled the cycle that is supposed to notice new projects within a minute.
/// </summary>
public sealed class PollServiceMaintenanceSchedulingTests
{
    [Fact]
    public async Task Maintenance_does_not_hold_the_poll_loop()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-poll-maintenance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(Path.Combine(directory, "test.db"))));
            using (factory.CreateConnection()) { }

            var descriptor = MostaqlSource.Instance;
            var registry = new SourceRegistry([descriptor]);
            var discovery = new EmptyDiscovery(descriptor.Id);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var poll = new PollService(
                discovery,
                new EngineDiffEngine(new EmptyKnownState(), new EmptyKnownState()),
                new DiscoveryQueue(),
                new InFlightTracker(),
                new ProjectRepository(factory, registry),
                new SourcePipelineStatus(descriptor.Id, registry),
                new TokenBucketRateLimiter(requestsPerMinute: RateLimitRpm.From(PlainInt.From(600)), safeRequests: PlainBool.False),
                maintenance: () =>
                {
                    entered.TrySetResult();
                    blocked.Task.Wait(TimeSpan.FromSeconds(30));
                });
            // The timer never fires during the test: only an explicit "check now" advances the loop.
            poll.PollIntervalSeconds = PollIntervalSeconds.From(PlainInt.From(3600));

            Assert.True((await poll.StartAsync()).IsOk.Value);
            try
            {
                var deadline = DateTimeOffset.UtcNow.AddSeconds(20);
                while (!entered.Task.IsCompleted && DateTimeOffset.UtcNow < deadline)
                {
                    poll.RequestCheckNow();
                    await Task.Delay(20);
                }

                Assert.True(entered.Task.IsCompleted, "The poll loop never reached its maintenance step.");

                var cyclesBefore = discovery.Cycles;
                deadline = DateTimeOffset.UtcNow.AddSeconds(20);
                while (discovery.Cycles.Value <= cyclesBefore.Value && DateTimeOffset.UtcNow < deadline)
                {
                    poll.RequestCheckNow();
                    await Task.Delay(20);
                }

                Assert.True(
                    discovery.Cycles.Value > cyclesBefore.Value,
                    "The poll loop was stalled inside the maintenance call instead of scheduling it away.");
            }
            finally
            {
                blocked.TrySetResult();
                await poll.StopAsync();
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class EmptyDiscovery(SourceId source) : ISourceDiscovery
    {
        private int _cycles;

        public SourceId Source => source;

        public NonNegativeInt Cycles => NonNegativeInt.From(PlainInt.From(Volatile.Read(ref _cycles)));

        public Task<Result<IReadOnlyList<ProjectSummary>>> DiscoverAsync(
            QueryString? queryParams,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _cycles);
            return Task.FromResult(Result<IReadOnlyList<ProjectSummary>>.Ok([]));
        }
    }

    private sealed class EmptyKnownState : IKnownStateProvider
    {
        public Task<IReadOnlySet<SourceProjectId>> GetKnownProjectIdsAsync(
            IReadOnlyCollection<SourceProjectId> candidates,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<SourceProjectId>>(new HashSet<SourceProjectId>());
    }
}
