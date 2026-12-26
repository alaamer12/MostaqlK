using MostaqlK.Core.Environment;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Immutable fact bundle a flag decision may consult. Every axis is closed and
/// typed; <see langword="null"/> on an optional axis means "not applicable to
/// this evaluation" and never widens a targeting rule.
/// </summary>
/// <param name="Surface">Host surface executing the evaluation.</param>
/// <param name="Channel">Release channel of the running build.</param>
/// <param name="Environment">Deployment mode (<c>dev</c>/<c>test</c>/<c>staging</c>/<c>production</c>).</param>
/// <param name="Source">Monitored source the evaluation is scoped to, when any.</param>
/// <param name="AppVersion">Normalized app version string for <c>min_app_version</c> rules.</param>
/// <param name="Subject">Sticky-bucketing subject (install/account id); <see langword="null"/> disables percentage rollout.</param>
/// <param name="SupportedCapabilities">Capabilities the client/build actually supports; <see langword="null"/> means "unknown — do not gate on capabilities".</param>
public sealed record FlagEvaluationContext(
    FeatureSurface Surface,
    ReleaseChannel Channel,
    EnvironmentMode Environment,
    SourceId? Source = null,
    PlainString? AppVersion = null,
    BucketSubjectKey? Subject = null,
    IReadOnlySet<CapabilityId>? SupportedCapabilities = null);
