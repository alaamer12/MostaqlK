using System.Collections.Immutable;
using MostaqlK.Core;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Runtime.Features.Flags;

/// <summary>
/// Imperative shell of /ff: composes the pure <see cref="FlagRuleEngine"/> with
/// live inputs — <see cref="IAuthorityBus"/> overrides (lock-free
/// <see cref="ImmutableDictionary{TKey,TValue}"/> swap), environment variables,
/// an <see cref="IFeatureFlagSource"/> snapshot, and the
/// <see cref="LegacyAliases"/> dual-read bridge. Implements
/// <see cref="IFeatureFlagEvaluator"/> so every existing call site keeps working.
/// </summary>
public sealed class RuntimeFeatureFlagEvaluator : IFeatureFlagEvaluator, IDisposable
{
    private readonly FeatureSurface _surface;
    private readonly FlagCatalog _catalog;
    private readonly Func<FlagEvaluationContext> _contextFactory;
    private readonly IFeatureFlagSource? _source;
    private readonly Func<NonEmptyString, PlainString?> _readEnv;
    private readonly IDisposable? _busSubscription;

    private FlagSnapshot? _snapshot;
    private ImmutableDictionary<FeatureFlagKey, PlainBool> _overrides =
        ImmutableDictionary<FeatureFlagKey, PlainBool>.Empty;
    private int _disposed;

    /// <summary>
    /// Initializes the evaluator. <paramref name="catalog"/> must already be
    /// validated via <see cref="FlagRuleEngine.ValidateCatalog"/> (done by the
    /// catalog factories). <paramref name="contextFactory"/> is invoked per
    /// evaluation so channel/environment/subject reflect live state; when
    /// <see langword="null"/>, an ambient context is captured per call.
    /// </summary>
    public RuntimeFeatureFlagEvaluator(
        FeatureSurface surface,
        FlagCatalog catalog,
        Func<FlagEvaluationContext>? contextFactory = null,
        IAuthorityBus? authorityBus = null,
        IFeatureFlagSource? source = null,
        ISettingsRepository? settings = null,
        IReadOnlyDictionary<FeatureFlagKey, PlainBool>? runtimeOverrides = null,
        Func<NonEmptyString, PlainString?>? readEnv = null,
        TimeProvider? clock = null)
    {
        _surface = surface;
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        FlagRuleEngine.ValidateCatalog(catalog);
        _contextFactory = contextFactory ?? (() => AmbientContext(surface));
        _source = source ?? (settings is null ? null : new SettingsFeatureFlagSource(settings, catalog, clock));
        _readEnv = readEnv ?? (static name => PlainString.From(ProcessEnvironment.Get(name.Value)));

        if (runtimeOverrides is not null)
        {
            _overrides = runtimeOverrides
                .Select(pair => KeyValuePair.Create(LegacyAliases.CanonicalFor(pair.Key), pair.Value))
                .ToImmutableDictionary();
        }

        if (authorityBus is not null)
        {
            _busSubscription = Subscribe(authorityBus);
        }
    }

    /// <inheritdoc />
    public FeatureSurface Surface => _surface;

    /// <summary>The catalog this evaluator resolves keys against.</summary>
    public FlagCatalog Catalog => _catalog;

    /// <summary>Last error reported by <see cref="IFeatureFlagSource"/>, when any.</summary>
    public DomainError? LastSourceError { get; private set; }

    /// <summary>Builds the ambient evaluation context for <paramref name="surface"/>.</summary>
    public static FlagEvaluationContext AmbientContext(FeatureSurface surface)
    {
        var channel = ChannelIdentity.IsCanary ? ReleaseChannel.Canary : ReleaseChannel.Stable;
        return new FlagEvaluationContext(
            surface,
            channel,
            EnvironmentContext.Mode);
    }

    /// <summary>
    /// Pulls a fresh snapshot from the configured <see cref="IFeatureFlagSource"/>.
    /// On failure the previous snapshot is retained (stale-while-revalidate) and
    /// <see cref="LastSourceError"/> records the FF-004/FF-005 cause.
    /// </summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_source is null)
        {
            return;
        }

