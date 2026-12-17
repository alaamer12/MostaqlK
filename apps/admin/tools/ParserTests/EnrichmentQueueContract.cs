using System.Threading.Channels;
using MostaqlK.Core.Sources;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace ParserTests;

/// <summary>
/// Phase 6's queue rewire (v4 R4.13), driven for real. The queue and its work item touch nothing but
/// <c>System.Threading.Channels</c> and <see cref="SourceProjectId"/>, so this harness can write items
/// into a live channel and read them back — which proves the element change rather than paraphrasing it.
/// The property that actually matters is stated in the type's own comment: <i>which work</i> now
/// travels beside <i>which project</i>, and neither a source's identity nor a project's numeric id is
/// allowed to alias across the composite.
/// </summary>
internal static class EnrichmentQueueContract
{
    public static void Verify(Action<string, bool, string?> report, string root) // boundary: gate report callback + repo-root path strings
    {
        void check(string name, bool condition, string? detail = null) => report(name, condition, detail);

        var mostaql = SourceId.From(PlainString.From("mostaql"));
        var nafezly = SourceId.From(PlainString.From("nafezly"));
        var mqProject = new SourceProjectId(mostaql, SiteProjectId.From(PlainLong.From(1271465)));
        var nfProject = new SourceProjectId(nafezly, SiteProjectId.From(PlainLong.From(1271465)));

        var queue = new DiscoveryQueue();

        // 1. The legacy producer keeps its meaning: handing it a bare id asks for detail work.
        queue.EnqueueAsync(mqProject).AsTask().GetAwaiter().GetResult();
        queue.EnqueueAsync(EnrichmentWorkItem.ForBidders(nfProject)).AsTask().GetAwaiter().GetResult();
        check("queue counts items, not projects", queue.Count.Value == 2, $"count={queue.Count}");

        var first = ReadOne(queue);
        check("a bare id enqueues Detail work",
            first.Kind == EnrichmentKind.Detail && first.Project == mqProject,
            $"got kind={first.Kind} project={first.Project}");

        var second = ReadOne(queue);
        check("an explicit item keeps its kind",
            second.Kind == EnrichmentKind.BidderBatch && second.Project == nfProject,
            $"got kind={second.Kind} project={second.Project}");

        // 2. The aliasing guarantee survives the element change: the same numeric id on two sources is
        //    two different pieces of work, which is the whole reason the element carries the composite.
        check("the same numeric id on two sources stays two distinct items",
            first.Project != second.Project && first.Project.ProjectId == second.Project.ProjectId,
            $"first={first.Project} second={second.Project}");

        // 3. FIFO across kinds — a batch request must not jump the line and starve discovery.
        var order = new DiscoveryQueue();
        order.EnqueueAsync(new SourceProjectId(mostaql, SiteProjectId.From(PlainLong.From(1)))).AsTask().GetAwaiter().GetResult();
        order.EnqueueAsync(EnrichmentWorkItem.ForBidders(new SourceProjectId(mostaql, SiteProjectId.From(PlainLong.From(2))))).AsTask().GetAwaiter().GetResult();
        order.EnqueueAsync(new SourceProjectId(mostaql, SiteProjectId.From(PlainLong.From(3)))).AsTask().GetAwaiter().GetResult();
        var ids = ReadThree(order);
        check("order is preserved across kinds", ids.Count == 3 && ids[0] == 1 && ids[1] == 2 && ids[2] == 3,
            $"ids=[{string.Join(",", ids)}]");

        // 4. Complete() ends the readers — the shutdown path must not strand a worker loop.
        queue.Complete();
        var drained = 0;
        try
        {
            var enumerator = queue.ReadAllAsync().GetAsyncEnumerator();
            while (enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult())
            {
                drained++;
            }
        }
        catch (ChannelClosedException)
        {
            drained = -1;
        }

        check("a completed queue closes its readers rather than hanging them", drained == 0, $"drained={drained}");

        // 5. The resolver is not shipped, so nothing may enqueue batch work yet — an unreachable kind
        //    is fine, a silent no-op producer is the failure mode this gate exists to prevent.
        var producers = 0;
        var routedGuard = false;
        foreach (var dir in RepoPaths.AllMauiClientRoots
            .SelectMany(r => new[] { $"{r}/Services", $"{r}/Features", $"{r}/UI" })
            .Concat(RepoPaths.AllCoreTierRoots))
        {
            var full = Path.Combine(root, dir);
            if (!Directory.Exists(full))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(full, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                if (Path.GetFileName(file) != "EnrichmentWorkItem.cs" && text.Contains("ForBidders(", StringComparison.Ordinal))
                {
                    producers++;
                }

                if (Path.GetFileName(file) == "EnrichmentWorker.cs")
                {
                    routedGuard = text.Contains("item.Kind != EnrichmentKind.Detail", StringComparison.Ordinal)
                        && text.Contains("KindUnrouted", StringComparison.Ordinal);
                }
            }
        }

        check("no producer enqueues bidder-batch work before the resolver exists",
            producers == 0, $"producerSites={producers}");
        check("the worker refuses to process a non-Detail kind as if it were Detail", routedGuard);
    }

    private static EnrichmentWorkItem ReadOne(DiscoveryQueue queue)
    {
        var enumerator = queue.ReadAllAsync().GetAsyncEnumerator();
        if (!enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult())
        {
            throw new InvalidOperationException("queue produced nothing");
        }

        return enumerator.Current;
    }

    private static List<long> ReadThree(DiscoveryQueue queue)
    {
        var ids = new List<long>();
        var enumerator = queue.ReadAllAsync().GetAsyncEnumerator();
        while (ids.Count < 3 && enumerator.MoveNextAsync().AsTask().GetAwaiter().GetResult())
        {
            ids.Add(enumerator.Current.Project.ProjectId.Primitive.Value);
        }

        return ids;
    }
}
