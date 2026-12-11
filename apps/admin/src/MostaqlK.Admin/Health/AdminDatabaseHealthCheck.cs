using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Configuration;
using MostaqlK.Services.Pipeline;

namespace MostaqlK.Admin.Health;

public sealed class AdminDatabaseHealthCheck(
    AdminOptions options,
    SourceReadiness readiness,
    IAnalyticsProjection projection,
    IHostApplicationLifetime lifetime) : IHealthCheck
{
    private static readonly string[] LiveTables =
    [
        "projects", "owners", "project_snapshots", "admin_schema_migrations", "admin_source_state", "admin_project_state",
        "admin_work_items", "job_runs", "audit_log",
    ];

    private static readonly string[] IdentityTables =
    [
        "AspNetUsers", "AspNetRoles", "AspNetUserRoles", "AspNetUserLogins",
        "AspNetUserTokens", "AspNetUserClaims", "AspNetRoleClaims", "__EFMigrationsHistory",
    ];

    private static readonly string[] HangfireTables =
    [
        "Job", "State", "JobQueue", "Server",
        "Set", "Hash", "List", "Counter",
    ];

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (lifetime.ApplicationStopping.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("The Admin host is shutting down.");
        }

        try
        {
            var stores = new[]
            {
                (Name: "Admin live", Path: options.LiveDatabasePath, Tables: LiveTables),
                (Name: "Identity", Path: options.IdentityDatabasePath, Tables: IdentityTables),
                (Name: "Hangfire", Path: options.HangfireDatabasePath, Tables: HangfireTables),
            };

            foreach (var store in stores)
            {
                if (!File.Exists(store.Path))
                {
                    return HealthCheckResult.Unhealthy($"The {store.Name} SQLite store is missing.");
                }

                using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = store.Path,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = false,
                    DefaultTimeout = 1,
                }.ToString());
                await connection.OpenAsync(cancellationToken);
                using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA quick_check;";
                var result = await command.ExecuteScalarAsync(cancellationToken) as string;
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    return HealthCheckResult.Unhealthy($"The {store.Name} SQLite quick_check failed.");
                }

                command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
                var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    tables.Add(reader.GetString(0));
                }

                var missing = store.Tables.Where(table => !tables.Contains(table)).ToArray();
                if (missing.Length > 0)
                {
                    return HealthCheckResult.Unhealthy(
                        $"The {store.Name} SQLite store is missing required tables: {string.Join(", ", missing)}.");
                }

                try
                {
                    using var writeProbe = new FileStream(
                        store.Path,
                        FileMode.Open,
                        FileAccess.ReadWrite,
                        FileShare.ReadWrite,
                        bufferSize: 1);
                }
                catch (UnauthorizedAccessException ex)
                {
                    return HealthCheckResult.Unhealthy($"The {store.Name} SQLite store is read-only.", ex);
                }
            }

            if (!Directory.Exists(options.KeysDirectory))
            {
                return HealthCheckResult.Unhealthy("Data Protection key directory is missing.");
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await readiness.WaitAsync(timeout.Token);
            var projectionStatus = await projection.GetStatusAsync(timeout.Token);
            if (projectionStatus.IsError.Value || !projectionStatus.Value.IsReady.Value)
            {
                return HealthCheckResult.Unhealthy("Admin analytics projection is unavailable.");
            }

            if (lifetime.ApplicationStopping.IsCancellationRequested)
            {
                return HealthCheckResult.Unhealthy("The Admin host is shutting down.");
            }

            return HealthCheckResult.Healthy();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("Source readiness or analytics did not complete within the health-check budget.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Admin storage or source readiness is unavailable.", ex);
        }
    }
}
