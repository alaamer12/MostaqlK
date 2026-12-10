using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class PlatformEnablementConcurrencyTests
{
    [Fact]
    public async Task Concurrent_disable_requests_cannot_disable_the_last_source()
    {
        var registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]);
        var settings = new SlowSettingsRepository();
        var enablement = new PlatformEnablement(settings, registry);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = Task.Run(async () =>
        {
            await start.Task;
            return enablement.TrySetEnabled(MostaqlSource.Instance.Id, PlainBool.False);
        });
        var second = Task.Run(async () =>
        {
            await start.Task;
            return enablement.TrySetEnabled(NafezlySource.Instance.Id, PlainBool.False);
        });

        start.SetResult();
        var results = await Task.WhenAll(first, second);

        Assert.Single(results, result => result.Applied.Value);
        Assert.Single(results, result => !result.Applied.Value);
        Assert.Equal(PlatformEnablement.ReasonLastEnabledPlatform, Assert.Single(results, result => !result.Applied.Value).ReasonKey);
        Assert.Equal(1, registry.All.Count(descriptor => enablement.IsEnabled(descriptor.Id)));
    }

    private sealed class SlowSettingsRepository : ISettingsRepository
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, object> _global = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, object>> _sources = new(StringComparer.Ordinal);

        public T Get<T>(SourceId source, string key, T fallback)
        {
            lock (_gate)
            {
                if (_sources.TryGetValue(source.ToString(), out var values) && values.TryGetValue(key, out var value))
                {
                    return (T)value;
                }

                return _global.TryGetValue(key, out var legacy) ? (T)legacy : fallback;
            }
        }

        public void Set<T>(SourceId source, string key, T value)
        {
            lock (_gate)
            {
                if (!_sources.TryGetValue(source.ToString(), out var values))
                {
                    values = new Dictionary<string, object>(StringComparer.Ordinal);
                    _sources[source.ToString()] = values;
                }

                values[key] = value!;
            }
        }

        public bool Contains(SourceId source, string key)
        {
            lock (_gate)
            {
                return (_sources.TryGetValue(source.ToString(), out var values) && values.ContainsKey(key))
                    || _global.ContainsKey(key);
            }
        }

        public T GetGlobal<T>(string key, T fallback)
        {
            // Widen the old read-check-write race deterministically: without PlatformEnablement's
            // transaction lock both callers return the same pre-write value.
            Thread.Sleep(25);
            lock (_gate)
            {
                return _global.TryGetValue(key, out var value) ? (T)value : fallback;
            }
        }

        public void SetGlobal<T>(string key, T value)
        {
            lock (_gate)
            {
                _global[key] = value!;
            }
        }

        public bool ContainsGlobal(string key)
        {
            lock (_gate)
            {
                return _global.ContainsKey(key);
            }
        }
    }
}
