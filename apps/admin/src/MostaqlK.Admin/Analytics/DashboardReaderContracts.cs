// FROZEN GATE-0 CONTRACTS — DO NOT DELETE OR "CLEAN UP".
//
// The reader seams below (IMultiPlatformAggregator, IParityDashboardReader,
// IClientsDashboardReader, IAbuseDashboardReader, IExtendedChartsReader) and their
// Stub*/Unsupported* implementations are INTENTIONAL. They were frozen during the
// Gate-0 parity baseline (see apps/admin/CHANGELOG.md, "Gate-0 parity baseline &
// contracts freeze") as the extension surface for in-flight multi-platform and
// per-domain dashboard features. Being registered in DI yet never resolved, and
// returning AnalyticsErrors.ReaderNotImplemented, is the designed state — not dead
// code. A future feature implements the real reader and swaps the registration.
// Removing these types breaks the frozen contract other agents build against.

using MostaqlK.Admin.Contracts;
using MostaqlK.Core;
using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Analytics;

/// <summary>
/// Everything a domain dashboard reader needs that <see cref="DashboardPageReader"/> already
/// receives per page: the validated scope plus the ambient projection/service context. Frozen
/// Gate-0 seam — feature agents implement readers against this record, not against internals.
/// </summary>
public sealed record DashboardReadContext(
    AnalyticsScope Scope,
    NonNegativeInt SampleCount,
    ProjectionStatus ProjectionStatus,
    SourceRegistry Registry,
    AnalyticsResourceSnapshot Resources);

/// <summary>
/// Multi-platform aggregation seam (reserved for the cross-platform aggregation feature).
/// Implementations must honor <see cref="MultiPlatformAggregationRequest.ScaleMode"/> and report
/// per-platform gaps through <see cref="MultiPlatformSeries{T}.Gates"/> instead of silently
/// dropping platforms.
/// </summary>
public interface IMultiPlatformAggregator
{
    public Task<Result<MultiPlatformSeries<PlainDecimal>>> AggregateAsync(
        MultiPlatformAggregationRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>Inputs for one cross-platform metric aggregation.</summary>
public sealed record MultiPlatformAggregationRequest(
    NonEmptyString MetricKey,
    IReadOnlyList<SourceId> Sources,
    UtcTimestamp? FromUtc = null,
    UtcTimestamp? ToUtc = null,
    AggregationScaleMode ScaleMode = AggregationScaleMode.Absolute);

/// <summary>
/// Cross-source capability parity reader. The shipped implementation is a thin adapter over
/// <see cref="CapabilityEvaluator.BuildParityReport"/> — no stub needed because the capability
/// layer already computes the matrix.
/// </summary>
public interface IParityDashboardReader
{
    /// <summary>
    /// Builds the parity report over <paramref name="sources"/>; an empty list means every
    /// registered source.
    /// </summary>
    public Task<Result<ParityReport>> ReadAsync(
        IReadOnlyList<SourceId> sources,
        CancellationToken cancellationToken = default);
}

/// <summary>Client/owner cohort analytics reader (segment composition, posting cadence, re-posts).</summary>
public interface IClientsDashboardReader
{
    public Task<Result<DashboardPageResult>> ReadAsync(
        DashboardReadContext context,
        CancellationToken cancellationToken = default);
}

/// <summary>One abuse/fraud signal row for admin review.</summary>
public sealed record AbuseSignal(
    NonEmptyString Key,
    NonEmptyString Label,
    NonEmptyString Severity,
    NonEmptyString Detail);

/// <summary>Payload returned by <see cref="IAbuseDashboardReader"/>.</summary>
public sealed record AbuseDashboardPayload(
    IReadOnlyList<AbuseSignal> Signals,
    IReadOnlyList<MetricCard> Cards,
    IReadOnlyList<NonEmptyString> Insights);

/// <summary>Abuse/anomaly detection reader (bid spam, repost storms, unrealistic budgets).</summary>
public interface IAbuseDashboardReader
{
    public Task<Result<AbuseDashboardPayload>> ReadAsync(
        DashboardReadContext context,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Extended chart-series reader for charts beyond the frozen page catalog (per-platform
/// exclusive charts and future analytics). Returns ready <see cref="SeriesDataset"/> rows so the
/// caller never touches SQL.
/// </summary>
public interface IExtendedChartsReader
{
    public Task<Result<IReadOnlyList<SeriesDataset>>> ReadAsync(
        AdminPageKey page,
        DashboardReadContext context,
        CancellationToken cancellationToken = default);
}

/// <summary>Gate-0 fallback for the multi-platform aggregator until the feature lands.</summary>
public sealed class UnsupportedMultiPlatformAggregator : IMultiPlatformAggregator
{
    public Task<Result<MultiPlatformSeries<PlainDecimal>>> AggregateAsync(
        MultiPlatformAggregationRequest request,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<MultiPlatformSeries<PlainDecimal>>.Err(
            AnalyticsErrors.ReaderNotImplemented(PlainString.From("multi_platform_aggregator"))));
}

/// <summary>
/// Thin adapter over <see cref="CapabilityEvaluator.BuildParityReport"/>: resolves the requested
/// source ids against the DI-registered descriptors and delegates all matrix math to Capabilities.
/// </summary>
public sealed class CapabilityParityDashboardReader(IEnumerable<ISourceDescriptor> descriptors) : IParityDashboardReader
{
    private readonly IReadOnlyList<ISourceDescriptor> _descriptors = descriptors.ToArray();

    public Task<Result<ParityReport>> ReadAsync(
        IReadOnlyList<SourceId> sources,
        CancellationToken cancellationToken = default)
    {
        ISourceDescriptor[] scope;
        if (sources.Count == 0)
        {
            scope = [.. _descriptors];
        }
        else
        {
            var wanted = new HashSet<SourceId>(sources);
            scope = _descriptors.Where(descriptor => wanted.Contains(descriptor.Id)).ToArray();
        }

        return Task.FromResult(Result<ParityReport>.Ok(CapabilityEvaluator.BuildParityReport(scope)));
    }
}

/// <summary>Gate-0 fallback for the clients reader until the feature lands.</summary>
public sealed class StubClientsDashboardReader : IClientsDashboardReader
{
    public Task<Result<DashboardPageResult>> ReadAsync(
        DashboardReadContext context,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<DashboardPageResult>.Err(
            AnalyticsErrors.ReaderNotImplemented(PlainString.From("clients_dashboard"))));
}

/// <summary>Gate-0 fallback for the abuse reader until the feature lands.</summary>
public sealed class StubAbuseDashboardReader : IAbuseDashboardReader
{
    public Task<Result<AbuseDashboardPayload>> ReadAsync(
        DashboardReadContext context,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<AbuseDashboardPayload>.Err(
            AnalyticsErrors.ReaderNotImplemented(PlainString.From("abuse_dashboard"))));
}

/// <summary>Gate-0 fallback for the extended charts reader until the feature lands.</summary>
public sealed class StubExtendedChartsReader : IExtendedChartsReader
{
    public Task<Result<IReadOnlyList<SeriesDataset>>> ReadAsync(
        AdminPageKey page,
        DashboardReadContext context,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<IReadOnlyList<SeriesDataset>>.Err(
            AnalyticsErrors.ReaderNotImplemented(PlainString.From("extended_charts"))));
}
