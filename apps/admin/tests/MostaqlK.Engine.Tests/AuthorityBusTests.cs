using MostaqlK.Core.Authority;
using MostaqlK.Core.Sources;
using MostaqlK.Runtime.Authority;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class AuthorityBusTests
{
    [Fact]
    public void Publish_assigns_monotonic_sequences_and_utc_timestamps()
    {
        var bus = new InProcessAuthorityBus();
        var received = new List<AuthorityEnvelope<SourceEnablementChanged>>();

        using var subscription = bus.Subscribe<SourceEnablementChanged>(received.Add);

        var before = DateTimeOffset.UtcNow;
        bus.Publish(new SourceEnablementChanged(MostaqlSource.Instance.Id, PlainBool.False));
        bus.Publish(new SourceEnablementChanged(NafezlySource.Instance.Id, PlainBool.True));
        var after = DateTimeOffset.UtcNow;

        Assert.Equal(2, received.Count);
        Assert.Equal(1L, received[0].Sequence.Value);
        Assert.Equal(2L, received[1].Sequence.Value);
        Assert.InRange(received[0].IssuedAtUtc.Primitive.Value, before, after);
        Assert.InRange(received[1].IssuedAtUtc.Primitive.Value, before, after);
        Assert.Equal(TimeSpan.Zero, received[0].IssuedAtUtc.Primitive.Value.Offset);
        Assert.Equal(MostaqlSource.Instance.Id, received[0].Signal.Source);
        Assert.False(received[0].Signal.IsEnabled.Value);
        Assert.Equal(NafezlySource.Instance.Id, received[1].Signal.Source);
        Assert.True(received[1].Signal.IsEnabled.Value);
    }

    [Fact]
    public void Publish_routes_only_to_matching_signal_type_handlers()
    {
        var bus = new InProcessAuthorityBus();
        var enablementHits = 0;
        var cookieInvalidationHits = 0;

        using var enablementSub = bus.Subscribe<SourceEnablementChanged>(_ => enablementHits++);
        using var cookieSub = bus.Subscribe<SessionCookiesInvalidated>(_ => cookieInvalidationHits++);

        bus.Publish(new SourceEnablementChanged(MostaqlSource.Instance.Id, PlainBool.False));

        Assert.Equal(1, enablementHits);
        Assert.Equal(0, cookieInvalidationHits);
    }

    [Fact]
    public void Disposing_subscription_stops_delivery_and_is_idempotent()
    {
        var bus = new InProcessAuthorityBus();
        var hits = 0;

        var subscription = bus.Subscribe<SourceEnablementChanged>(_ => hits++);
        bus.Publish(new SourceEnablementChanged(MostaqlSource.Instance.Id, PlainBool.False));
        Assert.Equal(1, hits);

        subscription.Dispose();
        subscription.Dispose();

        bus.Publish(new SourceEnablementChanged(MostaqlSource.Instance.Id, PlainBool.True));
        Assert.Equal(1, hits);
    }

    [Fact]
    public void Throwing_subscriber_is_isolated_and_does_not_block_siblings()
    {
        var bus = new InProcessAuthorityBus();
        var siblingReceived = new List<AuthorityEnvelope<SourceEnablementChanged>>();

        using var failingSub = bus.Subscribe<SourceEnablementChanged>(_ =>
            throw new InvalidOperationException("Simulated subscriber failure."));
        using var healthySub = bus.Subscribe<SourceEnablementChanged>(siblingReceived.Add);

        var exception = Record.Exception(() =>
            bus.Publish(new SourceEnablementChanged(NafezlySource.Instance.Id, PlainBool.False)));

        Assert.Null(exception);
        var envelope = Assert.Single(siblingReceived);
        Assert.Equal(NafezlySource.Instance.Id, envelope.Signal.Source);
        Assert.False(envelope.Signal.IsEnabled.Value);
    }

    [Fact]
    public void PlatformEnablement_publishes_only_when_toggle_succeeds()
    {
        var registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]);
        var settings = new InMemorySettingsRepository();
        var bus = new InProcessAuthorityBus();
        var enablement = new PlatformEnablement(settings, registry, bus);
        var signals = new List<AuthorityEnvelope<SourceEnablementChanged>>();

        using var subscription = bus.Subscribe<SourceEnablementChanged>(envelope => signals.Add(envelope));

        var firstDisable = enablement.TrySetEnabled(MostaqlSource.Instance.Id, PlainBool.False);
        Assert.True(firstDisable.Applied.Value);
        Assert.Single(signals);
        Assert.Equal(MostaqlSource.Instance.Id, signals[0].Signal.Source);
        Assert.False(signals[0].Signal.IsEnabled.Value);

        var refusedDisable = enablement.TrySetEnabled(NafezlySource.Instance.Id, PlainBool.False);
        Assert.False(refusedDisable.Applied.Value);
        Assert.Equal(PlatformEnablement.ReasonLastEnabledPlatform, refusedDisable.ReasonKey);
        Assert.Single(signals);
    }

    private sealed class InMemorySettingsRepository : ISettingsRepository
    {
        private readonly Dictionary<string, object> _global = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, object>> _sources = new(StringComparer.Ordinal);

        public T Get<T>(SourceId source, SettingKey key, T fallback)
            => _sources.TryGetValue(source.ToString(), out var values) && values.TryGetValue(key.ToString(), out var value)
                ? (T)value
                : fallback;

        public void Set<T>(SourceId source, SettingKey key, T value)
        {
            if (!_sources.TryGetValue(source.ToString(), out var values))
            {
                values = new Dictionary<string, object>(StringComparer.Ordinal);
                _sources[source.ToString()] = values;
            }

            values[key.ToString()] = value!;
        }

        public PlainBool Contains(SourceId source, SettingKey key)
            => PlainBool.From(_sources.TryGetValue(source.ToString(), out var values) && values.ContainsKey(key.ToString()));

        public T GetGlobal<T>(SettingKey key, T fallback)
            => _global.TryGetValue(key.ToString(), out var value) ? (T)value : fallback;

        public void SetGlobal<T>(SettingKey key, T value) => _global[key.ToString()] = value!;

        public PlainBool ContainsGlobal(SettingKey key) => PlainBool.From(_global.ContainsKey(key.ToString()));
    }
}
