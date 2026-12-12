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
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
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
                new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(Path.Combine(directory, "admin_live.db")))),
                registry);
            store.InitializeSources(registry.All.Select(source => source.Id));
            using var storage = HangfireStorageFactory.CreateStorage(FilePathBrand.From(PlainString.From(Path.Combine(directory, "hangfire.db"))));
            var client = new BackgroundJobClient(storage);
            var dispatcher = new AnalyticsMaintenanceDispatcher(
                store,
                client,
                new FakeAuditService(),
                NullLogger<AnalyticsMaintenanceDispatcher>.Instance);

            var result = await dispatcher.RunNowAsync(MaintenanceOperation.Rebuild);

            Assert.True(result.IsOk.Value);
            var run = await store.GetRunAsync(result.Value.OperationId, CancellationToken.None);
            Assert.NotNull(run);
            Assert.Equal(JobRunStatus.Queued, run.Status);
            Assert.False(string.IsNullOrWhiteSpace(run.HangfireJobId?.Value));

            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(directory, "hangfire.db"),
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM Job;";
            Assert.True(Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) >= 1);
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
                new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(Path.Combine(directory, "admin_live.db")))),
                registry);
            store.InitializeSources(registry.All.Select(source => source.Id));
            using var storage = HangfireStorageFactory.CreateStorage(FilePathBrand.From(PlainString.From(Path.Combine(directory, "hangfire.db"))));
            var dispatcher = new AnalyticsMaintenanceDispatcher(
                store,
                new BackgroundJobClient(storage),
                new FakeAuditService(),
                NullLogger<AnalyticsMaintenanceDispatcher>.Instance);

            var result = await dispatcher.RunNowAsync((MaintenanceOperation)999);

            Assert.True(result.IsError.Value);
            Assert.Equal("ANALYTICS-JOB-001", result.Error.Code.Value);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class FakeAuditService : IAdminAuditService
    {
        // boundary: IAdminAuditService contract is raw-string (src-owned interface)
        public Task RecordAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        // boundary: IAdminAuditService contract is raw-string (src-owned interface)
        public Task RecordSystemAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
