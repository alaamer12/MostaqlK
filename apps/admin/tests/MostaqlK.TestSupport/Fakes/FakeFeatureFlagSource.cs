using System.Security.Cryptography;
using System.Text;
using MostaqlK.Core;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Fakes;

/// <summary>
/// Contract-verified in-memory <see cref="IFeatureFlagSource"/>: mirrors the
/// <c>SqliteFeatureFlagRepository</c> evaluation contract — scoped overrides win,
/// <c>off</c>/<c>retired</c> statuses force false, ancestor ceilings cascade, rules
/// evaluate through <see cref="FlagRuleEngine"/>, expired overrides are ignored —
/// so contract tests can run identical assertions against both implementations.
/// Never throws for expected failures; returns <see cref="Result{T}"/> errors.
/// </summary>
public sealed class FakeFeatureFlagSource : IFeatureFlagSource
{
    /// <summary>Freshness window advertised on snapshots, mirroring the SQLite authority.</summary>
    public const int SnapshotTtlSeconds = 300;

    private readonly Dictionary<FeatureFlagKey, FeatureFlagDefinition> _definitions = new();
    private readonly Dictionary<FeatureFlagKey, List<FlagTargetingRule>> _rules = new();
    private readonly List<FakeOverride> _overrides = [];
    private readonly TimeProvider _clock;
    private bool _failSnapshots;

    public FakeFeatureFlagSource(TimeProvider? clock = null) => _clock = clock ?? TimeProvider.System;

    /// <summary>One scoped override row (typed axes; null = wildcard).</summary>
    public sealed record FakeOverride(
        FeatureFlagKey FlagKey,
        FeatureSurface? Surface,
        ReleaseChannel? Channel,
        EnvironmentMode? Environment,
        SourceId? SourceId,
        bool Enabled,
        DateTimeOffset? ExpiresAtUtc = null);

    public void AddDefinition(FeatureFlagDefinition definition) => _definitions[definition.Key] = definition;

    public void AddRule(FlagTargetingRule rule)
    {
        if (!_rules.TryGetValue(rule.FlagKey, out List<FlagTargetingRule>? list))
        {
            list = [];
            _rules[rule.FlagKey] = list;
        }

        list.Add(rule);
    }

    public void AddOverride(FakeOverride over) => _overrides.Add(over);

    /// <summary>Simulates an authority outage: every snapshot call returns an error result.</summary>
    public void FailSnapshots() => _failSnapshots = true;

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "test double scripts an authority-offline error; callers under test own the failure path")]
    public ValueTask<Result<FlagSnapshot>> GetSnapshotAsync(
        FlagEvaluationContext context,
        CancellationToken cancellationToken = default)
    {
        if (_failSnapshots)
        {
            return ValueTask.FromResult(Result<FlagSnapshot>.Err(
                FeatureFlagErrors.RemoteFetchFailed(PlainString.From("fake authority offline"))));
        }

        var now = _clock.GetUtcNow();
        var active = _overrides
            .Where(o => !IsExpired(o, now) && OverrideMatches(o, context))
            .GroupBy(o => o.FlagKey)
            .ToDictionary(g => g.Key, g => g.First());
        var memo = new Dictionary<FeatureFlagKey, PlainBool>();
        var flags = new Dictionary<FeatureFlagKey, PlainBool>();
        foreach (FeatureFlagKey key in _definitions.Keys)
        {
            flags[key] = EvaluateEffective(key, active, context, memo, depth: 0);
        }

        var snapshot = new FlagSnapshot(
            flags,
            PlainString.From($"\"{ComputeEtag(flags, active)}\""),
            UtcTimestamp.Now(_clock),
            PositiveInt.From(PlainInt.From(SnapshotTtlSeconds)));
        return ValueTask.FromResult(Result<FlagSnapshot>.Ok(snapshot));
    }

    private PlainBool EvaluateEffective(
        FeatureFlagKey key,
        IReadOnlyDictionary<FeatureFlagKey, FakeOverride> overrides,
        FlagEvaluationContext context,
        Dictionary<FeatureFlagKey, PlainBool> memo,
        int depth)
    {
        if (memo.TryGetValue(key, out PlainBool cached))
        {
            return cached;
        }

        if (depth > _definitions.Count || !_definitions.TryGetValue(key, out FeatureFlagDefinition? definition))
        {
            return PlainBool.False;
        }

        // Ancestor ceiling: a disabled/missing parent forces the child off.
        if (definition.Parent is { } parent
            && !EvaluateEffective(LegacyAliases.CanonicalFor(parent), overrides, context, memo, depth + 1).Value)
        {
            memo[key] = PlainBool.False;
            return PlainBool.False;
        }

        PlainBool value;
        if (overrides.TryGetValue(key, out FakeOverride? over))
        {
            value = PlainBool.From(over.Enabled);
        }
        else if (definition.Status is FlagStatus.Off or FlagStatus.Retired)
        {
            value = PlainBool.False;
        }
        else
        {
            var rules = _rules.TryGetValue(key, out List<FlagTargetingRule>? list) ? list : [];
            value = FlagRuleEngine.EvaluateRules(definition, rules, context).Value;
        }

        memo[key] = value;
        return value;
    }

    private static bool OverrideMatches(FakeOverride over, FlagEvaluationContext context) =>
        (over.Surface is null || over.Surface == context.Surface)
        && (over.Channel is null || over.Channel == context.Channel)
        && (over.Environment is null || over.Environment == context.Environment)
        && (over.SourceId is null || (context.Source is { } s && over.SourceId == s));

    private static bool IsExpired(FakeOverride over, DateTimeOffset now) =>
        over.ExpiresAtUtc is { } expires && expires <= now;

    private static string ComputeEtag(
        IReadOnlyDictionary<FeatureFlagKey, PlainBool> flags,
        IReadOnlyDictionary<FeatureFlagKey, FakeOverride> overrides)
    {
        var builder = new StringBuilder();
        foreach (var pair in flags.OrderBy(p => p.Key.ToString(), StringComparer.Ordinal))
        {
            builder.Append(pair.Key).Append('=').Append(pair.Value.Value).Append(';');
        }

        foreach (var over in overrides.Values.OrderBy(o => o.FlagKey.ToString(), StringComparer.Ordinal))
        {
            builder.Append(over.FlagKey).Append(':').Append(over.Enabled).Append(';');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}
