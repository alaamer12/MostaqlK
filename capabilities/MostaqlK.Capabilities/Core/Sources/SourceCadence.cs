using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Sources;

/// <summary>
/// Cadence facts that are shared between the settings catalog and the engine, so the number a row
/// advertises and the number a pipeline runs cannot drift apart.
/// <para>
/// The scan interval is a SYSTEM value (one setting for every platform) while the tolerance for being
/// polled is a fact about ONE site, so the effective cadence is the shared value clamped UP to the
/// site's floor: <see cref="ISourceDescriptor.MinSafePollIntervalSeconds"/>. Every consumer goes
/// through <see cref="ClampPollInterval"/>, because three copies of one clamp is three chances to
/// lie: the desktop pipeline start-up
/// (<c>Services/Pipeline/SourcePipelineOrchestrator.cs</c>), the live settings apply and the
/// onboarding cards (<c>Features/</c>), the feed header caption
/// (<c>Features/Projects/ViewModels/ProjectFeedViewModel.cs</c>), and the Admin's recurring scheduler
/// (<c>src/MostaqlK.Admin/Hangfire/JobRegistry.cs</c>, which turns the clamped value into its cron).
/// </para>
/// <para>
/// <see cref="ClampRequestsPerMinute"/> is the same rule for the request RATE: the operator's number
/// is bounded by the site's own ceiling. The Admin applies it
/// (<c>src/MostaqlK.Admin/Ingestion/SourceRuntime.cs</c>); the desktop pipeline's limiter
/// (<c>Services/Pipeline/SourcePipelineFactory.cs</c>) still builds straight from the stored value,
/// so on desktop a raised setting is bounded only by the limiter's own band.
/// </para>
/// </summary>
public static class SourceCadence
{
    /// <summary>Ceiling the poll loop never exceeds, whatever is stored (the settings row validates the same band).</summary>
    public static PollIntervalSeconds MaxPollIntervalSeconds { get; } = PollIntervalSeconds.From(PlainInt.From(3600));

    /// <summary>Untouched-install cadence; the system row's default literal is this same number.</summary>
    public static PollIntervalSeconds DefaultPollIntervalSeconds { get; } = PollIntervalSeconds.From(PlainInt.From(30));

    /// <summary>Untouched-install detail-fetch concurrency; the system row's default literal is this same number.</summary>
    public static PositiveInt DefaultParallelDetailFetches { get; } = PositiveInt.From(PlainInt.From(2));

    public static PollIntervalSeconds ClampPollInterval(this ISourceDescriptor descriptor, PollIntervalSeconds requestedSeconds)
    {
        int clamped = Math.Clamp(
            requestedSeconds.Primitive.Value,
            descriptor.MinSafePollIntervalSeconds.Primitive.Value,
            MaxPollIntervalSeconds.Primitive.Value);
        return PollIntervalSeconds.From(PlainInt.From(clamped));
    }

    /// <summary>
    /// The operator's requests-per-minute, never above what this site's module declares safe. The
    /// lower bound keeps a zeroed or negative setting from switching a source off by accident; the
    /// host's own global band is applied by the caller on top of this.
    /// </summary>
    public static RateLimitRpm ClampRequestsPerMinute(this ISourceDescriptor descriptor, RateLimitRpm requestedPerMinute)
    {
        int clamped = Math.Clamp(
            requestedPerMinute.Primitive.Value,
            1,
            descriptor.MaxRequestsPerMinute.Primitive.Value);
        return RateLimitRpm.From(PlainInt.From(clamped));
    }
}
