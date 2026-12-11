using System.Threading.Channels;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline;

/// <summary>
/// FIFO queue of work items awaiting a source's pipeline, backed by <see cref="Channel{T}"/> so
/// producers (the poll service, the backlog rehydration) and consumers (the worker pool) can run
/// concurrently without extra locking.
/// <para>
/// One instance per source, so items are addressed by <see cref="SourceProjectId"/> — the composite is
/// what keeps two sources' numeric ids from aliasing each other. Since v4 Phase 6 the element is an
/// <see cref="EnrichmentWorkItem"/> rather than a bare id, so <i>which work</i> travels beside
/// <i>which project</i>: bidder-batch resolution (R4.13) rides this same per-source queue and therefore
/// the same <c>TokenBucketRateLimiter</c> and worker pool as detail enrichment, instead of becoming a
/// parallel pipeline that someone has to remember to rate-limit.
/// </para>
/// </summary>
public sealed class DiscoveryQueue
{
    public static PositiveInt DefaultCapacity { get; } = PositiveInt.From(PlainInt.From(256));

    private readonly Channel<EnrichmentWorkItem> _channel;

    public DiscoveryQueue(PositiveInt? capacity = null)
    {
        var resolvedCapacity = capacity ?? DefaultCapacity;
        _channel = Channel.CreateBounded<EnrichmentWorkItem>(new BoundedChannelOptions(resolvedCapacity.Value)
        {
            SingleReader = false,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });
    }

    /// <summary>
    /// Approximate number of items currently queued awaiting enrichment. Used by
    /// <see cref="MostaqlK.UI.TrayIcon.TrayIconService"/> to detect a draining backlog. Counted as
    /// items, not projects, because a project can legitimately be queued twice with different kinds.
    /// </summary>
    public NonNegativeInt Count => NonNegativeInt.From(PlainInt.From(Math.Max(0, _channel.Reader.Count)));

    /// <summary>
    /// Enqueue one project's detail fetch — the ordinary discovery path. Kept as an id-taking overload
    /// because that is what every current producer means, and making them say
    /// <see cref="EnrichmentWorkItem.ForDetail"/> at the call site would add ceremony without adding
    /// information.
    /// </summary>
    public ValueTask EnqueueAsync(SourceProjectId projectId, CancellationToken cancellationToken = default) =>
        _channel.Writer.WriteAsync(EnrichmentWorkItem.ForDetail(projectId), cancellationToken);

    /// <summary>Enqueue explicit work, including <see cref="EnrichmentKind.BidderBatch"/>.</summary>
    public ValueTask EnqueueAsync(EnrichmentWorkItem item, CancellationToken cancellationToken = default) =>
        _channel.Writer.WriteAsync(item, cancellationToken);

    public IAsyncEnumerable<EnrichmentWorkItem> ReadAllAsync(CancellationToken cancellationToken = default) =>
        _channel.Reader.ReadAllAsync(cancellationToken);

    public void Complete() => _channel.Writer.TryComplete();
}
