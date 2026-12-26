using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Port (Date-Don't-Marry seam) for sources that can supply evaluated flag
/// values: the admin SQLite authority, the on-disk snapshot cache, per-source
/// settings, or a remote Platform API consumer. Implementations NEVER throw for
/// expected failures — they return <see cref="Result{T}"/> carrying
/// <see cref="FeatureFlagErrors"/> codes so the evaluator can fall back to stale
/// data or safe defaults.
/// </summary>
public interface IFeatureFlagSource
{
    /// <summary>
    /// Returns the evaluated flag snapshot for <paramref name="context"/>, or an
    /// error result describing why no fresh snapshot is available.
    /// </summary>
    public ValueTask<Result<FlagSnapshot>> GetSnapshotAsync(
        FlagEvaluationContext context,
        CancellationToken cancellationToken = default);
}
