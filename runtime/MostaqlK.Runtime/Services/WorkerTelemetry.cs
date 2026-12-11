using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// Live per-worker figures reported by <see cref="Pipeline.WorkerPool.EnrichmentWorker"/> and shown
/// by the Lighthouse Radar's worker tooltip (status, current project, processing time, completed
/// count, success rate).
/// </summary>
public sealed class WorkerTelemetry
{
    public WorkerTelemetry(NonNegativeInt index) => Index = index;

    public NonNegativeInt Index { get; }

    public WorkerState State { get; set; } = WorkerState.Idle;

    public SiteProjectId? CurrentProjectId { get; set; }

    public PlainString CurrentProjectTitle { get; set; } = PlainString.Empty;

    /// <summary>Set while the worker is processing; null once it finished.</summary>
    public UtcTimestamp? ProcessingStartedAt { get; set; }

    public NonNegativeInt CompletedCount { get; set; } = NonNegativeInt.Zero;

    public NonNegativeInt ErrorCount { get; set; } = NonNegativeInt.Zero;

    /// <summary>Duration of the most recently finished enrichment, in seconds.</summary>
    public NonNegativeDouble LastProcessingSeconds { get; set; } = NonNegativeDouble.Zero;

    /// <summary>Seconds spent on the current project, or the last one once idle.</summary>
    public NonNegativeDouble ElapsedSeconds => ProcessingStartedAt is null
        ? LastProcessingSeconds
        : NonNegativeDouble.From(PlainDouble.From(
            Math.Max(0, (DateTimeOffset.UtcNow - ProcessingStartedAt.Value.Primitive.Value).TotalSeconds)));

    /// <summary>Share of attempts that completed successfully (1.0 when nothing ran yet).</summary>
    public UnitIntervalDouble SuccessRate
    {
        get
        {
            var total = CompletedCount.Value + ErrorCount.Value;
            return total == 0
                ? UnitIntervalDouble.One
                : UnitIntervalDouble.ClampFrom(FiniteDouble.From(PlainDouble.From(CompletedCount.Value / (double)total)));
        }
    }
}
