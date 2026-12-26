using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Contracts;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Components;

public enum AdminChartKind
{
    MixedPulse,
    Stepline,
    Area,
    OutcomeBars,
    Distribution,
    GroupedBar,
    PercentArea,
    OpportunityMatrix,
    PriceBridge,
    SegmentBar,
    PercentBar,
    CadenceLine,
    Heatmap,
    DualAxisBar,
    AttachmentBar,
    LengthBar,
    Histogram,
    CalibrationLine,
    DriftLine,
    StorageArea
}

public sealed record AdminChartDefinition(
    string Id,
    string Title,
    string Subtitle,
    AdminChartKind Kind,
    int SeriesStart,
    int SeriesCount,
    string? AxisTitle = null,
    int Height = 320);

/// <summary>
/// Frozen Gate-0 catalog: page subtitles, empty states, and chart definitions are composed from
/// <see cref="IAdminPageModule"/> and <see cref="IExclusiveChartModule"/> registrations supplied
/// by DI. Adding a page's charts or copy is a new module class — this file never changes.
/// Envelope-level helpers (<see cref="IsStale"/>, <see cref="IsPartial"/>, <see cref="HasData"/>)
/// stay static because they are pure functions of the payload.
/// </summary>
public sealed class AdminPageCatalog
{
    private static readonly AdminPageEmptyState FallbackEmpty = new(
        AdminModuleText.Text("No data available"),
        AdminModuleText.Text("The service returned no records for this scope."),
        AdminModuleText.Text("Reset filters"),
        null);

    private readonly Dictionary<AdminPageKey, NonEmptyString> _subtitles;
    private readonly Dictionary<AdminPageKey, AdminPageEmptyState> _emptyStates;
    private readonly Dictionary<AdminPageKey, AdminChartDefinition[]> _charts;
    private readonly IReadOnlyList<IExclusiveChartModule> _exclusiveCharts;
    private readonly IReadOnlyDictionary<SourceId, IPlatformDescriptor> _platforms;

    public AdminPageCatalog(
        IEnumerable<IAdminPageModule> pageModules,
        IEnumerable<IExclusiveChartModule> exclusiveChartModules,
        IEnumerable<IPlatformDescriptor> platformDescriptors)
    {
        ArgumentNullException.ThrowIfNull(pageModules);
        ArgumentNullException.ThrowIfNull(exclusiveChartModules);
        ArgumentNullException.ThrowIfNull(platformDescriptors);

        var modules = pageModules.ToArray();
        _subtitles = new Dictionary<AdminPageKey, NonEmptyString>();
        _emptyStates = new Dictionary<AdminPageKey, AdminPageEmptyState>();
        _charts = new Dictionary<AdminPageKey, AdminChartDefinition[]>();
        foreach (var module in modules)
        {
            if (_charts.ContainsKey(module.PageKey))
            {
                throw new InvalidOperationException($"Duplicate admin page module for '{module.PageKey}'.");
            }

            _charts[module.PageKey] = module.Charts.ToArray();
            if (module.Subtitle is { } subtitle)
            {
                _subtitles[module.PageKey] = subtitle;
            }

            if (module.EmptyState is { } emptyState)
            {
                _emptyStates[module.PageKey] = emptyState;
            }
        }

        _exclusiveCharts = exclusiveChartModules.ToArray();
        foreach (var exclusive in _exclusiveCharts)
        {
            if (!_charts.TryGetValue(exclusive.PageKey, out var existing))
            {
                _charts[exclusive.PageKey] = [exclusive.Chart];
            }
            else
            {
                _charts[exclusive.PageKey] = [.. existing, exclusive.Chart];
            }
        }

        _platforms = platformDescriptors.ToDictionary(static descriptor => descriptor.SourceId);
    }

    public PlainString Subtitle(AdminPageKey pageKey) =>
        _subtitles.TryGetValue(pageKey, out var subtitle) ? subtitle : PlainString.Empty;

    public AdminPageEmptyState Empty(AdminPageKey pageKey) =>
        _emptyStates.GetValueOrDefault(pageKey) ?? FallbackEmpty;

    public IReadOnlyList<AdminChartDefinition> ChartsFor(AdminPageKey pageKey) =>
        _charts.TryGetValue(pageKey, out var charts) ? charts : [];

    /// <summary>
    /// Capability gate notices for the page's exclusive charts: one notice per exclusive chart
    /// whose <see cref="IExclusiveChartModule.RequiredCapability"/> the owning platform does not
    /// declare as supported (or whose platform has no descriptor at all).
    /// </summary>
    public IReadOnlyList<CapabilityGateNotice> GateNoticesFor(AdminPageKey pageKey)
    {
        var notices = new List<CapabilityGateNotice>();
        foreach (var module in _exclusiveCharts)
        {
            if (module.PageKey != pageKey || module.RequiredCapability is not { } capability)
            {
                continue;
            }

            // /fc ancestor walk: SupportsCapability resolves exact declarations and inherited
            // micro-capabilities, so a chart gated on a child id is not falsely noticed when the
            // source declares only the parent.
            if (_platforms.TryGetValue(module.Source, out var platform)
                && platform.SupportsCapability(capability).Value)
            {
                continue;
            }

            var reason = platform is null
                ? $"Platform '{module.Source}' has no admin platform descriptor."
                : $"Platform '{platform.DisplayName.Value}' does not declare capability '{capability}'.";
            notices.Add(new CapabilityGateNotice(
                NonEmptyString.From(PlainString.From(module.Chart.Id)),
                module.Source,
                capability,
                NonEmptyString.From(PlainString.From(reason))));
        }

        return notices;
    }

    public static PlainBool IsStale(QueryEnvelope<DashboardPayload> envelope) =>
        PlainBool.From(
            envelope.Status == EnvelopeStatus.Stale
            || envelope.ProjectionLag > TimeSpan.FromMinutes(AnalyticsLimits.StaleProjectionMinutes)
            || envelope.Warnings.Any(w => w.Value.Contains("stale", StringComparison.OrdinalIgnoreCase)));

    public static PlainBool IsPartial(QueryEnvelope<DashboardPayload> envelope) =>
        PlainBool.From(
            envelope.Status is EnvelopeStatus.Partial or EnvelopeStatus.Degraded
            || envelope.Warnings.Any(w => w.Value.Contains("partial result", StringComparison.OrdinalIgnoreCase)
                || w.Value.Contains("some panels", StringComparison.OrdinalIgnoreCase)
                || w.Value.Contains("incomplete", StringComparison.OrdinalIgnoreCase)));

    public static PlainBool HasData(DashboardPayload payload) =>
        PlainBool.From(
            payload.Cards.Count > 0
            || payload.Series.Any(s => s.Points.Any(p => p.Value.HasValue))
            || payload.Categories.Count > 0
            || payload.Table?.Rows.Count > 0);
}
