using System.Security.Cryptography;
using Hangfire;
using Hangfire.Common;
using Hangfire.Storage.SQLite;
using Hangfire.Storage.SQLite.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Hangfire;
using MostaqlK.Admin.Infrastructure.Memory;
using MostaqlK.Admin.Persistence;
using MostaqlK.Admin.Security;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

public sealed class AdminSecurityTests
{
    [Fact]
    public void Json_settings_round_trip_global_and_source_values()
    {
        var path = TempPath();
        try
        {
            var settings = new JsonSettingsRepository(path);
            var pollKey = SettingKey.From(MostaqlK.Types.Primitives.PlainString.From("poll"));
            var queryKey = SettingKey.From(MostaqlK.Types.Primitives.PlainString.From("query"));
            settings.SetGlobal(pollKey, 30);
            settings.Set(SourceId.Mostaql, queryKey, "category=design");

            var reloaded = new JsonSettingsRepository(path);
            Assert.Equal(30, reloaded.GetGlobal(pollKey, 0));
            Assert.Equal("category=design", reloaded.Get(SourceId.Mostaql, queryKey, string.Empty));
            Assert.True(reloaded.ContainsGlobal(pollKey).Value);
            Assert.True(reloaded.Contains(SourceId.Mostaql, queryKey).Value);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Corrupt_settings_are_preserved_and_writes_fail()
    {
        var path = TempPath();
        const string corrupt = "{not-json";
        File.WriteAllText(path, corrupt);
        try
        {
            var pollKey = SettingKey.From(MostaqlK.Types.Primitives.PlainString.From("poll"));
            var settings = new JsonSettingsRepository(path);
            Assert.Throws<IOException>(() => settings.GetGlobal(pollKey, 30));
            Assert.Throws<IOException>(() => settings.SetGlobal(pollKey, 60));
            Assert.Equal(corrupt, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Data_protection_secret_round_trips_and_rejects_foreign_purpose()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-admin-keys-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var services = new ServiceCollection();
            services.AddDataProtection()
                .SetApplicationName("MostaqlK.Admin.Tests")
                .PersistKeysToFileSystem(new DirectoryInfo(directory));
            using var provider = services.BuildServiceProvider();
            var protector = new DataProtectionSecretProtector(provider.GetRequiredService<IDataProtectionProvider>());
            var protectedValue = protector.Protect(NonEmptyString.From(PlainString.From("session=secret")));

            Assert.Equal("session=secret", protector.TryUnprotect(PlainString.From(protectedValue.Value))?.Value);
            Assert.NotEqual("session=secret", protectedValue.Value, StringComparer.Ordinal);
            var foreign = provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("foreign");
            Assert.Throws<CryptographicException>(() => foreign.Unprotect(protectedValue.Value));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Admin_options_use_isolated_data_paths_and_clamp_workers()
    {
        var options = new AdminOptions { DataRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-admin-keys-" + Guid.NewGuid().ToString("N")), HangfireWorkerCount = 99 };
        options.Validate();

        Assert.Equal(4, options.HangfireWorkerCount);
        Assert.Equal(Path.Combine(options.DataRoot, "admin_live.db"), options.LiveDatabasePath);
        Assert.Equal(Path.Combine(options.DataRoot, "identity.db"), options.IdentityDatabasePath);
        Assert.Equal(Path.Combine(options.DataRoot, "hangfire.db"), options.HangfireDatabasePath);
    }

    [Fact]
    public async Task Admin_operational_schema_is_idempotent_and_source_scoped()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-admin-schema-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(Path.Combine(directory, "admin.db"))));
            await AdminSchemaInstaller.InstallAsync(factory);
            await AdminSchemaInstaller.InstallAsync(factory);
            using var connection = factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT name FROM sqlite_master
                WHERE type = 'table' AND name IN
                ('project_bid_observations','telemetry_events','projection_watermarks','archive_manifest','audit_log','ingestion_outbox');
                """;
            var names = new HashSet<string>(StringComparer.Ordinal);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                names.Add(reader.GetString(0));
            }
            Assert.Equal(6, names.Count);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Hangfire_storage_serializes_shared_lock_connection_access()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-hangfire-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "hangfire.db");
        try
        {
            var options = new SQLiteStorageOptions { DistributedLockLifetime = TimeSpan.FromMilliseconds(100) };
            using var storage = new SQLiteStorage(HangfireStorageFactory.CreateConnectionFactory(FilePathBrand.From(PlainString.From(databasePath))), options);
            using var context = storage.CreateAndOpenConnection();
            using var distributedLock = SQLiteDistributedLock.Acquire("shared-connection", TimeSpan.FromSeconds(5), context, options);
            var heartbeats = 0;
            var heartbeat = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            distributedLock.Heartbeat += succeeded =>
            {
                if (succeeded && Interlocked.Increment(ref heartbeats) >= 3)
                {
                    heartbeat.TrySetResult();
                }
            };

            using var cancellation = new CancellationTokenSource();
            var writes = Task.Run(() =>
            {
                var batch = 0;
                while (!cancellation.IsCancellationRequested)
                {
                    var currentBatch = batch++;
                    for (var index = 0; index < 100; index++)
                    {
                        context.Database.Insert(new JobParameter
                        {
                            JobId = 1,
                            Name = $"batch-{currentBatch}-{index}",
                            Value = "value",
                        });
                    }
                }
            });

            var observedHeartbeat = await Task.WhenAny(heartbeat.Task, Task.Delay(TimeSpan.FromSeconds(10))) == heartbeat.Task;
            cancellation.Cancel();
            await writes;
            Assert.True(observedHeartbeat, "The distributed-lock heartbeat did not run.");
            Assert.True(heartbeats >= 3);
            using var verification = new SQLite.SQLiteConnection(databasePath);
            Assert.Equal("ok", verification.ExecuteScalar<string>("PRAGMA quick_check"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Missing_bootstrap_configuration_enters_health_only_mode()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var options = new AdminOptions { DataRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-admin-keys-" + Guid.NewGuid().ToString("N")) };

        var ready = await AdministratorBootstrap.InitializeAsync(services, options, CancellationToken.None);

        Assert.False(ready.Value);
    }

    [Fact]
    public void Trusted_proxy_defaults_exclude_public_clients()
    {
        var options = new AdminOptions { DataRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-admin-keys-" + Guid.NewGuid().ToString("N")) };
        options.Validate();

        Assert.Contains(options.TrustedProxyCidrs, cidr => string.Equals(cidr, "127.0.0.1/32", StringComparison.Ordinal));
        Assert.DoesNotContain(options.TrustedProxyCidrs, cidr => string.Equals(cidr, "0.0.0.0/0", StringComparison.Ordinal) || string.Equals(cidr, "::/0", StringComparison.Ordinal));
        foreach (var cidr in options.TrustedProxyCidrs)
        {
            var network = System.Net.IPNetwork.Parse(cidr);
            Assert.False(network.Contains(System.Net.IPAddress.Parse("8.8.8.8")));
        }
    }

    [Fact]
    public void Single_replica_storage_registers_recurring_jobs_without_provider_lock()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-hangfire-single-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "hangfire.db");
        try
        {
            using var storage = HangfireStorageFactory.CreateStorage(FilePathBrand.From(PlainString.From(databasePath)));
            var manager = new RecurringJobManager(storage);
            manager.AddOrUpdate("probe", Job.FromExpression<ProbeJob>(job => job.Run()), "* * * * *");
            using var connection = storage.GetConnection();
            using var distributedLock = connection.AcquireDistributedLock("probe", TimeSpan.FromSeconds(1));

            using var verification = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
            verification.Open();
            using var command = verification.CreateCommand();
            command.CommandText = "PRAGMA quick_check;";
            Assert.Equal("ok", command.ExecuteScalar());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Memory_governor_honors_explicit_container_limit()
    {
        const long limit = 512L * 1024 * 1024;
        var snapshot = new CgroupMemoryReader(PlainLong.From(limit)).Read();
        Assert.Equal(limit, snapshot.LimitBytes.Value);
        Assert.True(snapshot.IsContainerized.Value);
        Assert.True(snapshot.AvailableBytes.Value <= limit);
        Assert.InRange(snapshot.RecommendedDuckDbBytes.Value, 64L * 1024 * 1024, 128L * 1024 * 1024);
    }

    private sealed class ProbeJob
    {
        public void Run()
        {
            // Method intentionally left empty.
        }
    }

    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mostaqlk-admin-settings-" + Guid.NewGuid().ToString("N") + ".json");
}
