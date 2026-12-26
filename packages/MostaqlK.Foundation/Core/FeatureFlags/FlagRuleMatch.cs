using MostaqlK.Core.Environment;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Single definition of <c>null == wildcard</c> rule matching shared by the pure
/// <see cref="FlagRuleEngine"/> and mirrored by the <c>ff_targeting_rules</c>
/// SQL schema (NULL column = wildcard). Every axis predicate lives here so a new
/// targeting axis touches exactly one file.
/// </summary>
public static partial class FlagRuleMatch
{
    /// <summary>Surface axis: rule <paramref name="rule"/> is null (wildcard) or equals context.</summary>
    public static PlainBool SurfaceMatches(FeatureSurface? rule, FeatureSurface context) =>
        PlainBool.From(rule is null || rule.Value == context);

    /// <summary>Channel axis: rule <paramref name="rule"/> is null (wildcard) or equals context.</summary>
    public static PlainBool ChannelMatches(ReleaseChannel? rule, ReleaseChannel context) =>
        PlainBool.From(rule is null || rule.Value == context);

    /// <summary>Environment axis: rule <paramref name="rule"/> is null (wildcard) or equals context.</summary>
    public static PlainBool EnvironmentMatches(EnvironmentMode? rule, EnvironmentMode context) =>
        PlainBool.From(rule is null || rule.Value == context);

    /// <summary>Source axis: rule <paramref name="rule"/> is null (wildcard) or equals context source.</summary>
    public static PlainBool SourceMatches(SourceId? rule, SourceId? context) =>
        PlainBool.From(rule is null || (context is { } c && c == rule.Value));

    /// <summary>
    /// Version axis: rule <paramref name="minAppVersion"/> is null (wildcard) or the
    /// context's <see cref="FlagEvaluationContext.AppVersion"/> parses and is
    /// greater-than-or-equal. Unparseable context versions never satisfy a
    /// versioned rule (fail closed).
    /// </summary>
    public static PlainBool MinAppVersionMatches(PlainString? minAppVersion, PlainString? appVersion)
    {
        if (minAppVersion is not { } min)
        {
            return PlainBool.True;
        }

        if (appVersion is not { } actual
            || !Version.TryParse(min.Value, out var minParsed)
            || !Version.TryParse(actual.Value, out var actualParsed))
        {
            return PlainBool.False;
        }

        return PlainBool.From(actualParsed >= minParsed);
    }

    /// <summary>
    /// Capability axis: every <paramref name="required"/> capability must be
    /// present in the context's supported set. A null context set means "unknown"
    /// and never satisfies a capability requirement (fail closed); an empty
    /// requirement list always matches.
    /// </summary>
    public static PlainBool CapabilitiesMatch(
        IReadOnlyList<CapabilityId>? required,
        IReadOnlySet<CapabilityId>? supported)
    {
        if (required is null || required.Count == 0)
        {
            return PlainBool.True;
        }

        if (supported is null)
        {
            return PlainBool.False;
        }

        return PlainBool.From(required.All(supported.Contains));
    }

    /// <summary>
    /// Full single-rule predicate: enabled flag, every wildcard axis matching,
    /// and — when the rule carries a rollout permille — the subject's sticky
    /// bucket inside the rollout. A permille rule without a subject never matches
    /// (fail closed: you cannot bucket an anonymous evaluation).
    /// </summary>
    public static PlainBool Matches(FlagTargetingRule rule, FlagEvaluationContext context)
    {
        if (!rule.Enabled.Value
            || !SurfaceMatches(rule.Surface, context.Surface).Value
            || !ChannelMatches(rule.Channel, context.Channel).Value
            || !EnvironmentMatches(rule.Environment, context.Environment).Value
            || !SourceMatches(rule.SourceId, context.Source).Value
            || !MinAppVersionMatches(rule.MinAppVersion, context.AppVersion).Value
            || !CapabilitiesMatch(rule.RequiredCapabilities, context.SupportedCapabilities).Value)
        {
            return PlainBool.False;
        }

        if (rule.RolloutPermille is { } permille)
        {
            if (permille.Value > StickyBucketHash.BucketCount.Value)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(rule), permille.Value, "RolloutPermille must be within 0..10000.");
            }

            if (context.Subject is not { } subject)
            {
                return PlainBool.False;
            }

            return StickyBucketHash.IsInRollout(rule.FlagKey, subject, permille);
        }

        return PlainBool.True;
    }
}
