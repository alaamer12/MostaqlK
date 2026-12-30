using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Pure functional core of /ff: catalog validation and targeting-rule evaluation.
/// Zero I/O, zero ambient state, zero product names — every input is a parameter,
/// every output deterministic. The imperative shell
/// (<c>RuntimeFeatureFlagEvaluator</c>) owns overrides, env vars, sources, and
/// the authority bus.
/// </summary>
public static class FlagRuleEngine
{
    /// <summary>
    /// Validates catalog invariants at registration time — the ONLY place /ff
    /// throws: parent chains must be acyclic and fully registered, every rule
    /// must target a registered flag, and rollout permilles must be in range.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown on any invariant violation (FF-002 family).</exception>
    public static void ValidateCatalog(FlagCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        foreach (var (key, definition) in catalog.Definitions)
        {
            if (definition.Parent is { } parent)
            {
                if (parent == key)
                {
                    throw new ArgumentException(
                        $"Flag '{key}' cannot be its own parent.", nameof(catalog));
                }

                if (!catalog.TryGetDefinition(parent, out _))
                {
                    throw new ArgumentException(
                        $"Flag '{key}' declares unregistered parent '{parent}'.", nameof(catalog));
                }
            }
        }

        // Cycle check: walk each parent chain with a visited set.
        foreach (var key in catalog.Definitions.Keys)
        {
            var visited = new HashSet<FeatureFlagKey>();
            var cursor = key;
            while (catalog.TryGetDefinition(cursor, out var definition)
                && definition.Parent is { } parent)
            {
                if (!visited.Add(cursor))
                {
                    throw new ArgumentException(
                        $"Flag parent chain cycles at '{cursor}'.", nameof(catalog));
                }

                cursor = parent;
            }
        }

        foreach (var (key, rules) in catalog.RulesForEach())
        {
            if (!catalog.TryGetDefinition(key, out _))
            {
                throw new ArgumentException(
                    $"Targeting rules reference unregistered flag '{key}'.", nameof(catalog));
            }

            foreach (var rule in rules)
            {
                if (rule.RolloutPermille is { } permille && permille.Value > StickyBucketHash.BucketCount.Value)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(catalog), permille.Value, "RolloutPermille must be within 0..10000.");
                }
            }
        }
    }

    /// <summary>
    /// Evaluates the targeting-rule step for <paramref name="definition"/>:
    /// the first matching enabled rule (ascending priority) decides using its
    /// <see cref="FlagTargetingRule.TargetValue"/> (defaulting to
    /// <see cref="PlainBool.True"/> when unset, allowing explicit negative rules
    /// to override a <c>SafeDefault = true</c> flag); when no rule matches,
    /// the result is the definition's safe default.
    /// Ancestor ceilings, overrides, env vars, and source snapshots are the
    /// shell's job and run before/around this call.
    /// </summary>
    public static FlagEvaluationResult EvaluateRules(
        FeatureFlagDefinition definition,
        IReadOnlyList<FlagTargetingRule> rules,
        FlagEvaluationContext context)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(context);

        var match = rules.FirstOrDefault(rule => FlagRuleMatch.Matches(rule, context).Value);
        return match is not null
            ? new FlagEvaluationResult(match.TargetValue ?? PlainBool.True, FlagDecisionOrigin.TargetingRule, match.RuleId)
            : new FlagEvaluationResult(definition.SafeDefault, FlagDecisionOrigin.SafeDefault);
    }
}
