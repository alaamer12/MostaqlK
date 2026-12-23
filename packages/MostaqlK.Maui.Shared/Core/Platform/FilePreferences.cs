using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Microsoft.Maui.Storage;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Platform;

/// <summary>
/// Cross-platform, file-backed durable implementation of <see cref="IPreferences"/>.
/// Persists preferences to a structured JSON file (<c>preferences.dat</c>) in the application settings directory,
/// resolving unpackaged desktop execution limitations where Windows <c>ApplicationData.Current</c> is unavailable.
/// </summary>
public sealed class FilePreferences : IPreferences
{
    private static FilePreferences? _defaultInstance;
    private static readonly Lock StaticLock = new();

    private readonly string _filePath;
    private readonly Lock _syncLock = new();
    private Dictionary<string, Dictionary<string, object?>> _containers = new(StringComparer.Ordinal);
    private bool _loaded;
    private bool _loadFailed;
    private DateTime _nextLoadRetryUtc;

    /// <summary>
    /// How long a failed read waits before the file is read again: long enough that a genuinely
    /// corrupt store costs one parse per window instead of one per settings access (and one
    /// <see cref="FaultSink"/> report instead of one), short enough that a transient block clears by
    /// itself. <see cref="TryReload"/> skips the wait.
    /// </summary>
    private static readonly TimeSpan LoadRetryDelay = TimeSpan.FromMinutes(1);

    public static Action<string, Exception?>? FaultSink { get; set; }

    public Exception? LastError
    {
        get { lock (_syncLock) { return _lastError; } }
    }

    private Exception? _lastError;

    public static FilePreferences Default
    {
        get
        {
            if (_defaultInstance == null)
            {
                lock (StaticLock)
                {
                    _defaultInstance ??= new FilePreferences();
                }
            }
            return _defaultInstance;
        }
    }

    public FilePreferences(string? customFilePath = null)
    {
        _filePath = customFilePath ?? AppPaths.PreferencesFilePath;
    }

    /// <summary>
    /// Installs <see cref="FilePreferences"/> as the default backing provider for <see cref="Preferences.Default"/>.
    /// </summary>
    /// <returns>
    /// <c>true</c> only when <see cref="Preferences.Default"/> provably resolves to this file-backed instance.
    /// A <c>false</c> return is not cosmetic: MAUI's own fallback store is keyed off the package family name,
    /// not <see cref="AppPaths"/>, so preferences written through it would land outside the channel root and be
    /// shared between the stable and canary binaries. Callers log it and keep running (the DI-registered
    /// <see cref="IPreferences"/> is still this instance, so the repository path stays isolated).
    /// </returns>
    public static PlainBool Install(FilePathBrand? customFilePath = null)
    {
        var instance = customFilePath is { } path
            ? new FilePreferences(path.Primitive.Value)
            : Default;

        try
        {
#pragma warning disable S3011 // Deliberate compatibility shim: reaches into MAUI Preferences' private backing store, guarded by null checks and a verified fallback path.
            var setDefaultMethod = typeof(Preferences).GetMethod(
                "SetDefault",
                BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);

            if (setDefaultMethod != null)
            {
                setDefaultMethod.Invoke(null, new object?[] { instance });
            }
            else
            {
                var field = typeof(Preferences).GetField("defaultImplementation", BindingFlags.NonPublic | BindingFlags.Static)
                         ?? typeof(Preferences).GetField("s_defaultImplementation", BindingFlags.NonPublic | BindingFlags.Static)
                         ?? typeof(Preferences).GetField("_defaultImplementation", BindingFlags.NonPublic | BindingFlags.Static);

                field?.SetValue(null, instance);
            }
        }
#pragma warning restore S3011
        catch
        {
            // Verified below; a hard failure here degrades to the fallback store, which must be reported.
        }

        if (ReferenceEquals(InstalledDefault(), instance)) return PlainBool.True;

        TryReportFallback(InstalledDefault()?.GetType().Name ?? "unknown");
        return PlainBool.False;
    }

    /// <summary>
    /// Reads the instance MAUI's static <see cref="Preferences"/> actually holds — by reflecting
    /// its backing field, NEVER by calling the <c>Preferences.Default</c> getter. That getter is
    /// lazy: if the install above did not take, reading it CONSTRUCTS MAUI's own Windows
    /// implementation, whose first WinRT touch fails in an unpackaged desktop process
    /// (0x80004002) — a verification step that crashed the app a few seconds after startup during
    /// the coexistence smoke. An unverifiable install is reported as such; it is never repaired by
    /// touching the very fallback that must not be constructed.
    /// </summary>
    private static IPreferences? InstalledDefault()
    {
        try
        {
#pragma warning disable S3011 // Same deliberate shim as above: reflection is the only way to observe MAUI's installed default without constructing its fallback.
            var field = typeof(Preferences).GetField("defaultImplementation", BindingFlags.NonPublic | BindingFlags.Static)
                     ?? typeof(Preferences).GetField("s_defaultImplementation", BindingFlags.NonPublic | BindingFlags.Static)
                     ?? typeof(Preferences).GetField("_defaultImplementation", BindingFlags.NonPublic | BindingFlags.Static);

            return field?.GetValue(null) as IPreferences;
#pragma warning restore S3011
        }
        catch
        {
            return null;
        }
    }

