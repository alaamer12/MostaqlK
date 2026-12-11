using System.Text.Json;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Persistence;

public sealed class JsonSettingsRepository : ISettingsRepository
{
    private readonly string _filePath;
    private readonly object _sync = new();
    private Dictionary<string, JsonElement>? _values;
    private Exception? _loadFailure;

    public JsonSettingsRepository(string filePath)
    {
        _filePath = Path.GetFullPath(filePath);
    }

    public T Get<T>(SourceId source, SettingKey key, T fallback)
    {
        var keyText = key.ToString();
        lock (_sync)
        {
            EnsureLoaded();
            if (_values!.TryGetValue(SourceKey(source, keyText), out var value))
            {
                return Read(SourceKey(source, keyText), value, fallback);
            }

            return _values.TryGetValue(GlobalKey(keyText), out var legacy)
                ? Read(GlobalKey(keyText), legacy, fallback)
                : fallback;
        }
    }

    public void Set<T>(SourceId source, SettingKey key, T value)
    {
        var keyText = key.ToString();
        lock (_sync)
        {
            EnsureLoaded();
            var updated = new Dictionary<string, JsonElement>(_values!, StringComparer.Ordinal);
            updated[SourceKey(source, keyText)] = JsonSerializer.SerializeToElement(value);
            Save(updated);
        }
    }

    public PlainBool Contains(SourceId source, SettingKey key)
    {
        var keyText = key.ToString();
        lock (_sync)
        {
            EnsureLoaded();
            return PlainBool.From(_values!.ContainsKey(SourceKey(source, keyText)) || _values.ContainsKey(GlobalKey(keyText)));
        }
    }

    public T GetGlobal<T>(SettingKey key, T fallback)
    {
        var keyText = key.ToString();
        lock (_sync)
        {
            EnsureLoaded();
            return _values!.TryGetValue(GlobalKey(keyText), out var value) ? Read(GlobalKey(keyText), value, fallback) : fallback;
        }
    }

    public void SetGlobal<T>(SettingKey key, T value)
    {
        var keyText = key.ToString();
        lock (_sync)
        {
            EnsureLoaded();
            var updated = new Dictionary<string, JsonElement>(_values!, StringComparer.Ordinal);
            updated[GlobalKey(keyText)] = JsonSerializer.SerializeToElement(value);
            Save(updated);
        }
    }

    public PlainBool ContainsGlobal(SettingKey key)
    {
        var keyText = key.ToString();
        lock (_sync)
        {
            EnsureLoaded();
            return PlainBool.From(_values!.ContainsKey(GlobalKey(keyText)));
        }
    }

    private void EnsureLoaded()
    {
        if (_values is not null)
        {
            if (_loadFailure is not null)
            {
                throw new IOException("The Admin settings file is corrupt or unreadable; refusing to replace it.", _loadFailure);
            }

            return;
        }

        try
        {
            _values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (!File.Exists(_filePath))
            {
                return;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(_filePath));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("The settings root must be a JSON object.");
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                _values[property.Name] = property.Value.Clone();
            }
        }
        catch (Exception ex)
        {
            _loadFailure = ex;
            throw new IOException("The Admin settings file could not be loaded and was left untouched.", ex);
        }
    }

    private T Read<T>(string storageKey, JsonElement value, T fallback)
    {
        try
        {
            return value.Deserialize<T>() ?? fallback;
        }
        catch (JsonException exception)
        {
            var error = new IOException(
                $"The Admin settings value '{storageKey}' has the wrong JSON type; refusing to replace the file.",
                exception);
            _loadFailure = error;
            throw error;
        }
    }

    private void Save(Dictionary<string, JsonElement> values)
    {
        var directory = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(directory);
        var payload = JsonSerializer.SerializeToUtf8Bytes(values, new JsonSerializerOptions { WriteIndented = true });
        var tempPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(
                       tempPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       bufferSize: 4096,
                       FileOptions.WriteThrough))
            {
                stream.Write(payload, 0, payload.Length);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, _filePath, overwrite: true);
            _values = values;
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Cleanup must not turn a committed replace into a reported failure.
        }
        catch (UnauthorizedAccessException)
        {
            // Cleanup must not turn a committed replace into a reported failure.
        }
    }

    private static string GlobalKey(string key) => "global:" + key;
    private static string SourceKey(SourceId source, string key) => $"source:{source.ToString()}:{key}";
}