        var context = _contextFactory();
        var result = await _source.GetSnapshotAsync(context, cancellationToken).ConfigureAwait(false);
        result.Switch(
            snapshot =>
            {
                _snapshot = snapshot;
                LastSourceError = null;
            },
            error => LastSourceError = error);
    }

    /// <summary>Full provenance-bearing evaluation for diagnostics and tests.</summary>
    public FlagEvaluationResult Evaluate(FeatureFlagKey flagKey)
    {
        if (flagKey == default)
        {
            throw new ArgumentException("FeatureFlagKey must be initialized.", nameof(flagKey));
        }

        var canonical = LegacyAliases.CanonicalFor(flagKey);
        if (!_catalog.TryGetDefinition(canonical, out var definition))
        {
            return new FlagEvaluationResult(PlainBool.False, FlagDecisionOrigin.Unregistered);
        }

        var context = _contextFactory();

        // 1. Ancestor ceiling — a child is effective only while every ancestor is on.
        if (HasDisabledAncestor(canonical, context))
        {
            return new FlagEvaluationResult(PlainBool.False, FlagDecisionOrigin.AncestorCeiling);
        }

        // 2. Live authority-bus override (kill switch / operator override).
        if (_overrides.TryGetValue(canonical, out var overridden))
        {
            return new FlagEvaluationResult(overridden, FlagDecisionOrigin.Override);
        }

        // 3. Environment: source-scoped > global > legacy alias.
        if (TryReadEnvironment(canonical, context, out var envValue))
        {
            return new FlagEvaluationResult(envValue, FlagDecisionOrigin.Environment);
        }

        // 4. Source snapshot (remote API / settings / cache). Synchronous
        //    sources (settings) are read through live on every evaluation so
        //    operator changes take effect without an explicit refresh; async
        //    sources serve the last refreshed snapshot.
        if (TryGetSourceSnapshot(context) is { } sourceSnapshot
            && sourceSnapshot.Flags.TryGetValue(canonical, out var sourceValue))
        {
            return new FlagEvaluationResult(sourceValue, FlagDecisionOrigin.Source);
        }

        // 5+6. Targeting rules, then safe default.
        return FlagRuleEngine.EvaluateRules(definition, _catalog.RulesFor(canonical), context);
    }

    /// <inheritdoc />
    public PlainBool IsEnabled(FeatureFlagKey flagKey) => Evaluate(flagKey).Value;

    private bool HasDisabledAncestor(FeatureFlagKey key, FlagEvaluationContext context)
    {
        var cursor = key;
        var guard = 0;
        while (_catalog.TryGetDefinition(cursor, out var definition)
            && definition.Parent is { } parent)
        {
            // Parents resolve through the same chain minus their own ancestors'
            // ceiling (they are evaluated recursively but acyclically — the
            // catalog validator already rejected cycles).
            if (++guard > _catalog.Definitions.Count)
            {
                return true; // defensive: unreachable after ValidateCatalog
            }

            cursor = LegacyAliases.CanonicalFor(parent);
            if (!_catalog.TryGetDefinition(cursor, out var parentDef))
            {
                return true; // missing parent fails closed
            }

            var parentResult = EvaluateSingle(cursor, parentDef, context, includeAncestors: false);
            if (!parentResult.Value.Value)
            {
                return true;
            }
        }

        return false;
    }

    private FlagEvaluationResult EvaluateSingle(
        FeatureFlagKey key,
        FeatureFlagDefinition definition,
        FlagEvaluationContext context,
        bool includeAncestors)
    {
        if (includeAncestors && HasDisabledAncestor(key, context))
        {
            return new FlagEvaluationResult(PlainBool.False, FlagDecisionOrigin.AncestorCeiling);
        }

        if (_overrides.TryGetValue(key, out var overridden))
        {
            return new FlagEvaluationResult(overridden, FlagDecisionOrigin.Override);
        }

        if (TryReadEnvironment(key, context, out var envValue))
        {
            return new FlagEvaluationResult(envValue, FlagDecisionOrigin.Environment);
        }

        if (TryGetSourceSnapshot(context) is { } parentSnapshot
            && parentSnapshot.Flags.TryGetValue(key, out var parentValue))
        {
            return new FlagEvaluationResult(parentValue, FlagDecisionOrigin.Source);
        }

        return FlagRuleEngine.EvaluateRules(definition, _catalog.RulesFor(key), context);
    }

    /// <summary>
    /// Returns the snapshot to consult for step 4: the refreshed
    /// <see cref="_snapshot"/> when present, otherwise a live pull from sources
    /// whose <see cref="ValueTask{TResult}"/> completes synchronously (the
    /// settings adapter). Incomplete async sources yield null — they must be
    /// driven by <see cref="RefreshAsync"/>.
    /// </summary>
    private FlagSnapshot? TryGetSourceSnapshot(FlagEvaluationContext context)
    {
        if (_snapshot is not null || _source is null)
        {
            return _snapshot;
        }

        var pending = _source.GetSnapshotAsync(context);
        if (!pending.IsCompletedSuccessfully)
        {
            return null;
        }

#pragma warning disable VSTHRD002 // Guarded by IsCompletedSuccessfully: only synchronous sources reach .Result; async sources return null above.
        var result = pending.Result;
#pragma warning restore VSTHRD002
        if (result.IsOk.Value)
        {
            return result.Value;
        }

        LastSourceError = result.Error;
        return null;
    }

    private bool TryReadEnvironment(
        FeatureFlagKey canonical,
        FlagEvaluationContext context,
        out PlainBool value)
    {
        // Source-scoped env wins over the global key: MOSTAQLK_FF_<SOURCE>_<KEY>.
        if (context.Source is { } source)
        {
            var scopedName = NonEmptyString.From(PlainString.From(
                EnvironmentVariableNames.FeatureFlagPrefix
                + source.AsPlain().Value.ToUpperInvariant()
                + "_"
                + canonical.ToString().ToUpperInvariant().Replace('.', '_').Replace('-', '_')));
            if (FlagBooleanParser.TryParse(_readEnv(scopedName), out value))
            {
                return true;
            }
        }

        var globalName = FeatureFlagKeyMapping.ToEnvironmentVariableName(canonical);
        if (FlagBooleanParser.TryParse(_readEnv(globalName), out value))
        {
            return true;
        }

        // LegacyAlias dual-read: the retired lite key's env var still resolves.
        if (LegacyAliases.LegacyKeyFor(canonical) is { } legacy)
        {
            var legacyName = FeatureFlagKeyMapping.ToEnvironmentVariableName(legacy);
            if (FlagBooleanParser.TryParse(_readEnv(legacyName), out value))
            {
                return true;
            }
        }

        value = PlainBool.False;
        return false;
    }

    private IDisposable Subscribe(IAuthorityBus bus)
    {
        var overridden = bus.Subscribe<FeatureFlagOverridden>(envelope =>
        {
            var flag = LegacyAliases.CanonicalFor(envelope.Signal.Flag);
            ImmutableInterlocked.Update(
                ref _overrides,
                static (map, pair) => map.SetItem(pair.Flag, pair.Value),
                (Flag: flag, Value: envelope.Signal.IsEnabled));
        });
        var cleared = bus.Subscribe<FeatureFlagOverrideCleared>(envelope =>
        {
            var flag = LegacyAliases.CanonicalFor(envelope.Signal.Flag);
            ImmutableInterlocked.Update(
                ref _overrides,
                static (map, key) => map.Remove(key),
                flag);
        });
        return new CompositeDisposable(overridden, cleared);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _busSubscription?.Dispose();
        }
    }

    private sealed class CompositeDisposable(params IDisposable[] disposables) : IDisposable
    {
        public void Dispose()
        {
            foreach (var disposable in disposables)
            {
                disposable.Dispose();
            }
        }
    }
}
