using System.Reflection;
using System.Text.Json;
using MostaqlK.Core.Platform;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// A preferences file that cannot be read must not be overwritten with defaults — but the block was
/// latched for the life of the process, so one transient sharing violation (an AV scan, a backup, the
/// first-launch copy from the previous version folder) made every later settings write throw. These
/// tests pin the reload/repair seam and the throttled retry that replaced the permanent latch.
/// </summary>
public sealed class FilePreferencesRecoveryTests
{
    [Fact]
    public void Unreadable_store_blocks_writes_until_the_same_instance_can_read_it_again()
    {
        var previousSink = FilePreferences.FaultSink;
        var parseFaults = 0;
        var reports = 0;
        FilePreferences.FaultSink = (_, exception) =>
        {
            reports++;
            if (exception is JsonException)
            {
                parseFaults++;
            }
        };
        var directory = CreateDirectory();
        var path = Path.Combine(directory, "preferences.dat");
        try
        {
            File.WriteAllText(path, """{"system":{"theme":"dark"}""");

            var preferences = new FilePreferences(path);
            Assert.Equal("light", preferences.Get("theme", "light", "system"));
            Assert.ThrowsAny<IOException>(() => preferences.Set("theme", "dark", "system"));

            // One parse per retry window, not one per settings access, and the unreadable file is
            // still on disk byte-for-byte: a blocked write must never destroy recoverable settings.
            Assert.Equal(1, parseFaults);
            Assert.Contains(@"""theme"":""dark""", File.ReadAllText(path), StringComparison.Ordinal);
            Assert.False(preferences.TryReload().Value);
            Assert.Equal(2, parseFaults);

            File.WriteAllText(path, """{"system":{"theme":"dark"}}""");

            Assert.True(preferences.TryReload().Value);
            Assert.Equal("dark", preferences.Get("theme", "light", "system"));
            preferences.Set("sidebar", "collapsed", "system");
            Assert.Null(preferences.LastError);

            var reopened = new FilePreferences(path);
            Assert.Equal("dark", reopened.Get("theme", "light", "system"));
            Assert.Equal("collapsed", reopened.Get("sidebar", "expanded", "system"));
        }
        finally
        {
            FilePreferences.FaultSink = previousSink;
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Expired_retry_window_heals_the_next_access_without_a_host_call()
    {
        var previousSink = FilePreferences.FaultSink;
        FilePreferences.FaultSink = null;
        var directory = CreateDirectory();
        var path = Path.Combine(directory, "preferences.dat");
        try
        {
            File.WriteAllText(path, "{ truncated");

            var preferences = new FilePreferences(path);
            Assert.ThrowsAny<IOException>(() => preferences.Set("first", "value"));

            File.WriteAllText(path, """{"":{"committed":"healed"}}""");
            var retryAt = typeof(FilePreferences)
                .GetField("_nextLoadRetryUtc", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(retryAt);
            retryAt!.SetValue(preferences, DateTime.UtcNow.AddMinutes(-1));

            preferences.Set("later", "ok");

            var reopened = new FilePreferences(path);
            Assert.Equal("healed", reopened.Get("committed", "missing"));
            Assert.Equal("ok", reopened.Get("later", "missing"));
            Assert.Null(preferences.LastError);
        }
        finally
        {
            FilePreferences.FaultSink = previousSink;
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-preferences-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
