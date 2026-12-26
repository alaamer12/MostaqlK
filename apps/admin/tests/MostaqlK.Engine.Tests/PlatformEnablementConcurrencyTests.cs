using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class PlatformEnablementConcurrencyTests
{
    [Fact]
    public async Task Concurrent_disable_requests_cannot_disable_the_last_source()
    {
        var registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]);
        // Widen the old read-check-write race deterministically: without PlatformEnablement's
        // transaction lock both callers return the same pre-write value.
        var settings = new MemorySettingsRepository(TimeSpan.FromMilliseconds(25));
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
        Assert.Equal(1, registry.All.Count(descriptor => enablement.IsEnabled(descriptor.Id).Value));
    }

    [Fact]
    public void Rollout_flag_off_reads_disabled_and_counts_against_the_last_enabled_invariant()
    {
        var registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]);
        var settings = new MemorySettingsRepository(TimeSpan.FromMilliseconds(25));
        // nafezly's rel.sources.* rollout is off; mostaql's is on.
        var facade = new FakeSourcesFacade(static id => id != NafezlySource.Instance.Id);
        var enablement = new PlatformEnablement(settings, registry, sources: facade);

        Assert.True(enablement.IsEnabled(MostaqlSource.Instance.Id).Value);
        Assert.False(enablement.IsEnabled(NafezlySource.Instance.Id).Value);

        // Disabling mostaql would leave zero EFFECTIVE enabled sources (nafezly is
        // rollout-off even though it is absent from the user's disabled set).
        var result = enablement.TrySetEnabled(MostaqlSource.Instance.Id, PlainBool.False);
        Assert.False(result.Applied.Value);
        Assert.Equal(PlatformEnablement.ReasonLastEnabledPlatform, result.ReasonKey);
    }

    private sealed class FakeSourcesFacade(Func<SourceId, bool> isEnabled) : ISourcesFeatureFacade
    {
        public PlainBool IsSourcesModuleEnabled => PlainBool.True;

        public PlainBool IsSourceEnabled(SourceId source) => PlainBool.From(isEnabled(source));
    }
}
