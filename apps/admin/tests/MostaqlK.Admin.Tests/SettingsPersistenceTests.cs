using MostaqlK.Admin.Persistence;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;

namespace MostaqlK.Admin.Tests;

public sealed class SettingsPersistenceTests
{
    [Fact]
    public void Failed_temp_write_does_not_publish_the_candidate_values()
    {
        var blockerPath = Path.Combine(Path.GetTempPath(), "mostaqlk-settings-blocker-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blockerPath, "not-a-directory");
        try
        {
            var settings = new JsonSettingsRepository(Path.Combine(blockerPath, "settings.json"));

            Assert.ThrowsAny<IOException>(() => settings.SetGlobal("poll", 30));

            Assert.Equal(10, settings.GetGlobal("poll", 10));
            Assert.Equal("not-a-directory", File.ReadAllText(blockerPath));
        }
        finally
        {
            File.Delete(blockerPath);
        }
    }

    [Fact]
    public void Failed_source_save_preserves_the_global_fallback()
    {
        var path = Path.Combine(Path.GetTempPath(), "mostaqlk-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var settings = new JsonSettingsRepository(path);
            settings.SetGlobal("poll", 10);

            using var blocker = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            var saveError = Record.Exception(() => settings.Set(SourceId.Mostaql, "poll", 30));
            Assert.True(saveError is IOException or UnauthorizedAccessException,
                $"Expected the locked target file to reject replacement, but got {saveError?.GetType().Name ?? "no exception"}.");
            Assert.Equal(10, settings.Get(SourceId.Mostaql, "poll", -1));
            blocker.Dispose();

            var reloaded = new JsonSettingsRepository(path);
            Assert.Equal(10, reloaded.Get(SourceId.Mostaql, "poll", -1));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Wrong_value_type_fails_closed_and_preserves_the_file()
    {
        var path = Path.Combine(Path.GetTempPath(), "mostaqlk-settings-" + Guid.NewGuid().ToString("N") + ".json");
        const string corrupt = """{"global:poll":"thirty"}""";
        File.WriteAllText(path, corrupt);
        try
        {
            var settings = new JsonSettingsRepository(path);

            var readError = Assert.Throws<IOException>(() => settings.GetGlobal("poll", 30));
            Assert.Contains("poll", readError.Message);
            Assert.Throws<IOException>(() => settings.SetGlobal("poll", 60));
            Assert.Equal(corrupt, File.ReadAllText(path));

            var reloaded = new JsonSettingsRepository(path);
            Assert.Throws<IOException>(() => reloaded.GetGlobal("poll", 30));
            Assert.Equal(corrupt, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Failed_atomic_replace_keeps_memory_and_disk_at_the_last_committed_values()
    {
        var path = Path.Combine(Path.GetTempPath(), "mostaqlk-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var settings = new JsonSettingsRepository(path);
            settings.SetGlobal("committed", 1);

            using var blocker = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            var saveError = Record.Exception(() => settings.SetGlobal("transient", 2));
            Assert.True(saveError is IOException or UnauthorizedAccessException,
                $"Expected the locked target file to reject replacement, but got {saveError?.GetType().Name ?? "no exception"}.");

            Assert.Equal(1, settings.GetGlobal("committed", -1));
            Assert.Equal(-1, settings.GetGlobal("transient", -1));
            blocker.Dispose();

            var reloaded = new JsonSettingsRepository(path);
            Assert.Equal(1, reloaded.GetGlobal("committed", -1));
            Assert.Equal(-1, reloaded.GetGlobal("transient", -1));

            settings.SetGlobal("later", 3);
            reloaded = new JsonSettingsRepository(path);
            Assert.Equal(1, reloaded.GetGlobal("committed", -1));
            Assert.Equal(-1, reloaded.GetGlobal("transient", -1));
            Assert.Equal(3, reloaded.GetGlobal("later", -1));
            Assert.Empty(Directory.GetFiles(
                Path.GetDirectoryName(path)!,
                Path.GetFileName(path) + ".*.tmp"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
