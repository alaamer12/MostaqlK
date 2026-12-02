using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Persistence;
using MostaqlK.Infrastructure.Database;
using Xunit;

namespace MostaqlK.Admin.Tests;

public sealed class StoreRestartTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mostaqlk-store-restart-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Operational_settings_and_data_protection_survive_new_store_instances()
    {
        Directory.CreateDirectory(_root);
        var options = new AdminOptions { DataRoot = _root };
        var factory = new SqliteConnectionFactory(options.LiveDatabasePath, ensureSchema: false);
        await AdminSchemaInstaller.InstallAsync(factory);
        using (var sqlite = factory.CreateConnection())
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = """
                INSERT INTO projects
                    (project_id, source_id, site_project_id, title, url, enrichment_status, discovered_at)
                VALUES
                    (704, 'mostaql', 704, 'Restart persistence synthetic', 'https://example.invalid/704', 'Enriched', '2026-11-28T10:00:00Z');
                """;
            command.ExecuteNonQuery();
        }

        var settings = new JsonSettingsRepository(options.SettingsPath);
        settings.SetGlobal("restart-marker", "persisted");
        var keysDirectory = Directory.CreateDirectory(options.KeysDirectory);
        string protectedValue;
        var provider = DataProtectionProvider.Create(keysDirectory);
        protectedValue = provider.CreateProtector("restart-test").Protect("synthetic-secret");

        SqliteConnection.ClearAllPools();
        var reopenedFactory = new SqliteConnectionFactory(options.LiveDatabasePath, ensureSchema: false);
        using (var sqlite = reopenedFactory.CreateConnection())
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "SELECT title FROM projects WHERE project_id = 704;";
            Assert.Equal("Restart persistence synthetic", await command.ExecuteScalarAsync());
        }

        var reopenedSettings = new JsonSettingsRepository(options.SettingsPath);
        Assert.Equal("persisted", reopenedSettings.GetGlobal("restart-marker", "missing"));
        var reopenedProvider = DataProtectionProvider.Create(keysDirectory);
        Assert.Equal("synthetic-secret", reopenedProvider.CreateProtector("restart-test").Unprotect(protectedValue));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
