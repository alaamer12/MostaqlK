using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Fakes;

/// <summary>
/// Canonical <see cref="ISourceEnrichment"/> fake: records every call in
/// <see cref="CallCount"/> and delegates to the scripted <see cref="Handler"/>.
/// The default handler returns
/// <see cref="EnrichmentDetailsGenerator.Enriched(SourceId?, SiteProjectId?)"/>
/// echoing the requested key, so out-of-the-box the fake satisfies the same
/// enrichment contract the real source wrappers honor. Contract conformance is
/// proven by <c>SourcePortContractTests</c> — drift here becomes a test failure.
/// </summary>
public sealed class FakeSourceEnrichment(SourceId source) : ISourceEnrichment
{
    private int _callCount;

    /// <inheritdoc />
    public SourceId Source { get; } = source;

    /// <summary>Number of <see cref="EnrichAsync"/> invocations so far.</summary>
    public NonNegativeInt CallCount => NonNegativeInt.From(PlainInt.From(Volatile.Read(ref _callCount)));

    /// <summary>
    /// Scripted responder invoked with the requested key and the caller's
    /// cancellation token. Defaults to a contract-satisfying enriched payload
    /// for the requested source/project.
    /// </summary>
    public Func<SourceProjectId, CancellationToken, Task<Result<ProjectDetails>>> Handler { get; set; } =
        (key, _) => Task.FromResult(Result<ProjectDetails>.Ok(
            EnrichmentDetailsGenerator.Enriched(key.Source, key.ProjectId)));

    /// <inheritdoc />
    public Task<Result<ProjectDetails>> EnrichAsync(
        SourceProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _callCount);
        return Handler(projectId, cancellationToken);
    }
}
