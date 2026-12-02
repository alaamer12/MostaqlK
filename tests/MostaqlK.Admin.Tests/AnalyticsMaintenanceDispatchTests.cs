using Hangfire;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using MostaqlK.Admin.Hangfire;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Security;
using MostaqlK.Admin.Services;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Sources.Mostaql;
using Xunit;

namespace MostaqlK.Admin.Tests;

public sealed class AnalyticsMaintenanceDispatchTests
{
    [Fact]
    public async Task Manual_maintenance_is_durably_queued_and_bound_to_hangfire()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-analytics-dispatch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var registry = new SourceRegistry([MostaqlSource.Instance]);
            var store = new AdminIngestionStore(
                new SqliteConnectionFactory(Path.Combine(directory, "admin_live.db")),
                registry);
            store.InitializeSources(registry.All.Select(source => source.Id));
            using var storage = HangfireStorageFactory.CreateStorage(Path.Combine(directory, "hangfire.db"));
            var client = new BackgroundJobClient(storage);
            var dispatcher = new AnalyticsMaintenanceDispatcher(
                store,
                client,
                new FakeAuditService(),
                NullLogger<AnalyticsMaintenanceDispatcher>.Instance);

            var result = await dispatcher.RunNowAsync("rebuild");

            Assert.True(result.IsOk);
            var run = await store.GetRunAsync(result.Value.OperationId, CancellationToken.None);
            Assert.NotNull(run);
            Assert.Equal("queued", run.Status);
            Assert.False(string.IsNullOrWhiteSpace(run.HangfireJobId));

            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(directory, "hangfire.db"),
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM Job;";
            Assert.True(Convert.ToInt32(command.ExecuteScalar()) >= 1);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Unsupported_maintenance_operation_is_rejected_before_enqueue()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-analytics-dispatch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var registry = new SourceRegistry([MostaqlSource.Instance]);
            var store = new AdminIngestionStore(
                new SqliteConnectionFactory(Path.Combine(directory, "admin_live.db")),
                registry);
            store.InitializeSources(registry.All.Select(source => source.Id));
            using var storage = HangfireStorageFactory.CreateStorage(Path.Combine(directory, "hangfire.db"));
            var dispatcher = new AnalyticsMaintenanceDispatcher(
                store,
                new BackgroundJobClient(storage),
                new FakeAuditService(),
                NullLogger<AnalyticsMaintenanceDispatcher>.Instance);

            var result = await dispatcher.RunNowAsync("unknown");

            Assert.True(result.IsError);
            Assert.Equal("ANALYTICS-JOB-001", result.Error.Code);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class FakeAuditService : IAdminAuditService
    {
        public Task RecordAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task RecordSystemAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
