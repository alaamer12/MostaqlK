using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Fakes;

/// <summary>
/// Thread-safe in-memory <see cref="ISettingsRepository"/> for tests. Mirrors the
/// production read-through contract: per-source reads fall back to the legacy flat
/// (global) key, and global writes land in <see cref="Global"/>.
/// </summary>
public sealed class MemorySettingsRepository : ISettingsRepository
{
    private readonly object _gate = new();

    /// <summary>Creates the repository; <paramref name="globalReadDelay"/> optionally adds an
    /// artificial delay to <see cref="GetGlobal{T}"/> reads so tests can widen
    /// read-check-write races deterministically.</summary>
    public MemorySettingsRepository(TimeSpan? globalReadDelay = null) => GlobalReadDelay = globalReadDelay;

    /// <summary>Global (flat-container) values keyed by raw setting-key text.</summary>
    public Dictionary<string, object> Global { get; } = new(StringComparer.Ordinal);

    /// <summary>Artificial delay applied before each <see cref="GetGlobal{T}"/> read; null/zero
    /// for the normal fast path.</summary>
    public TimeSpan? GlobalReadDelay { get; }

    public T Get<T>(SourceId source, SettingKey key, T fallback)
    {
        lock (_gate)
        {
            var keyText = key.ToString();
            if (Sources.TryGetValue(source.ToString(), out var values) && values.TryGetValue(keyText, out var value))
            {
                return (T)value;
            }

            return Global.TryGetValue(keyText, out var legacy) ? (T)legacy : fallback;
        }
    }

    public void Set<T>(SourceId source, SettingKey key, T value)
    {
        lock (_gate)
        {
            if (!Sources.TryGetValue(source.ToString(), out var values))
            {
                values = new Dictionary<string, object>(StringComparer.Ordinal);
                Sources[source.ToString()] = values;
            }

            values[key.ToString()] = value!;
        }
    }

    public PlainBool Contains(SourceId source, SettingKey key)
    {
        lock (_gate)
        {
            var keyText = key.ToString();
            return PlainBool.From((Sources.TryGetValue(source.ToString(), out var values) && values.ContainsKey(keyText))
                || Global.ContainsKey(keyText));
        }
    }

    public T GetGlobal<T>(SettingKey key, T fallback)
    {
        if (GlobalReadDelay is { } delay && delay > TimeSpan.Zero)
        {
            Thread.Sleep(delay);
        }

        lock (_gate)
        {
            return Global.TryGetValue(key.ToString(), out var value) ? (T)value : fallback;
        }
    }

    public void SetGlobal<T>(SettingKey key, T value)
    {
        lock (_gate)
        {
            Global[key.ToString()] = value!;
        }
    }

    public PlainBool ContainsGlobal(SettingKey key)
    {
        lock (_gate)
        {
            return PlainBool.From(Global.ContainsKey(key.ToString()));
        }
    }

    private Dictionary<string, Dictionary<string, object>> Sources { get; } = new(StringComparer.Ordinal);
}
