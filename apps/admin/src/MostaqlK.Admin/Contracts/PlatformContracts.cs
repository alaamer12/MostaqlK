using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Contracts;

/// <summary>
/// How cross-platform metric values are normalized before they are compared or charted together.
/// Frozen Gate-0 contract: aggregation features must pick one mode explicitly, never infer it.
/// </summary>
public enum AggregationScaleMode
{
    /// <summary>
    /// Values stay in each platform's own unit and are never summed across platforms
    /// (the shipped behavior: GMV and medians remain per-source).
    /// </summary>
    Absolute,

    /// <summary>
    /// Each platform contributes an equal-weight index so differently-scaled metrics can be
    /// compared on one axis. Index math belongs to the aggregator, not to chart code.
    /// </summary>
    EqualWeightIndex,
}

/// <summary>
/// One metric observed independently per platform. <see cref="PlatformValues"/> is keyed by
/// <see cref="SourceId"/>; a platform absent from the dictionary reported no data, which is not
/// the same as a measured zero. <see cref="Gates"/> carries the capability notices that explain
/// why a platform is missing from the series.
/// </summary>
/// <typeparam name="T">The per-platform value type (e.g. <see cref="PlainDecimal"/>).</typeparam>
public sealed record MultiPlatformSeries<T>(
    NonEmptyString MetricKey,
    AggregationScaleMode ScaleMode,
    IReadOnlyDictionary<SourceId, T> PlatformValues,
    IReadOnlyList<CapabilityGateNotice> Gates);

/// <summary>
/// Declarative notice that a chart or metric is gated because a platform does not declare the
/// capability it requires. Rendered as an inline notice; never thrown.
/// </summary>
/// <param name="Subject">Chart id or metric key being gated.</param>
/// <param name="Source">Platform that lacks the capability.</param>
/// <param name="Capability">Capability the platform does not declare as supported.</param>
/// <param name="Reason">Human-readable explanation, safe to render verbatim.</param>
public sealed record CapabilityGateNotice(
    NonEmptyString Subject,
    SourceId Source,
    CapabilityId Capability,
    NonEmptyString Reason);

/// <summary>
/// Admin-side view of one monitored platform: identity, display name, brand color, the split
/// between baseline and platform-exclusive capabilities, and the raw-status → canonical-value
/// taxonomy used to normalize platform-specific enums before cross-platform comparison.
/// Implementations are module-owned data; shared admin code consumes this contract only.
/// </summary>
public interface IPlatformDescriptor
{
    /// <summary>The platform's source identity (<c>mostaql</c>, <c>nafezly</c>, ...).</summary>
    public SourceId SourceId { get; }

    /// <summary>Latin-script display name used in admin labels.</summary>
    public NonEmptyString DisplayName { get; }

    /// <summary>Brand color token backing this platform's chart series.</summary>
    public HexColor BrandColor { get; }

    /// <summary>
    /// Capabilities every platform is expected to provide (manifest declarations whose
    /// availability is <see cref="CapabilityAvailability.Public"/> or
    /// <see cref="CapabilityAvailability.AuthenticatedOnly"/>).
    /// </summary>
    public IReadOnlyList<CapabilityId> BaselineCapabilities { get; }

    /// <summary>Capabilities only this platform declares (<see cref="CapabilityAvailability.Exclusive"/>).</summary>
    public IReadOnlyList<CapabilityId> ExclusiveCapabilities { get; }

    /// <summary>
    /// Raw status/enum string → canonical value map, keyed by the lowercased raw token the
    /// platform emits (e.g. <c>"open"</c>, <c>"in_progress"</c>, <c>"completed"</c>). Unmapped
    /// raw values pass through unchanged; consumers must not assume total coverage.
    /// </summary>
    public IReadOnlyDictionary<PlainString, PlainString> ValueTaxonomyMap { get; }
}

/// <summary>
/// Shared derivation of the capability split from a source's own
/// <see cref="SourceCapabilityManifest"/> so platform descriptors cannot drift from the module
/// manifest they describe.
/// </summary>
internal static class PlatformCapabilitySplit
{
    public static IReadOnlyList<CapabilityId> Baseline(SourceCapabilityManifest manifest) =>
        manifest.Declarations
            .Where(static declaration => declaration.Availability
                is CapabilityAvailability.Public or CapabilityAvailability.AuthenticatedOnly)
            .Select(static declaration => declaration.Id)
            .ToArray();

