using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Aggregate capability coverage across a selected set of sources.
/// </summary>
public enum CapabilityCoverageMode
{
    /// <summary>Every selected source supports the requested capability.</summary>
    Full,

    /// <summary>Some selected sources support the capability while others do not.</summary>
    Partial,

    /// <summary>No selected source supports the capability (or it is gated off).</summary>
    Unavailable,
}

/// <summary>
/// A selected source that does not support a requested capability, paired with its reason and workaround.
/// </summary>
public sealed record UnsupportedCapabilitySource(
    ISourceDescriptor Source,
    NonEmptyString Reason,
    NonEmptyString? Workaround);

/// <summary>
/// Result of evaluating a <see cref="CapabilityId"/> against selected and registered sources.
/// </summary>
public sealed record CapabilityEvaluation(
    CapabilityId CapabilityId,
    CapabilityCoverageMode CoverageMode,
    IReadOnlyList<ISourceDescriptor> SupportedSources,
    IReadOnlyList<UnsupportedCapabilitySource> UnsupportedSources,
    IReadOnlyList<ISourceDescriptor> SuggestedSourcesToAdd);

/// <summary>
/// Per-source parity roll-up across the evaluated capability matrix.
/// </summary>
public sealed record ParitySourceSummary(
    SourceId SourceId,
    NonEmptyString DisplayNameLatin,
    NonEmptyString DisplayNameAr,
    NonNegativeInt HaveCount,
    NonNegativeInt HaveMoreCount,
    NonNegativeInt HaveNotCount,
    NonNegativeInt BaselineCoveragePercent);

/// <summary>
/// Single capability row in a cross-source parity comparison matrix.
/// </summary>
public sealed record ParityMatrixRow(
    CapabilityId Id,
    NonEmptyString LabelEn,
    NonEmptyString LabelAr,
    CapabilityGranularity Granularity,
    PlainBool IsBaseline,
    PlainBool IsExclusive,
    AdminPageKey? PageKey,
    IReadOnlyDictionary<SourceId, CapabilityAvailability> AvailabilityBySource,
    PlainBool IsFullParity,
    PlainBool HasGap,
    LabelKey? LabelKey = null);

/// <summary>
/// Complete cross-source capability parity report.
/// </summary>
public sealed record ParityReport(
    IReadOnlyList<ParitySourceSummary> Sources,
    IReadOnlyList<ParityMatrixRow> Rows);

/// <summary>
/// Evaluates capability coverage across selected sources, enforces optional <c>/ff</c> feature-flag
/// gating, and builds dynamic cross-source parity matrices.
/// </summary>
public static class CapabilityEvaluator
{
    private static readonly NonEmptyString DefaultUnsupportedReason =
        NonEmptyString.From(PlainString.From("Capability is not supported by this source."));

    /// <summary>
    /// Evaluates <paramref name="capabilityId"/> over <paramref name="selectedSources"/> and suggests
    /// unselected sources from <paramref name="allRegisteredSources"/> when coverage is incomplete.
    /// </summary>
    public static CapabilityEvaluation Evaluate(
        IReadOnlyList<ISourceDescriptor> selectedSources,
        CapabilityId capabilityId,
        IReadOnlyList<ISourceDescriptor> allRegisteredSources)
    {
        ArgumentNullException.ThrowIfNull(selectedSources);
        ArgumentNullException.ThrowIfNull(allRegisteredSources);

        var supported = new List<ISourceDescriptor>();
        var unsupported = new List<UnsupportedCapabilitySource>();
        var selectedIds = new HashSet<SourceId>();
        var anyPartial = false;

        foreach (ISourceDescriptor source in selectedSources)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (!selectedIds.Add(source.Id))
            {
                continue;
            }

            CapabilityResolution resolution = source.CapabilityManifest.Resolve(capabilityId);
            if (resolution.IsSupported.Value)
            {
                if (resolution.EffectiveAvailability == CapabilityAvailability.Partial)
                {
                    anyPartial = true;
                }

                supported.Add(source);
            }
            else
            {
                NonEmptyString reason = resolution.Declaration?.Reason ?? DefaultUnsupportedReason;
                unsupported.Add(new UnsupportedCapabilitySource(source, reason, resolution.Declaration?.Workaround));
            }
        }

        CapabilityCoverageMode coverageMode = supported.Count == 0
            ? CapabilityCoverageMode.Unavailable
            : unsupported.Count == 0 && !anyPartial
                ? CapabilityCoverageMode.Full
                : CapabilityCoverageMode.Partial;

        var suggested = new List<ISourceDescriptor>();
        if (coverageMode != CapabilityCoverageMode.Full)
        {
            var suggestedIds = new HashSet<SourceId>();
            foreach (ISourceDescriptor candidate in allRegisteredSources)
            {
                ArgumentNullException.ThrowIfNull(candidate);
                if (!selectedIds.Contains(candidate.Id)
                    && suggestedIds.Add(candidate.Id)
                    && candidate.CapabilityManifest.Resolve(capabilityId).IsSupported.Value)
                {
                    suggested.Add(candidate);
                }
            }
        }

