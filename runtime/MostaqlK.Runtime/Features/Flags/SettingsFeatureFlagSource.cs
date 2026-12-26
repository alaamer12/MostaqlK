using MostaqlK.Core;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Runtime.Features.Flags;

/// <summary>
/// <see cref="IFeatureFlagSource"/> adapter over <see cref="ISettingsRepository"/>:
/// reads the global <c>ff_*</c> keys written by the settings surface and emits a
/// snapshot containing only explicitly-set values. Step 4 of the evaluation
/// chain — a stored value here outranks targeting rules but never env vars or
/// live overrides.
/// </summary>
public sealed class SettingsFeatureFlagSource : IFeatureFlagSource
{
    private readonly ISettingsRepository _settings;
    private readonly FlagCatalog _catalog;
    private readonly TimeProvider _clock;
    private readonly bool _overridesAllowed;

    /// <summary>Initializes the source over <paramref name="settings"/> for <paramref name="catalog"/> keys.</summary>
    public SettingsFeatureFlagSource(
        ISettingsRepository settings,
        FlagCatalog catalog,
        TimeProvider? clock = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _clock = clock ?? TimeProvider.System;
        // Boot-time capability sample: settings ff_* keys are an end-user override
        // surface, honored only where CanOverrideFeatureFlags is true (dev/test).
        // Hosts establish EnvironmentContext once at boot before constructing
        // evaluators, so this snapshot cannot drift mid-process.
        _overridesAllowed = EnvironmentContext.Capabilities.CanOverrideFeatureFlags;
    }

    /// <inheritdoc />
    public ValueTask<Result<FlagSnapshot>> GetSnapshotAsync(
        FlagEvaluationContext context,
        CancellationToken cancellationToken = default)
    {
        if (!_overridesAllowed)
        {
            // Staging/production: a client-side settings override is never honored —
            // flags resolve from compiled defaults, deploy env vars, and host-level
            // authority (the admin flag store) only.
            var denied = new FlagSnapshot(
                new Dictionary<FeatureFlagKey, PlainBool>(),
                ETag: null,
                UtcTimestamp.Now(_clock));
            return ValueTask.FromResult(Result<FlagSnapshot>.Ok(denied));
        }

        var flags = new Dictionary<FeatureFlagKey, PlainBool>();
        foreach (var key in _catalog.Definitions.Keys)
        {
            var canonical = LegacyAliases.CanonicalFor(key);
            var settingKey = FeatureFlagKeyMapping.ToSettingsKey(canonical);
            try
            {
                if (_settings.ContainsGlobal(settingKey).Value)
                {
                    flags[canonical] = PlainBool.From(_settings.GetGlobal(settingKey, false));
                }
            }
            catch (Exception ex)
            {
                // Failing settings storage must never break evaluation; the key
                // simply contributes no value and the chain falls through.
                EngineCrashReporter.Report(PlainString.From("SettingsFeatureFlagSource.Global"), ex);
            }
        }

        // LegacyAlias dual-read: a value stored under the retired lite key's
        // settings name still resolves when the canonical key is unset.
        foreach (var (legacy, canonical) in LegacyAliases.All)
        {
            if (flags.ContainsKey(canonical))
            {
                continue;
            }

            var legacySetting = FeatureFlagKeyMapping.ToSettingsKey(legacy);
            try
            {
                if (_settings.ContainsGlobal(legacySetting).Value)
                {
                    flags[canonical] = PlainBool.From(_settings.GetGlobal(legacySetting, false));
                }
            }
            catch (Exception ex)
            {
                // Same fail-safe as above.
                EngineCrashReporter.Report(PlainString.From("SettingsFeatureFlagSource.Legacy"), ex);
            }
        }

        var snapshot = new FlagSnapshot(
            flags,
            ETag: null,
            UtcTimestamp.Now(_clock));
        return ValueTask.FromResult(Result<FlagSnapshot>.Ok(snapshot));
    }
}
