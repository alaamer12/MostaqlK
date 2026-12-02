using MostaqlK.Core.Platform;

namespace MostaqlK.Engine.Tests;

public sealed class FilePreferencesDurabilityTests
{
    [Fact]
    public void Failed_set_does_not_publish_or_persist_the_uncommitted_value()
    {
        WithPreferences((preferences, path) =>
        {
            preferences.Set("stable", "committed");
            ForceWriteFailure(path);

            var error = Record.Exception(() => preferences.Set("uncommitted", "bad"));

            Assert.True(error is IOException or UnauthorizedAccessException);
            Assert.Equal("fallback", preferences.Get("uncommitted", "fallback"));
            Assert.Equal("committed", preferences.Get("stable", string.Empty));
            Assert.NotNull(preferences.LastError);

            RepairWriteDestination(path);
            preferences.Set("later", "ok");

            var reloaded = new FilePreferences(path);
            Assert.Equal("fallback", reloaded.Get("uncommitted", "fallback"));
            Assert.Equal("committed", reloaded.Get("stable", string.Empty));
            Assert.Equal("ok", reloaded.Get("later", string.Empty));
            Assert.Null(preferences.LastError);
        });
    }

    [Fact]
    public void Failed_remove_keeps_the_committed_value_visible_and_durable()
    {
        WithPreferences((preferences, path) =>
        {
            preferences.Set("victim", "committed");
            ForceWriteFailure(path);

            var error = Record.Exception(() => preferences.Remove("victim"));

            Assert.True(error is IOException or UnauthorizedAccessException);
            Assert.Equal("committed", preferences.Get("victim", string.Empty));

            RepairWriteDestination(path);
            preferences.Set("later", "ok");

            var reloaded = new FilePreferences(path);
            Assert.Equal("committed", reloaded.Get("victim", string.Empty));
            Assert.Equal("ok", reloaded.Get("later", string.Empty));
        });
    }

    [Fact]
    public void Failed_clear_keeps_the_committed_container_visible_and_durable()
    {
        WithPreferences((preferences, path) =>
        {
            preferences.Set("first", "one", "scope");
            preferences.Set("second", "two", "scope");
            ForceWriteFailure(path);

            var error = Record.Exception(() => preferences.Clear("scope"));

            Assert.True(error is IOException or UnauthorizedAccessException);
            Assert.Equal("one", preferences.Get("first", string.Empty, "scope"));
            Assert.Equal("two", preferences.Get("second", string.Empty, "scope"));

            RepairWriteDestination(path);
            preferences.Set("later", "ok");

            var reloaded = new FilePreferences(path);
            Assert.Equal("one", reloaded.Get("first", string.Empty, "scope"));
            Assert.Equal("two", reloaded.Get("second", string.Empty, "scope"));
            Assert.Equal("ok", reloaded.Get("later", string.Empty));
        });
    }

    private static void WithPreferences(Action<FilePreferences, string> test)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-preferences-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "preferences.dat");
            test(new FilePreferences(path), path);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void ForceWriteFailure(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        Directory.CreateDirectory(path);
    }

    private static void RepairWriteDestination(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path);
        }
    }
}
