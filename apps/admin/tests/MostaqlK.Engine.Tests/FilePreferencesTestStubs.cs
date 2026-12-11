namespace Microsoft.Maui.Storage
{
    // boundary: mirrors the Microsoft.Maui.Storage.IPreferences raw-string API this stub replaces
    public interface IPreferences
    {
        public bool ContainsKey(string key, string? sharedName = null); // boundary: mirrors Microsoft.Maui.Storage.IPreferences raw-string API
        public void Remove(string key, string? sharedName = null); // boundary: mirrors Microsoft.Maui.Storage.IPreferences raw-string API
        public void Clear(string? sharedName = null); // boundary: mirrors Microsoft.Maui.Storage.IPreferences raw-string API
        public void Set<T>(string key, T value, string? sharedName = null); // boundary: mirrors Microsoft.Maui.Storage.IPreferences raw-string API
        public T Get<T>(string key, T defaultValue, string? sharedName = null); // boundary: mirrors Microsoft.Maui.Storage.IPreferences raw-string API
    }

    public static class Preferences
    {
        private static IPreferences? defaultImplementation;

        public static IPreferences? Default
        {
            get => defaultImplementation;
            set => defaultImplementation = value;
        }
    }
}

namespace MostaqlK.Core.Platform
{
    public static class AppPaths
    {
        // boundary: file-system paths consumed by System.IO APIs, mirroring production AppPaths
        public static string PreferencesFilePath => Path.Combine(Path.GetTempPath(), "mostaqlk-preferences-default", "preferences.dat");
        // boundary: file-system paths consumed by System.IO APIs, mirroring production AppPaths
        public static string LogsDirectory => Path.Combine(Path.GetTempPath(), "mostaqlk-preferences-default", "log");
        // boundary: file-system paths consumed by System.IO APIs, mirroring production AppPaths
        public static string CrashLogFilePath => Path.Combine(LogsDirectory, "crash.log");
    }
}
