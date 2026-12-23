using System.Collections;
using System.Reflection;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Pipeline;
using MostaqlK.Services.Pipeline.WorkerPool;
using MostaqlK.Sources.Mostaql;
using MostaqlK.TestSupport;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class WorkerPoolRetentionTests
{
    [Fact]
    public async Task Reconfigure_removes_stopped_worker_slots_after_their_tasks_complete()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-worker-retention-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(Path.Combine(directory, "test.db"))));
            using (factory.CreateConnection()) { }
            var registry = new SourceRegistry([MostaqlSource.Instance]);
            var status = new SourcePipelineStatus(MostaqlSource.Instance.Id, registry);
            var pool = new WorkerPool(
                new DiscoveryQueue(),
                new UnusedEnrichment(),
                new InFlightTracker(),
                new ProjectRepository(factory, registry),
                new OwnerRepository(factory, registry),
                status,
                new UnusedNotificationDispatcher());

            Assert.True((await pool.StartAsync()).IsOk.Value);
            pool.Reconfigure(PositiveInt.From(PlainInt.From(1)));

            await Polling.PollUntilAsync(
                () => CountSlots(pool, "_stoppingWorkers") == 0 && CountSlots(pool, "_workers") == 1,
                TimeSpan.FromSeconds(5),
                TimeSpan.FromMilliseconds(10));

            Assert.Equal(1, CountSlots(pool, "_workers"));
            Assert.Equal(0, CountSlots(pool, "_stoppingWorkers"));
            await pool.StopAsync();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private static int CountSlots(WorkerPool pool, string fieldName)
    {
        var field = typeof(WorkerPool).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var slots = (IDictionary)field.GetValue(pool)!;
        return slots.Count;
    }

    private sealed class UnusedEnrichment : IEnrichmentService
    {
        public PlainBool DownloadAssets { get; set; }

        public Task<Result<ProjectDetails>> EnrichAsync(SourceProjectId projectId, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The retention test must not enrich work.");
    }

    private sealed class UnusedNotificationDispatcher : INotificationDispatcher
    {
        public IReadOnlyList<ProjectSummary> RecentHistory => [];
        public event Action? HistoryChanged { add { } remove { } }
        public void MarkHistoryAsRead() { }
        public void MarkHistoryAsRead(SourceId source) { }
        public void MarkItemAsRead(SourceProjectId projectId) { }
        public void SyncProjectReadState(SourceProjectId projectId, PlainBool isUnread) { }
        public void UpdateProjectSummary(ProjectSummary updated) { }
        public void ClearHistory() { }
        public Task HydrateForSourceAsync(SourceId source, PlainBool force = default, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        public Task<Result<PlainBool>> NotifyNewProjectsAsync(IReadOnlyList<ProjectSummary> projects, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
    }
}