        return new CapabilityEvaluation(
            capabilityId,
            coverageMode,
            supported.AsReadOnly(),
            unsupported.AsReadOnly(),
            suggested.AsReadOnly());
    }

    /// <summary>
    /// Evaluates <paramref name="capabilityId"/> with optional <c>/ff</c> feature-flag gating.
    /// When <paramref name="featureFlagKey"/> is specified and disabled on <paramref name="flagEvaluator"/>,
    /// returns <see cref="CapabilityCoverageMode.Unavailable"/> with empty source lists.
    /// Surface scoping lives in <paramref name="flagEvaluator"/> (it is constructed per-surface);
    /// <paramref name="surface"/> is retained for call-site clarity and validation only.
    /// </summary>
    public static CapabilityEvaluation EvaluateWithFlag(
        IReadOnlyList<ISourceDescriptor> selectedSources,
        CapabilityId capabilityId,
        IReadOnlyList<ISourceDescriptor> allRegisteredSources,
        IFeatureFlagEvaluator flagEvaluator,
        MostaqlK.Types.Brands.FeatureFlagKey? featureFlagKey,
        FeatureSurface surface)
    {
        ArgumentNullException.ThrowIfNull(selectedSources);
        ArgumentNullException.ThrowIfNull(allRegisteredSources);
        ArgumentNullException.ThrowIfNull(flagEvaluator);

        if (!Enum.IsDefined(surface))
        {
            throw new ArgumentOutOfRangeException(nameof(surface), surface, "Unknown feature surface.");
        }

        return EvaluateEffective(
            selectedSources,
            capabilityId,
            allRegisteredSources,
            flagEvaluator,
            featureFlagKey);
    }

    /// <summary>
    /// Full <c>/fc</c> evaluation: ancestor-walk resolution per source plus <c>/ff</c> composition.
    /// The gate flag is <paramref name="gateFlag"/> when supplied, else the registered
    /// <see cref="CapabilityFlagBindings"/> entry for <paramref name="capabilityId"/>. Flag OFF
    /// wins first and returns <see cref="CapabilityCoverageMode.Unavailable"/>. Gating applies
    /// only when <paramref name="flagEvaluator"/> is supplied — a <see langword="null"/> evaluator
    /// means a deliberate structural-only check.
    /// </summary>
    public static CapabilityEvaluation EvaluateEffective(
        IReadOnlyList<ISourceDescriptor> selectedSources,
        CapabilityId capabilityId,
        IReadOnlyList<ISourceDescriptor> allRegisteredSources,
        IFeatureFlagEvaluator? flagEvaluator = null,
        MostaqlK.Types.Brands.FeatureFlagKey? gateFlag = null)
    {
        ArgumentNullException.ThrowIfNull(selectedSources);
        ArgumentNullException.ThrowIfNull(allRegisteredSources);

        if (flagEvaluator is not null)
        {
            // Enforce top-down ancestor flag ceiling: any disabled gate flag on
            // the capability itself or an ancestor renders it Unavailable.
            for (CapabilityId? node = capabilityId; node is { } current; node = current.Parent)
            {
                MostaqlK.Types.Brands.FeatureFlagKey? flag = current == capabilityId
                    ? CapabilityFlagBindings.ResolveGateFlag(current, gateFlag)
                    : CapabilityFlagBindings.ResolveGateFlag(current, null);

                if (flag is { } key && key != default && !flagEvaluator.IsEnabled(key).Value)
                {
                    return new CapabilityEvaluation(
                        capabilityId,
                        CapabilityCoverageMode.Unavailable,
                        [],
                        [],
                        []);
                }
            }
        }

        return Evaluate(selectedSources, capabilityId, allRegisteredSources);
    }

    /// <summary>
    /// Builds a dynamic cross-source parity matrix covering all <see cref="CapabilityCatalog.BaselineDefinitions"/>
    /// plus any additional capabilities declared by <paramref name="scopeSources"/>.
    /// </summary>
    public static ParityReport BuildParityReport(IReadOnlyList<ISourceDescriptor> scopeSources) =>
        BuildParityReport(scopeSources, dictionary: null);

    /// <summary>
    /// Builds a dynamic cross-source parity matrix covering all <see cref="CapabilityCatalog.BaselineDefinitions"/>
    /// plus any additional capabilities declared by <paramref name="scopeSources"/>, resolving labels
    /// through <paramref name="dictionary"/> augmented with any source-contributed <see cref="ISourceDescriptor.LanguagePacks"/>.
    /// </summary>
    public static ParityReport BuildParityReport(
        IReadOnlyList<ISourceDescriptor> scopeSources,
        LanguageDictionaryService? dictionary)
    {
        ArgumentNullException.ThrowIfNull(scopeSources);

        var distinctSources = new List<ISourceDescriptor>();
        var seenSources = new HashSet<SourceId>();
        foreach (ISourceDescriptor source in scopeSources)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (seenSources.Add(source.Id))
            {
                distinctSources.Add(source);
            }
        }

        LanguageDictionaryService resolvedDictionary = dictionary ?? LanguageDictionaryService.Default;
        List<ILanguagePack> sourcePacks = distinctSources
            .SelectMany(static s => s.LanguagePacks)
            .ToList();
        if (sourcePacks.Count > 0)
        {
            resolvedDictionary = resolvedDictionary.WithPacks(sourcePacks);
        }

        var orderedIds = new List<CapabilityId>();
        var seenIds = new HashSet<CapabilityId>();
        var fallbackMetadata = new Dictionary<CapabilityId, CapabilityDeclaration>();

        orderedIds.AddRange(CapabilityCatalog.BaselineDefinitions
            .Select(baseline => baseline.Id)
            .Where(id => seenIds.Add(id)));

        foreach (ISourceDescriptor source in distinctSources)
        {
            foreach (CapabilityDeclaration declaration in source.CapabilityManifest.Declarations)
            {
                fallbackMetadata.TryAdd(declaration.Id, declaration);
                if (seenIds.Add(declaration.Id))
                {
                    orderedIds.Add(declaration.Id);
                }
            }
        }

        var rows = new List<ParityMatrixRow>(orderedIds.Count);
        foreach (CapabilityId id in orderedIds)
        {
            CapabilityDeclaration? baseline = CapabilityCatalog.FindBaseline(id);
            CapabilityDeclaration metadata = baseline ?? fallbackMetadata[id];

            var availabilityBySource = new Dictionary<SourceId, CapabilityAvailability>(distinctSources.Count);
            bool isExclusive = false;
            bool allSupported = distinctSources.Count > 0;
            bool anyUnsupported = false;

            foreach (ISourceDescriptor source in distinctSources)
            {
                // /fc ancestor walk: micro-capabilities inherit their nearest declared
                // ancestor (including a restrictive Unsupported ceiling) instead of
                // flat-missing as Unsupported.
                CapabilityAvailability availability = source.CapabilityManifest.Resolve(id).EffectiveAvailability;
                availabilityBySource[source.Id] = availability;

                if (availability == CapabilityAvailability.Exclusive)
                {
                    isExclusive = true;
                }

                if (!SourceCapabilityManifest.IsSupportedAvailability(availability).Value)
                {
                    allSupported = false;
                    anyUnsupported = true;
                }
            }

            rows.Add(new ParityMatrixRow(
                id,
                metadata.ResolveLabel(LanguageTag.English, resolvedDictionary),
                metadata.ResolveLabel(LanguageTag.Arabic, resolvedDictionary),
                metadata.Granularity,
                IsBaseline: PlainBool.From(baseline is not null),
                IsExclusive: PlainBool.From(isExclusive),
                PageKey: metadata.PageKey,
                availabilityBySource.AsReadOnly(),
                IsFullParity: PlainBool.From(allSupported),
                HasGap: PlainBool.From(anyUnsupported),
                metadata.LabelKey));
        }

        int baselineTotal = CapabilityCatalog.BaselineDefinitions.Count;
        var summaries = new List<ParitySourceSummary>(distinctSources.Count);
        foreach (ISourceDescriptor source in distinctSources)
        {
            int haveCount = 0;
            int haveMoreCount = 0;
            int haveNotCount = 0;
            int baselineSupported = 0;

            foreach (ParityMatrixRow row in rows)
            {
                CapabilityAvailability availability = row.AvailabilityBySource[source.Id];
                if (availability == CapabilityAvailability.Exclusive)
                {
                    haveMoreCount++;
                }
                else if (SourceCapabilityManifest.IsSupportedAvailability(availability).Value)
                {
                    haveCount++;
                }
                else
                {
                    haveNotCount++;
                }

                if (row.IsBaseline.Value && SourceCapabilityManifest.IsSupportedAvailability(availability).Value)
                {
                    baselineSupported++;
                }
            }

            int baselineCoveragePercent = baselineTotal == 0
                ? 0
                : (int)Math.Round(baselineSupported * 100.0 / baselineTotal, MidpointRounding.AwayFromZero);

            summaries.Add(new ParitySourceSummary(
                source.Id,
                source.DisplayNameLatin,
                source.DisplayNameAr,
                NonNegativeInt.From(PlainInt.From(haveCount)),
                NonNegativeInt.From(PlainInt.From(haveMoreCount)),
                NonNegativeInt.From(PlainInt.From(haveNotCount)),
                NonNegativeInt.From(PlainInt.From(baselineCoveragePercent))));
        }

        return new ParityReport(summaries.AsReadOnly(), rows.AsReadOnly());
    }
}
