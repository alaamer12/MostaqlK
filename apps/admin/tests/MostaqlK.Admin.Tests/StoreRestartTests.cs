using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Persistence;
using MostaqlK.Infrastructure.Database;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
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
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(options.LiveDatabasePath)), ensureSchema: false);
        await AdminSchemaInstaller.InstallAsync(factory);
        using (var sqlite = factory.CreateConnection())
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = $"""
                INSERT INTO projects
                    (project_id, source_id, site_project_id, title, url, budget, delivery_days,
                     project_status, client_name, enrichment_status, discovered_at, enriched_at)
                VALUES
                    (704, 'mostaql', 704, 'Restart persistence synthetic', '{InertUrlGenerator.SiteProject(704)}',
                     '150', 7, 'Open', 'Synthetic owner', 'Enriched', '2026-11-28T10:00:00Z', '2026-11-28T10:01:00Z');
                """;
            command.ExecuteNonQuery();
        }

        var markerKey = MostaqlK.Types.Brands.SettingKey.From(MostaqlK.Types.Primitives.PlainString.From("restart-marker"));
        var settings = new JsonSettingsRepository(options.SettingsPath);
        settings.SetGlobal(markerKey, "persisted");
        var keysDirectory = Directory.CreateDirectory(options.KeysDirectory);
        string protectedValue;
        var provider = DataProtectionProvider.Create(keysDirectory);
        protectedValue = provider.CreateProtector("restart-test").Protect("synthetic-secret");

        SqliteConnection.ClearAllPools();
        var reopenedFactory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(options.LiveDatabasePath)), ensureSchema: false);
        using (var sqlite = reopenedFactory.CreateConnection())
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "SELECT title FROM projects WHERE project_id = 704;";
            Assert.Equal("Restart persistence synthetic", await command.ExecuteScalarAsync());
        }

        var reopenedSettings = new JsonSettingsRepository(options.SettingsPath);
        Assert.Equal("persisted", reopenedSettings.GetGlobal(markerKey, "missing"));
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
