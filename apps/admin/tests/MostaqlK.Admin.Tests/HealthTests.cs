using System.Net;
using DuckDB.NET.Data;
using Hangfire;
using Hangfire.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Hangfire;
using MostaqlK.Admin.Health;
using MostaqlK.Core;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

public sealed class HealthTests
{
    [Fact]
    public async Task Healthy_stores_readiness_and_analytics_report_ready()
    {
        using var fixture = new HealthFixture();

        var result = await fixture.Check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthCheckResult.Healthy().Status, result.Status);
    }

    [Fact]
    public async Task Real_Hangfire_schema_satisfies_readiness()
    {
        using var fixture = new HealthFixture();
        File.Delete(fixture.Options.HangfireDatabasePath);
        using (var storage = HangfireStorageFactory.CreateStorage(FilePathBrand.From(PlainString.From(fixture.Options.HangfireDatabasePath))))
        {
            var manager = new RecurringJobManager(storage);
            manager.AddOrUpdate("probe", Job.FromExpression<ProbeJob>(job => job.Run()), "* * * * *");
            using var connection = storage.GetConnection();
            Assert.NotNull(connection);
        }

        var result = await fixture.Check.CheckHealthAsync(new HealthCheckContext());

        Assert.True(result.Status == HealthCheckResult.Healthy().Status,
            $"{result.Description} {result.Exception}");
    }

    [Theory]
    [InlineData(StoreKind.Live)]
    [InlineData(StoreKind.Identity)]
    [InlineData(StoreKind.Hangfire)]
    public async Task Missing_store_is_unhealthy_and_is_not_created(StoreKind kind)
    {
        using var fixture = new HealthFixture();
        var path = fixture.MakeMissing(kind);

        var result = await fixture.Check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthCheckResult.Unhealthy().Status, result.Status);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(StoreKind.Live)]
    [InlineData(StoreKind.Identity)]
    [InlineData(StoreKind.Hangfire)]
    public async Task Empty_store_is_unhealthy_because_required_schema_is_missing(StoreKind kind)
    {
        using var fixture = new HealthFixture();
        fixture.MakeEmpty(kind);

        var result = await fixture.Check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthCheckResult.Unhealthy().Status, result.Status);
    }

    [Theory]
    [InlineData(StoreKind.Live)]
    [InlineData(StoreKind.Identity)]
    [InlineData(StoreKind.Hangfire)]
    public async Task Corrupt_store_is_unhealthy_and_preserved(StoreKind kind)
    {
        using var fixture = new HealthFixture();
        var path = fixture.MakeCorrupt(kind);

        var result = await fixture.Check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthCheckResult.Unhealthy().Status, result.Status);
        Assert.Equal("not-a-sqlite-database", File.ReadAllText(path));
    }

    [Theory]
    [InlineData(StoreKind.Live)]
    [InlineData(StoreKind.Identity)]
    [InlineData(StoreKind.Hangfire)]
    public async Task Locked_store_is_unhealthy(StoreKind kind)
    {
        using var fixture = new HealthFixture();
        using var locked = fixture.Lock(kind);

        var result = await fixture.Check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthCheckResult.Unhealthy().Status, result.Status);
    }

    [Theory]
    [InlineData(StoreKind.Live)]
    [InlineData(StoreKind.Identity)]
    [InlineData(StoreKind.Hangfire)]
    public async Task Read_only_store_is_unhealthy(StoreKind kind)
    {
        using var fixture = new HealthFixture();
        var path = fixture.PathFor(kind);
        var originalAttributes = File.GetAttributes(path);
        try
        {
            File.SetAttributes(path, originalAttributes | FileAttributes.ReadOnly);

            var result = await fixture.Check.CheckHealthAsync(new HealthCheckContext());

            Assert.Equal(HealthCheckResult.Unhealthy().Status, result.Status);
        }
        finally
        {
            File.SetAttributes(path, originalAttributes);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Analytics_failure_makes_readiness_unhealthy(bool errorResult) // boundary: xUnit InlineData supplies raw literals
    {
        using var fixture = new HealthFixture();
        fixture.Projection.Status = errorResult
            ? Result<ProjectionStatus>.Err(new DomainError(
                NonEmptyString.From(PlainString.From("TEST-ANALYTICS")),
                NonEmptyString.From(PlainString.From("analytics failed")),
                NonEmptyString.From(PlainString.From("analytics failed"))))
            : Result<ProjectionStatus>.Ok(new ProjectionStatus(
                PlainBool.From(false),
                NonNegativeInt.From(PlainInt.From(1)),
                null,
                null,
                NonNegativeLong.From(PlainLong.From(0L)),
                NonNegativeLong.From(PlainLong.From(0L)),
                NonNegativeInt.From(PlainInt.From(0)),
                FailureCode.From(PlainString.From("TEST-ANALYTICS"))));

        var result = await fixture.Check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthCheckResult.Unhealthy().Status, result.Status);
    }

    [Fact]
    public async Task Shutdown_makes_readiness_unhealthy_before_storage_checks()
    {
        using var fixture = new HealthFixture();
        fixture.Lifetime.StopApplication();

        var result = await fixture.Check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthCheckResult.Unhealthy().Status, result.Status);
        Assert.Contains("shutting down", result.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Readiness_endpoint_fails_closed_while_liveness_stays_responsive()
    {
        using var fixture = new HealthFixture();
        fixture.MakeMissing(StoreKind.Live);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(fixture.Options);
        builder.Services.AddSingleton(fixture.Readiness);
        builder.Services.AddSingleton<IAnalyticsProjection>(fixture.Projection);
        builder.Services.AddHealthChecks()
            .AddCheck("admin-live", () => HealthCheckResult.Healthy())
            .AddCheck<AdminDatabaseHealthCheck>("admin-ready");

        await using var app = builder.Build();
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = registration => string.Equals(registration.Name, "admin-live", StringComparison.Ordinal) });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = registration => string.Equals(registration.Name, "admin-ready", StringComparison.Ordinal) });
        await app.StartAsync();
        using var client = app.GetTestClient();

        using var live = await client.GetAsync("/health/live");
        using var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        await app.StopAsync();
    }

    public enum StoreKind
    {
        Live,
        Identity,
        Hangfire,
    }

    private sealed class HealthFixture : IDisposable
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

        public HealthFixture()
        {
            Root = Path.Combine(Path.GetTempPath(), "mostaqlk-admin-health-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Options = new AdminOptions { DataRoot = Root };
            Directory.CreateDirectory(Options.KeysDirectory);
            CreateDatabase(Options.LiveDatabasePath, LiveTables);
            CreateDatabase(Options.IdentityDatabasePath, IdentityTables);
            CreateDatabase(Options.HangfireDatabasePath, HangfireTables);
            Readiness = new SourceReadiness();
            Readiness.Initialize(() => Task.CompletedTask);
            Projection = new FakeProjection();
            Lifetime = new TestHostLifetime();
            Check = new AdminDatabaseHealthCheck(Options, Readiness, Projection, Lifetime);
        }

        // boundary: file-system path consumed by System.IO APIs
        public string Root { get; }
        public AdminOptions Options { get; }
        public SourceReadiness Readiness { get; }
        public FakeProjection Projection { get; }
        public TestHostLifetime Lifetime { get; }
        public AdminDatabaseHealthCheck Check { get; }

        // boundary: mirrors AdminOptions raw string database paths
        public string PathFor(StoreKind kind) => kind switch
        {
            StoreKind.Live => Options.LiveDatabasePath,
            StoreKind.Identity => Options.IdentityDatabasePath,
            StoreKind.Hangfire => Options.HangfireDatabasePath,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        // boundary: mirrors AdminOptions raw string database paths
        public string MakeMissing(StoreKind kind)
        {
            var path = PathFor(kind);
            File.Delete(path);
            return path;
        }

        public void MakeEmpty(StoreKind kind) => File.WriteAllBytes(PathFor(kind), []);

        // boundary: mirrors AdminOptions raw string database paths
        public string MakeCorrupt(StoreKind kind)
        {
            var path = PathFor(kind);
            File.WriteAllText(path, "not-a-sqlite-database");
            return path;
        }

        public SqliteConnection Lock(StoreKind kind)
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = PathFor(kind),
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "BEGIN EXCLUSIVE;";
            command.ExecuteNonQuery();
            return connection;
        }

        public void Dispose()
        {
            Lifetime.Dispose();
            SqliteConnection.ClearAllPools();
            Directory.Delete(Root, recursive: true);
        }

        private static void CreateDatabase(string path, IReadOnlyList<string> tables)
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false,
            }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = string.Join(";", tables.Select(table => $"CREATE TABLE \"{table}\" (id INTEGER PRIMARY KEY);"));
            command.ExecuteNonQuery();
        }
    }

    private sealed class ProbeJob
    {
        public void Run()
        {
            // Method intentionally left empty.
        }
    }

    private sealed class FakeProjection : IAnalyticsProjection
    {
        public Result<ProjectionStatus> Status { get; set; } = Result<ProjectionStatus>.Ok(
            new ProjectionStatus(
                PlainBool.From(true),
                NonNegativeInt.From(PlainInt.From(1)),
                UtcTimestamp.Now(),
                UtcTimestamp.Now(),
                NonNegativeLong.From(PlainLong.From(0L)),
                NonNegativeLong.From(PlainLong.From(0L)),
                NonNegativeInt.From(PlainInt.From(0)),
                null));

        public Task<Result<ProjectionStatus>> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Status);

        public Task<Result<AnalyticsReadLease>> AcquireReadLeaseAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Result<ProjectionStatus>> EnsureFreshAsync(TimeSpan maximumAge, CancellationToken cancellationToken = default, AnalyticsReadLease? readLease = null) =>
            throw new NotSupportedException();

        public Task<Result<ProjectionStatus>> RefreshAsync(CancellationToken cancellationToken = default, PlainBool rebuild = default) =>
            throw new NotSupportedException();

        public Task<Result<IReadOnlyList<AnalyticsRow>>> QueryRowsAsync(NonEmptyString sql, IReadOnlyList<AnalyticsParameter> parameters, PositiveInt maximumRows, CancellationToken cancellationToken = default, AnalyticsReadLease? readLease = null) =>
            throw new NotSupportedException();

        public Task<Result<NonNegativeLong>> StreamRowsAsync(NonEmptyString sql, IReadOnlyList<AnalyticsParameter> parameters, Func<DuckDBDataReader, CancellationToken, Task> consume, CancellationToken cancellationToken = default, AnalyticsReadLease? readLease = null) =>
            throw new NotSupportedException();

        public Task<Result<PlainBool>> CopyParquetAsync(NonEmptyString selectSql, IReadOnlyList<AnalyticsParameter> parameters, FilePathBrand destinationPath, CancellationToken cancellationToken = default, AnalyticsReadLease? readLease = null) =>
            throw new NotSupportedException();

        public Task<Result<PlainBool>> RebuildAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<Result<PlainBool>> ArchiveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<Result<PlainBool>> MaintainAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<Result<PlainBool>> RefreshRollupsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<Result<PlainBool>> CheckHealthAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class TestHostLifetime : IHostApplicationLifetime, IDisposable
    {
        private readonly CancellationTokenSource _stopping = new();

        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => _stopping.Token;
        public CancellationToken ApplicationStopped => _stopping.Token;

        public void StopApplication() => _stopping.Cancel();

        public void Dispose() => _stopping.Dispose();
    }
}
