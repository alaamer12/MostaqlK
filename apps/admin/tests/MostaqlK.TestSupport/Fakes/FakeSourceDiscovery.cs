using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Fakes;

/// <summary>
/// Canonical <see cref="ISourceDiscovery"/> fake: records every call in
/// <see cref="CallCount"/> and delegates to the scripted <see cref="Handler"/>.
/// The default handler returns an empty successful page; use
/// <see cref="ReturnSummaries"/> or assign <see cref="Handler"/> directly to
/// script listings. Contract conformance is proven by
/// <c>SourcePortContractTests</c> — drift here becomes a test failure.
/// </summary>
public sealed class FakeSourceDiscovery(SourceId source) : ISourceDiscovery
{
    private int _callCount;

    /// <inheritdoc />
    public SourceId Source { get; } = source;

    /// <summary>Number of <see cref="DiscoverAsync"/> invocations so far.</summary>
    public NonNegativeInt CallCount => NonNegativeInt.From(PlainInt.From(Volatile.Read(ref _callCount)));

    /// <summary>
    /// Scripted responder invoked with the caller's cancellation token (the
    /// source-shaped query string is intentionally not forwarded — fakes that
    /// need it can capture it via a custom handler). Defaults to an empty page.
    /// </summary>
    public Func<CancellationToken, Task<Result<IReadOnlyList<ProjectSummary>>>> Handler { get; set; } =
        _ => Task.FromResult(Result<IReadOnlyList<ProjectSummary>>.Ok([]));

    /// <summary>
    /// Per-item summary factory used by <see cref="ReturnSummaries"/>; defaults
    /// to <see cref="ProjectGenerator.Summary(SourceId?, SiteProjectId?)"/> for
    /// this fake's source.
    /// </summary>
    public Func<ProjectSummary> SummaryFactory { get; set; } = () => ProjectGenerator.Summary(source);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<ProjectSummary>>> DiscoverAsync(
        QueryString? queryParams,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _callCount);
        return Handler(cancellationToken);
    }

    /// <summary>Convenience: script the handler to return <paramref name="count"/> generated summaries per call.</summary>
    public void ReturnSummaries(int count) => Handler = _ => Task.FromResult(
        Result<IReadOnlyList<ProjectSummary>>.Ok(
            Enumerable.Range(0, count).Select(_ => SummaryFactory()).ToArray()));
}
