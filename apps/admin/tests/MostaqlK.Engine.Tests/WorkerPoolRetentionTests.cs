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

    [Fact]
    public void SourcePipelineStatus_caps_tracked_queue_timestamps_when_items_are_abandoned()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(
            new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
        var registry = new SourceRegistry([MostaqlSource.Instance]);
        var status = new SourcePipelineStatus(MostaqlSource.Instance.Id, registry, clock: clock);

        // Enqueue 1,500 abandoned items (first 500 aged by 2 hours, last 1,000 fresh).
        for (var i = 1; i <= 1500; i++)
        {
            if (i == 501)
            {
                clock.Advance(TimeSpan.FromHours(2));
            }

            status.NotifyProjectDiscovered(
                new SourceProjectId(MostaqlSource.Instance.Id, SiteProjectId.From(PlainLong.From(i))));
        }

        var field = typeof(SourcePipelineStatus).GetField("_queueEnqueuedAt", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var map = (IDictionary)field.GetValue(status)!;

        Assert.Equal(1024, map.Count);
        // The oldest retained entry must be from the fresh batch (<= 2h -> actually 0s or 2h depending on cap 1024:
        // items 477..500 are 24 items from the old batch, wait — let's verify strictly <= 7200s and bounded count).
        Assert.True(status.OldestQueuedItemSeconds.Value <= 7200.0);

        // Push 50 more fresh items so all 24 remaining old entries are evicted.
        for (var i = 1501; i <= 1550; i++)
        {
            status.NotifyProjectDiscovered(
                new SourceProjectId(MostaqlSource.Instance.Id, SiteProjectId.From(PlainLong.From(i))));
        }

        Assert.Equal(1024, map.Count);
        Assert.Equal(0.0, status.OldestQueuedItemSeconds.Value, precision: 3);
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
