using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Immutable compiled catalog: every <see cref="FeatureFlagDefinition"/> plus the
/// <see cref="FlagTargetingRule"/>s that apply to them. Tier/app catalogs
/// (<c>MostaqlKFlags</c>, <c>MobileFlags</c>, ...) build one of these; the engine
/// validates it once at registration so evaluation itself is allocation-light
/// and throw-free.
/// </summary>
public sealed class FlagCatalog
{
    private readonly IReadOnlyDictionary<FeatureFlagKey, FeatureFlagDefinition> _definitions;
    private readonly IReadOnlyDictionary<FeatureFlagKey, IReadOnlyList<FlagTargetingRule>> _rules;

    private FlagCatalog(
        IReadOnlyDictionary<FeatureFlagKey, FeatureFlagDefinition> definitions,
        IReadOnlyDictionary<FeatureFlagKey, IReadOnlyList<FlagTargetingRule>> rules)
    {
        _definitions = definitions;
        _rules = rules;
    }

    /// <summary>All registered definitions.</summary>
    public IReadOnlyDictionary<FeatureFlagKey, FeatureFlagDefinition> Definitions => _definitions;

    /// <summary>Creates a catalog, grouping rules by flag and ordering each group by priority.</summary>
    public static FlagCatalog Create(
        IEnumerable<FeatureFlagDefinition> definitions,
        IEnumerable<FlagTargetingRule>? rules = null)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        var defMap = new Dictionary<FeatureFlagKey, FeatureFlagDefinition>();
        foreach (var definition in definitions)
        {
            if (definition.Key == default || !defMap.TryAdd(definition.Key, definition))
            {
                throw new ArgumentException(
                    $"Duplicate or invalid flag key '{definition.Key}'.", nameof(definitions));
            }
        }

        var ruleMap = new Dictionary<FeatureFlagKey, List<FlagTargetingRule>>();
        var seenRuleIds = new HashSet<FlagRuleId>();
        var seenPriorities = new HashSet<(FeatureFlagKey, NonNegativeInt)>();
        foreach (var rule in rules ?? [])
        {
            if (!seenRuleIds.Add(rule.RuleId))
            {
                throw new ArgumentException($"Duplicate FlagRuleId '{rule.RuleId}'.", nameof(rules));
            }

            if (!seenPriorities.Add((rule.FlagKey, rule.Priority)))
            {
                throw new ArgumentException(
                    $"Duplicate targeting priority {rule.Priority} for flag '{rule.FlagKey}'.", nameof(rules));
            }

            if (!ruleMap.TryGetValue(rule.FlagKey, out var list))
            {
                list = [];
                ruleMap[rule.FlagKey] = list;
            }

            list.Add(rule);
        }

        var frozenRules = ruleMap.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<FlagTargetingRule>)pair.Value
                .OrderBy(static r => r.Priority)
                .ToArray());

        return new FlagCatalog(defMap, frozenRules);
    }

    /// <summary>Returns the definition for <paramref name="key"/>, or <see langword="false"/>.</summary>
    public bool TryGetDefinition(FeatureFlagKey key, out FeatureFlagDefinition definition) =>
        _definitions.TryGetValue(key, out definition!);

    /// <summary>Returns the ordered targeting rules for <paramref name="key"/> (empty when none).</summary>
    public IReadOnlyList<FlagTargetingRule> RulesFor(FeatureFlagKey key) =>
        _rules.TryGetValue(key, out var rules) ? rules : [];

    /// <summary>Enumerates every (flag key, ordered rules) pair that has rules.</summary>
    public IEnumerable<KeyValuePair<FeatureFlagKey, IReadOnlyList<FlagTargetingRule>>> RulesForEach() =>
        _rules;

    /// <summary>Merges another catalog's definitions and rules (later catalogs win on key collision is NOT allowed — throws).</summary>
    public FlagCatalog Merge(FlagCatalog other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Create(_definitions.Values.Concat(other._definitions.Values),
            _rules.Values.SelectMany(static r => r).Concat(other._rules.Values.SelectMany(static r => r)));
    }
}
