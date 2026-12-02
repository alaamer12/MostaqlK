namespace Microsoft.Maui.Storage
{
    public interface IPreferences
    {
        public bool ContainsKey(string key, string? sharedName = null);
        public void Remove(string key, string? sharedName = null);
        public void Clear(string? sharedName = null);
        public void Set<T>(string key, T value, string? sharedName = null);
        public T Get<T>(string key, T defaultValue, string? sharedName = null);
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
        public static string PreferencesFilePath => Path.Combine(Path.GetTempPath(), "mostaqlk-preferences-default", "preferences.dat");
        public static string LogsDirectory => Path.Combine(Path.GetTempPath(), "mostaqlk-preferences-default", "log");
        public static string CrashLogFilePath => Path.Combine(LogsDirectory, "crash.log");
    }
}