    private static void TryReportFallback(string actualTypeName)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogsDirectory);
            File.AppendAllText(AppPaths.CrashLogFilePath,
                $"{DateTime.UtcNow:O} preferences-backend-fallback: Preferences.Default resolved to {actualTypeName} " +
                $"instead of FilePreferences ({AppPaths.PreferencesFilePath}); the fallback store is not channel-isolated." +
                System.Environment.NewLine);
        }
        catch
        {
            // Diagnostics must never take down startup.
        }
    }

    public PlainBool ContainsKey(SettingKey key, SourceId? source = null) =>
        PlainBool.From(ContainsKey(key.AsPlain().Value, source?.ToString()));

    public void Remove(SettingKey key, SourceId? source = null) =>
        Remove(key.AsPlain().Value, source?.ToString());

    public void Set<T>(SettingKey key, T value, SourceId? source = null) =>
        Set(key.AsPlain().Value, value, source?.ToString());

    public T Get<T>(SettingKey key, T defaultValue, SourceId? source = null) =>
        Get(key.AsPlain().Value, defaultValue, source?.ToString());

    // boundary: raw string key/sharedName — MAUI IPreferences interface signature.
    public bool ContainsKey(string key, string? sharedName = null)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));

        lock (_syncLock)
        {
            EnsureLoaded();
            var containerKey = sharedName ?? string.Empty;
            return _containers.TryGetValue(containerKey, out var dict) && dict.ContainsKey(key);
        }
    }

    // boundary: raw string key/sharedName — MAUI IPreferences interface signature.
    public void Remove(string key, string? sharedName = null)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));

        lock (_syncLock)
        {
            EnsureLoaded();
            var containerKey = sharedName ?? string.Empty;
            if (!_containers.TryGetValue(containerKey, out var dict) || !dict.ContainsKey(key))
            {
                return;
            }

            var candidate = CloneContainers();
            candidate[containerKey].Remove(key);
            SaveToFile(candidate);
            _containers = candidate;
        }
    }

    // boundary: raw string sharedName — MAUI IPreferences interface signature.
    public void Clear(string? sharedName = null)
    {
        lock (_syncLock)
        {
            EnsureLoaded();
            var containerKey = sharedName ?? string.Empty;
            if (!_containers.ContainsKey(containerKey))
            {
                return;
            }

            var candidate = CloneContainers();
            candidate[containerKey].Clear();
            SaveToFile(candidate);
            _containers = candidate;
        }
    }

    // boundary: raw string key/sharedName — MAUI IPreferences interface signature.
    public void Set<T>(string key, T value, string? sharedName = null)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));

        lock (_syncLock)
        {
            EnsureLoaded();
            var containerKey = sharedName ?? string.Empty;
            var candidate = CloneContainers();
            if (!candidate.TryGetValue(containerKey, out var dict))
            {
                dict = new Dictionary<string, object?>(StringComparer.Ordinal);
                candidate[containerKey] = dict;
            }

            if (value is null)
            {
                dict.Remove(key);
            }
            else
            {
                dict[key] = value;
            }

            SaveToFile(candidate);
            _containers = candidate;
        }
    }

    // boundary: raw string key/sharedName — MAUI IPreferences interface signature.
    public T Get<T>(string key, T defaultValue, string? sharedName = null)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));

        lock (_syncLock)
        {
            EnsureLoaded();
            var containerKey = sharedName ?? string.Empty;
            if (!_containers.TryGetValue(containerKey, out var dict) || !dict.TryGetValue(key, out var rawValue) || rawValue == null)
            {
                return defaultValue;
            }

            return ConvertValue<T>(rawValue, defaultValue);
        }
    }

    private Dictionary<string, Dictionary<string, object?>> CloneContainers()
    {
        var clone = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var (containerKey, values) in _containers)
        {
            clone[containerKey] = new Dictionary<string, object?>(values, StringComparer.Ordinal);
        }

        return clone;
    }

    /// <summary>
    /// Re-reads the preferences file now and lifts the corrupt-store block when it parses — the seam
    /// a host uses after repairing the file, or when it wants persistence back before
    /// <see cref="LoadRetryDelay"/> has elapsed. Writes stay blocked while the file is unreadable, so
    /// a reload can never overwrite settings the user could still recover.
    /// </summary>
    public PlainBool TryReload()
    {
        lock (_syncLock)
        {
            if (_loaded && !_loadFailed)
            {
                return PlainBool.True;
            }

            Load();
            return PlainBool.From(!_loadFailed);
        }
    }

    private void EnsureLoaded()
    {
        // A failed read is retried (at most once per LoadRetryDelay) rather than latched for the
        // process: one transient sharing violation — an AV scan, a backup, the first-launch copy of
        // the previous version's file — used to make every later write throw forever.
        if (_loaded && (!_loadFailed || DateTime.UtcNow < _nextLoadRetryUtc))
        {
            return;
        }

        Load();
    }

    private void Load()
    {
        _loadFailed = false;
        _containers = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);

        try
        {
            if (File.Exists(_filePath))
            {
                var json = File.ReadAllText(_filePath);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var containerProp in doc.RootElement.EnumerateObject())
                        {
                            var containerName = containerProp.Name;
                            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
                            _containers[containerName] = dict;

                            if (containerProp.Value.ValueKind == JsonValueKind.Object)
                            {
                                foreach (var item in containerProp.Value.EnumerateObject())
                                {
                                    dict[item.Name] = item.Value.Clone();
                                }
                            }
                        }
                    }
                }
            }

            _lastError = null;
        }
        catch (Exception ex)
        {
            // Keep the unreadable file untouched and block writes until a retry or a repair can read
            // it: replacing it with defaults here would permanently destroy the only recoverable
            // settings copy.
            _containers.Clear();
            _loadFailed = true;
            _nextLoadRetryUtc = DateTime.UtcNow.Add(LoadRetryDelay);
            _lastError = ex;
            FaultSink?.Invoke(nameof(FilePreferences), ex);
        }
        finally
        {
            _loaded = true;
        }
    }

    private void SaveToFile(Dictionary<string, Dictionary<string, object?>> candidate)
    {
        string? tempFilePath = null;
        try
        {
            if (_loadFailed)
            {
                throw new IOException("The preferences file is corrupt or unreadable; refusing to overwrite it.", _lastError);
            }

            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var jsonOptions = new JsonSerializerOptions
            {
                WriteIndented = true
            };

            var json = JsonSerializer.Serialize(candidate, jsonOptions);
            tempFilePath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tempFilePath, json);
            File.Move(tempFilePath, _filePath, overwrite: true);
            tempFilePath = null;
            _lastError = null;
        }
        catch (Exception ex)
        {
            _lastError = ex;
            FaultSink?.Invoke(nameof(FilePreferences), ex);
            throw;
        }
        finally
        {
            if (tempFilePath is not null)
            {
                try
                {
                    File.Delete(tempFilePath);
                }
                catch
                {
                    // Best-effort path: a failure here must never mask the primary outcome or fault the host.
                }
            }
        }
    }

    private static T ConvertValue<T>(object rawValue, T defaultValue)
    {
        try
        {
            var targetType = typeof(T);

            if (rawValue is T directMatch)
            {
                return directMatch;
            }

            if (rawValue is JsonElement elem)
            {
                return ConvertJsonElement<T>(elem, defaultValue);
            }

            if (targetType == typeof(PlainBool))
            {
                if (rawValue is bool b) return (T)(object)PlainBool.From(b);
                if (bool.TryParse(rawValue.ToString(), out var parsedBool)) return (T)(object)PlainBool.From(parsedBool);
                return defaultValue;
            }

            if (targetType == typeof(PlainString))
            {
                return (T)(object)PlainString.From(rawValue.ToString());
            }

            if (targetType == typeof(NonEmptyString))
            {
                return NonEmptyString.TryFrom(PlainString.From(rawValue.ToString()), out var nes)
                    ? (T)(object)nes
                    : defaultValue;
            }

            if (targetType == typeof(bool))
            {
                if (rawValue is bool b) return (T)(object)b;
                if (bool.TryParse(rawValue.ToString(), out var parsedBool)) return (T)(object)parsedBool;
                return defaultValue;
            }

            if (targetType == typeof(int))
            {
                if (rawValue is int i) return (T)(object)i;
                if (rawValue is long l) return (T)(object)(int)l;
                if (int.TryParse(rawValue.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedInt)) return (T)(object)parsedInt;
                return defaultValue;
            }

            if (targetType == typeof(long))
            {
                if (rawValue is long l) return (T)(object)l;
                if (rawValue is int i) return (T)(object)(long)i;
                if (long.TryParse(rawValue.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedLong)) return (T)(object)parsedLong;
                return defaultValue;
            }

            if (targetType == typeof(double))
            {
                if (rawValue is double d) return (T)(object)d;
                if (rawValue is float f) return (T)(object)(double)f;
                if (rawValue is int i) return (T)(object)(double)i;
                if (rawValue is long l) return (T)(object)(double)l;
                if (double.TryParse(rawValue.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedDouble)) return (T)(object)parsedDouble;
                return defaultValue;
            }

            if (targetType == typeof(float))
            {
                if (rawValue is float f) return (T)(object)f;
                if (rawValue is double d) return (T)(object)(float)d;
                if (rawValue is int i) return (T)(object)(float)i;
                if (float.TryParse(rawValue.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedFloat)) return (T)(object)parsedFloat;
                return defaultValue;
            }

            if (targetType == typeof(string))
            {
                return (T)(object)rawValue.ToString()!;
            }

            if (targetType == typeof(DateTime))
            {
                if (rawValue is DateTime dt) return (T)(object)dt;
                if (CanonicalTimestamp.TryParseRoundtripDateTime(rawValue.ToString(), out var parsedDt)) return (T)(object)parsedDt;
                return defaultValue;
            }

            return (T)Convert.ChangeType(rawValue, targetType, CultureInfo.InvariantCulture);
        }
        catch
        {
            return defaultValue;
        }
    }

    private static T ConvertJsonElement<T>(JsonElement elem, T defaultValue)
    {
        var targetType = typeof(T);

        if (targetType == typeof(PlainBool))
        {
            if (elem.ValueKind == JsonValueKind.True) return (T)(object)PlainBool.True;
            if (elem.ValueKind == JsonValueKind.False) return (T)(object)PlainBool.False;
            if (elem.ValueKind == JsonValueKind.String && bool.TryParse(elem.GetString(), out var b)) return (T)(object)PlainBool.From(b);
            if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out var num)) return (T)(object)PlainBool.From(num != 0);
            return defaultValue;
        }

        if (targetType == typeof(PlainString))
        {
            if (elem.ValueKind == JsonValueKind.String) return (T)(object)PlainString.From(elem.GetString());
            return (T)(object)PlainString.From(elem.ToString());
        }

        if (targetType == typeof(NonEmptyString))
        {
            var raw = elem.ValueKind == JsonValueKind.String ? elem.GetString() : elem.ToString();
            return NonEmptyString.TryFrom(PlainString.From(raw), out var nes)
                ? (T)(object)nes
                : defaultValue;
        }

        if (targetType == typeof(bool))
        {
            if (elem.ValueKind == JsonValueKind.True) return (T)(object)true;
            if (elem.ValueKind == JsonValueKind.False) return (T)(object)false;
            if (elem.ValueKind == JsonValueKind.String && bool.TryParse(elem.GetString(), out var b)) return (T)(object)b;
            if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out var num)) return (T)(object)(num != 0);
            return defaultValue;
        }

        if (targetType == typeof(int))
        {
            if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out var i)) return (T)(object)i;
            if (elem.ValueKind == JsonValueKind.String && int.TryParse(elem.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedI)) return (T)(object)parsedI;
            return defaultValue;
        }

        if (targetType == typeof(long))
        {
            if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt64(out var l)) return (T)(object)l;
            if (elem.ValueKind == JsonValueKind.String && long.TryParse(elem.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedL)) return (T)(object)parsedL;
            return defaultValue;
        }

        if (targetType == typeof(double))
        {
            if (elem.ValueKind == JsonValueKind.Number && elem.TryGetDouble(out var d)) return (T)(object)d;
            if (elem.ValueKind == JsonValueKind.String && double.TryParse(elem.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedD)) return (T)(object)parsedD;
            return defaultValue;
        }

        if (targetType == typeof(float))
        {
            if (elem.ValueKind == JsonValueKind.Number && elem.TryGetSingle(out var f)) return (T)(object)f;
            if (elem.ValueKind == JsonValueKind.String && float.TryParse(elem.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedF)) return (T)(object)parsedF;
            return defaultValue;
        }

        if (targetType == typeof(string))
        {
            if (elem.ValueKind == JsonValueKind.String) return (T)(object)elem.GetString()!;
            return (T)(object)elem.ToString();
        }

        if (targetType == typeof(DateTime))
        {
            if (elem.ValueKind == JsonValueKind.String && elem.TryGetDateTime(out var dt)) return (T)(object)dt;
            if (elem.ValueKind == JsonValueKind.String && CanonicalTimestamp.TryParseRoundtripDateTime(elem.GetString(), out var parsedDt)) return (T)(object)parsedDt;
            return defaultValue;
        }

        try
        {
            var raw = elem.GetRawText();
            var deserialized = JsonSerializer.Deserialize<T>(raw);
            return deserialized ?? defaultValue;
        }
        catch
        {
            return defaultValue;
        }
    }
}
