using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

public sealed class RuntimeRecoveryTests
{
    [Fact]
    public async Task Recovery_keeps_unbound_manual_runs_queued_and_fails_only_stale_running_runs()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-runtime-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(Path.Combine(directory, "admin_live.db"))));
            var registry = new SourceRegistry([MostaqlSource.Instance]);
            var store = new AdminIngestionStore(factory, registry);
            var queued = await store.CreateManualRunAsync(NonEmptyString.From(PlainString.From("pipeline")), MostaqlSource.Instance.Id, CancellationToken.None);
            var running = await store.CreateManualRunAsync(NonEmptyString.From(PlainString.From("pipeline")), null, CancellationToken.None);
            var lease = await store.StartRunAsync(NonEmptyString.From(PlainString.From("pipeline")), running.LogicalRunKey, null, NonEmptyString.From(PlainString.From("job-running")), CancellationToken.None);
            Assert.True(lease.CanExecute.Value);

            await ExecuteNonQueryAsync(
                factory,
                """
                UPDATE job_runs
                SET created_at_utc = @old
                WHERE logical_run_key IN (@key, @runningKey);
                """,
                ("@old", DateTimeOffset.UtcNow.Subtract(TimeSpan.FromHours(1)).ToString("O")),
                ("@key", queued.LogicalRunKey.Primitive.Value),
                ("@runningKey", running.LogicalRunKey.Primitive.Value));
            await ExecuteNonQueryAsync(
                factory,
                "UPDATE job_runs SET started_at_utc = @old WHERE logical_run_key = @runningKey;",
                ("@old", DateTimeOffset.UtcNow.Subtract(TimeSpan.FromHours(1)).ToString("O")),
                ("@runningKey", running.LogicalRunKey.Primitive.Value));

            await store.RecoverInterruptedRunsAsync(CancellationToken.None);

            var queuedAfterRecovery = await store.GetRunAsync(queued.LogicalRunKey, CancellationToken.None);
            var runningAfterRecovery = await store.GetRunAsync(running.LogicalRunKey, CancellationToken.None);
            Assert.NotNull(queuedAfterRecovery);
            Assert.NotNull(runningAfterRecovery);
            Assert.Equal(JobRunStatus.Queued, queuedAfterRecovery.Status);
            Assert.Null(queuedAfterRecovery.HangfireJobId);
            Assert.Equal(JobRunStatus.Failed, runningAfterRecovery.Status);
            Assert.Equal(FailureCode.From(PlainString.From("INGEST-JOB-002")), runningAfterRecovery.ErrorCode);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task ExecuteNonQueryAsync(
        SqliteConnectionFactory factory,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }
}
