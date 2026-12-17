using MostaqlK.Core.Authority;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Runtime.Authority;
using MostaqlK.Services;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport.Fakes;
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
        var settings = new MemorySettingsRepository();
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

    [Fact]
    public async Task CookieStore_ClearAsync_publishes_SessionCookiesInvalidated_only_when_cleared()
    {
        var repository = new InMemorySecretRepository();
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        var bus = new InProcessAuthorityBus();
        var store = new CookieStore(repository, descriptor, jars, bus);

        var notifications = new List<AuthorityEnvelope<SessionCookiesInvalidated>>();
        using var subscription = bus.Subscribe<SessionCookiesInvalidated>(notifications.Add);

        var save = await store.SaveFromFileContentAsync(PlainString.From("mostaql_session=secret"));
        Assert.True(save.IsOk.Value);

        var cleared = await store.ClearAsync();
        Assert.True(cleared.IsOk.Value);
        var envelope = Assert.Single(notifications);
        Assert.Equal(descriptor.Id, envelope.Signal.Source);
    }

}