    public static IReadOnlyList<CapabilityId> Exclusive(SourceCapabilityManifest manifest) =>
        manifest.ExclusiveDeclarations
            .Select(static declaration => declaration.Id)
            .ToArray();
}

/// <summary>
/// Platform descriptor for the Mostaql source. Reads identity, brand, and capability split from
/// the registered <see cref="ISourceDescriptor"/> so admin presentation cannot drift from the
/// module's own manifest; only the value taxonomy is admin-owned data.
/// </summary>
public sealed class MostaqlPlatformDescriptor : IPlatformDescriptor
{
    private readonly ISourceDescriptor _source;

    public MostaqlPlatformDescriptor(SourceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _source = registry.Get(SourceId.Mostaql);
        BaselineCapabilities = PlatformCapabilitySplit.Baseline(_source.CapabilityManifest);
        ExclusiveCapabilities = PlatformCapabilitySplit.Exclusive(_source.CapabilityManifest);
    }

    public SourceId SourceId => _source.Id;

    public NonEmptyString DisplayName => _source.DisplayNameLatin;

    public HexColor BrandColor => _source.Brands.Brand;

    public IReadOnlyList<CapabilityId> BaselineCapabilities { get; }

    public IReadOnlyList<CapabilityId> ExclusiveCapabilities { get; }

    /// <summary>
    /// Mostaql emits Arabic status text on detail pages (<c>ProjectStatus</c> is stored verbatim)
    /// alongside the canonical lifecycle tokens the analytics SQL already recognizes. Unmapped
    /// values pass through; extend this table when a new raw token is observed.
    /// </summary>
    public IReadOnlyDictionary<PlainString, PlainString> ValueTaxonomyMap { get; } =
        PlatformValueTaxonomy.Shared;
}

/// <summary>
/// Platform descriptor for the Nafezly source, mirroring <see cref="MostaqlPlatformDescriptor"/>.
/// Nafezly's observed state vocabulary is recorded in the source module's
/// <c>NafezlyStates</c>; this map routes those raw tokens to the same canonical lifecycle values.
/// </summary>
public sealed class NafezlyPlatformDescriptor : IPlatformDescriptor
{
    private readonly ISourceDescriptor _source;

    public NafezlyPlatformDescriptor(SourceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _source = registry.Get(NafezlySource.Instance.Id);
        BaselineCapabilities = PlatformCapabilitySplit.Baseline(_source.CapabilityManifest);
        ExclusiveCapabilities = PlatformCapabilitySplit.Exclusive(_source.CapabilityManifest);
    }

    public SourceId SourceId => _source.Id;

    public NonEmptyString DisplayName => _source.DisplayNameLatin;

    public HexColor BrandColor => _source.Brands.Brand;

    public IReadOnlyList<CapabilityId> BaselineCapabilities { get; }

    public IReadOnlyList<CapabilityId> ExclusiveCapabilities { get; }

    /// <inheritdoc cref="MostaqlPlatformDescriptor.ValueTaxonomyMap"/>
    public IReadOnlyDictionary<PlainString, PlainString> ValueTaxonomyMap { get; } =
        PlatformValueTaxonomy.Shared;
}

/// <summary>
/// Canonical lifecycle tokens shared by the admin analytics queries
/// (<c>open</c>, <c>in_progress</c>, <c>completed</c>, <c>awarded</c>, <c>closed</c>,
/// <c>expired</c>, <c>cancelled</c>, <c>unknown</c>) plus the raw Arabic status strings both
/// sources print on their detail pages. Keys are lowercase raw tokens; lookups must lowercase
/// the incoming value first.
/// </summary>
internal static class PlatformValueTaxonomy
{
    private static PlainString P(string value) => PlainString.From(value);

    public static IReadOnlyDictionary<PlainString, PlainString> Shared { get; } =
        new Dictionary<PlainString, PlainString>
        {
            [P("open")] = P("open"),
            [P("مفتوح")] = P("open"),
            [P("in_progress")] = P("in_progress"),
            [P("تحت التنفيذ")] = P("in_progress"),
            [P("قيد التنفيذ")] = P("in_progress"),
            [P("completed")] = P("completed"),
            [P("مكتمل")] = P("completed"),
            [P("awarded")] = P("awarded"),
            [P("تم التنفيذ")] = P("awarded"),
            [P("closed")] = P("closed"),
            [P("مغلق")] = P("closed"),
            [P("expired")] = P("expired"),
            [P("منتهي")] = P("expired"),
            [P("cancelled")] = P("cancelled"),
            [P("ملغي")] = P("cancelled"),
        };
}
