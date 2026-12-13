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

}
