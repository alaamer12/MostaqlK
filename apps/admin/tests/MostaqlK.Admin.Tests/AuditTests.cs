using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MostaqlK.Admin.Persistence;
using MostaqlK.Admin.Security;
using MostaqlK.Infrastructure.Database;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using Xunit;

namespace MostaqlK.Admin.Tests;

public sealed class AuditTests
{
    [Fact]
    public async Task Privileged_audit_record_contains_actor_target_outcome_and_correlation()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(Path.Combine(directory, "admin.db"))));
            await AdminSchemaInstaller.InstallAsync(factory);
            var context = new DefaultHttpContext { TraceIdentifier = "trace-123" };
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "administrator-1"),
                new Claim(ClaimTypes.Name, AccountGenerator.AdminEmail.Value),
            ], "test"));
            var accessor = new HttpContextAccessor { HttpContext = context };
            var audit = new AdminAuditService(factory, accessor, NullLogger<AdminAuditService>.Instance);

            await audit.RecordAsync("pipeline.pause", "mostaql", "success", payload: new { reason = "operator" });

            using var connection = factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT administrator_id, action, target, correlation_id, payload_json FROM audit_log;";
            using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal("administrator-1", reader.GetString(0));
            Assert.Equal("pipeline.pause", reader.GetString(1));
            Assert.Equal("mostaql", reader.GetString(2));
            Assert.Equal("trace-123", reader.GetString(3));
            Assert.Contains("success", reader.GetString(4));
            Assert.False(await reader.ReadAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Privileged_audit_failure_is_surfaced_instead_of_silently_succeeding()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(Path.Combine(directory, "admin.db"))));
            await AdminSchemaInstaller.InstallAsync(factory);
            using (var connection = factory.CreateConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "DROP TABLE audit_log;";
                command.ExecuteNonQuery();
            }

            var context = new DefaultHttpContext();
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "administrator-1"),
                new Claim(ClaimTypes.Name, AccountGenerator.AdminEmail.Value),
            ], "test"));
            var accessor = new HttpContextAccessor { HttpContext = context };
            var audit = new AdminAuditService(factory, accessor, NullLogger<AdminAuditService>.Instance);

            await Assert.ThrowsAsync<SqliteException>(() => audit.RecordAsync("pipeline.pause", "mostaql", "attempt"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task System_audit_failure_is_logged_without_rolling_back_committed_business_state()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(Path.Combine(directory, "admin.db"))));
            await AdminSchemaInstaller.InstallAsync(factory);
            using (var connection = factory.CreateConnection())
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    CREATE TABLE committed_business_state (id INTEGER PRIMARY KEY, value TEXT NOT NULL);
                    INSERT INTO committed_business_state (id, value) VALUES (1, 'committed');
                    DROP TABLE audit_log;
                    """;
                command.ExecuteNonQuery();
            }

            var logger = new RecordingLogger<AdminAuditService>();
            var audit = new AdminAuditService(factory, new HttpContextAccessor(), logger);

            await audit.RecordSystemAsync("pipeline.pause", "mostaql", "success");

            Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Critical);
            using var verification = factory.CreateConnection();
            using var verificationCommand = verification.CreateCommand();
            verificationCommand.CommandText = "SELECT value FROM committed_business_state WHERE id = 1;";
            Assert.Equal("committed", verificationCommand.ExecuteScalar());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed record LogEntry(LogLevel Level, string Message);

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true; // boundary: Microsoft.Extensions.Logging.ILogger signature
        // boundary: Microsoft.Extensions.Logging.ILogger signature
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add(new LogEntry(logLevel, formatter(state, exception)));
    }
}
