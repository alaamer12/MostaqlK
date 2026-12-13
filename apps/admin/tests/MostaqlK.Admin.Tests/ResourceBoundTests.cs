using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Configuration;
using MostaqlK.Core.Sources;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using Xunit;

namespace MostaqlK.Admin.Tests;

public sealed class ResourceBoundTests
{
    [Fact]
    public async Task Discovery_queue_remains_bounded_when_consumers_stall()
    {
        var queue = new DiscoveryQueue(PositiveInt.From(PlainInt.From(2)));
        var source = SourceId.From(PlainString.From("resource-test"));
        await queue.EnqueueAsync(new SourceProjectId(source, SiteProjectId.From(PlainLong.From(1))));
        await queue.EnqueueAsync(new SourceProjectId(source, SiteProjectId.From(PlainLong.From(2))));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await queue.EnqueueAsync(new SourceProjectId(source, SiteProjectId.From(PlainLong.From(3))), cancellation.Token));

        Assert.Equal(2, queue.Count.Value);
    }

    [Fact]
    public void Export_and_host_limits_fixed_bounds()
    {
        Assert.Equal(5_000, AnalyticsLimits.MaxExportRows);
        Assert.Equal(16L * 1024 * 1024, AnalyticsLimits.MaxExportBytes);
        Assert.Equal(256, DiscoveryQueue.DefaultCapacity.Value);

        var options = new AdminOptions { DataRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-resource-bound-" + Guid.NewGuid().ToString("N")), HangfireWorkerCount = 99 };
        options.Validate();
        Assert.Equal(4, options.HangfireWorkerCount);
        Assert.Equal(25L * 1024 * 1024, options.MaxAttachmentBytes);
    }
}
