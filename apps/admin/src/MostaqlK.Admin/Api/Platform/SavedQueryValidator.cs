using MostaqlK.Admin.Ingestion;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>Outcome of a saved-query validation ping against the source's live listing.</summary>
public sealed record SavedQueryValidation(PlainBool Accepted, NonNegativeInt ProjectCount);

/// <summary>
/// Validates a canonical saved query by fetching the source's listing ONCE through the same
/// guards the ingestion pipeline uses: <see cref="SourceAccessPolicy.PrepareAsync"/> for the
/// session/auth mode, <see cref="SourceRuntimeCollection"/> rate budget
/// (<c>WaitForDiscoveryAsync</c> shares the discovery permit pool, so a validation ping can
/// never out-run the site's tolerance), and the source's own
/// <see cref="ISourceDiscovery"/> — the site's filter grammar is honored verbatim because the
/// query string is passed through untouched.
/// </summary>
public sealed class SavedQueryValidator(
    IEnumerable<ISourceDiscovery> discoveries,
    SourceRuntimeCollection runtimes,
    SourceAccessPolicy access,
    PlatformEnablement enablement)
{
    /// <summary>
    /// Runs the validation ping. An already-<c>active</c> row short-circuits before this is
    /// called (dedup cache); a <c>disabled</c> or absent row always re-pings so a recovered
    /// site can re-activate its queries.
    /// </summary>
    public async Task<SavedQueryValidation> ValidateAsync(
        SavedQueryInput query,
        CancellationToken cancellationToken = default)
    {
        var source = query.Source;
        var runtime = runtimes.For(source);

        // A user explicitly asked for this fetch; the source-level enable switch still applies
        // (network silence is the platform's contract), but the global polling pause does not —
        // it governs background work, not an interactive validation.
        if (!enablement.IsEnabled(source).Value)
        {
            return new SavedQueryValidation(PlainBool.False, NonNegativeInt.Zero);
        }

        var prepared = await access.PrepareAsync(source, cancellationToken).ConfigureAwait(false);
        if (prepared.IsError.Value)
        {
            return new SavedQueryValidation(PlainBool.False, NonNegativeInt.Zero);
        }

        runtime.Rate.MaybeRecover(UtcTimestamp.Now());
        await runtime.Rate.WaitForDiscoveryAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        // Re-check after the rate wait: the operator may have disabled the source mid-ping.
        if (!enablement.IsEnabled(source).Value)
        {
            return new SavedQueryValidation(PlainBool.False, NonNegativeInt.Zero);
        }

        var discovery = discoveries.FirstOrDefault(d => d.Source == source);
        if (discovery is null)
        {
            return new SavedQueryValidation(PlainBool.False, NonNegativeInt.Zero);
        }

        var result = await discovery
            .DiscoverAsync(MostaqlK.Types.Brands.QueryString.From(PlainString.From(query.CanonicalQuery)), cancellationToken)
            .ConfigureAwait(false);
        if (result.IsError.Value)
        {
            // A rejected query is the query's fault, not the source's — do not mark the
            // runtime errored; the failure count lives on the query row itself.
            return new SavedQueryValidation(PlainBool.False, NonNegativeInt.Zero);
        }

        var count = Math.Min(result.Value.Count, int.MaxValue);
        runtime.MarkSuccess(UtcTimestamp.Now(), PlainBool.True);
        return new SavedQueryValidation(PlainBool.True, NonNegativeInt.From(PlainInt.From(count)));
    }
}
