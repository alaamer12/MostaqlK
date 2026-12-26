using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Composed view over a fixed source set plus an optional <c>/ff</c> evaluator: the single entry
/// point consumers use for effective (flag-aware, ancestor-resolved) capability verdicts.
/// Pure domain — holds references only, zero I/O.
/// </summary>
public sealed class EffectiveSourceCatalog
{
    /// <summary>Empty catalog: no sources, no flags.</summary>
    public static EffectiveSourceCatalog Empty { get; } = new([]);

    private readonly IReadOnlyList<ISourceDescriptor> _sources;

    /// <summary>Creates a catalog over <paramref name="sources"/> with optional flag evaluator.</summary>
    public EffectiveSourceCatalog(
        IEnumerable<ISourceDescriptor> sources,
        IFeatureFlagEvaluator? featureFlags = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        _sources = sources.ToList().AsReadOnly();
        FeatureFlags = featureFlags;
    }

    /// <summary>Sources in this catalog.</summary>
    public IReadOnlyList<ISourceDescriptor> Sources => _sources;

    /// <summary>Optional flag evaluator composing <c>/ff</c> gating; <see langword="null"/> = structural-only.</summary>
    public IFeatureFlagEvaluator? FeatureFlags { get; }

    /// <summary>
    /// Evaluates <paramref name="capabilityId"/> across all catalog sources with flag composition.
    /// </summary>
    public CapabilityEvaluation EvaluateEffective(CapabilityId capabilityId) =>
        CapabilityEvaluator.EvaluateEffective(_sources, capabilityId, _sources, FeatureFlags);

    /// <summary>
    /// Unified <c>/fc</c>+<c>/ff</c> check for <paramref name="capabilityId"/> across all catalog
    /// sources, honoring <see cref="CapabilityFlagBindings"/> when no explicit flag is given.
    /// </summary>
    public FeatureAvailability Check(CapabilityId capabilityId, FeatureFlagKey? gateFlag = null) =>
        FeatureAccess.Check(_sources, _sources, capabilityId, gateFlag, FeatureFlags);

    /// <summary>
    /// Returns the degrade mode a consumer surface should apply for <paramref name="capabilityId"/>,
    /// per the <see cref="CapabilityDegradationProfiles"/> row for <paramref name="surfaceKind"/>.
    /// </summary>
    public CapabilityDegradeMode DegradeModeFor(
        CapabilityId capabilityId,
        CapabilitySurfaceKind surfaceKind,
        FeatureFlagKey? gateFlag = null)
    {
        CapabilityDegradationProfile profile = CapabilityDegradationProfiles.Require(surfaceKind);
        FeatureAvailability availability = Check(capabilityId, gateFlag);
        PlainBool flagDisabled = PlainBool.From(
            availability.Status == FeatureAvailabilityStatus.DisabledByFlag);
        CapabilityCoverageMode coverage = availability.Status switch
        {
            FeatureAvailabilityStatus.Available => CapabilityCoverageMode.Full,
            FeatureAvailabilityStatus.Partial => CapabilityCoverageMode.Partial,
            _ => CapabilityCoverageMode.Unavailable,
        };
        return profile.DegradeFor(coverage, flagDisabled);
    }
}
