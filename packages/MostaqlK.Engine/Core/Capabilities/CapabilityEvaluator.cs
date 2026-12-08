using MostaqlK.Core.Conventions;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Types.Brands;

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
    string Reason,
    string? Workaround);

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
    string DisplayNameLatin,
    string DisplayNameAr,
    int HaveCount,
    int HaveMoreCount,
    int HaveNotCount,
    int BaselineCoveragePercent);

/// <summary>
/// Single capability row in a cross-source parity comparison matrix.
/// </summary>
public sealed record ParityMatrixRow(
    CapabilityId Id,
    string LabelEn,
    string LabelAr,
    CapabilityGranularity Granularity,
    bool IsBaseline,
    bool IsExclusive,
    string? AdminRoute,
    IReadOnlyDictionary<SourceId, CapabilityAvailability> AvailabilityBySource,
    bool IsFullParity,
    bool HasGap,
    LabelKey? LabelKey = null,
    AdminPageKey? PageKey = null);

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
    private const string DefaultUnsupportedReason = "Capability is not supported by this source.";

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

        foreach (ISourceDescriptor source in selectedSources)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (!selectedIds.Add(source.Id))
            {
                continue;
            }

            if (source.CapabilityManifest.IsSupported(capabilityId))
            {
                supported.Add(source);
            }
            else
            {
                CapabilityDeclaration? declaration = source.CapabilityManifest.Find(capabilityId);
                string reason = Presence.NullIfBlank(declaration?.Reason) ?? DefaultUnsupportedReason;
                string? workaround = Presence.NullIfBlank(declaration?.Workaround);
                unsupported.Add(new UnsupportedCapabilitySource(source, reason, workaround));
            }
        }

        CapabilityCoverageMode coverageMode = supported.Count == 0
            ? CapabilityCoverageMode.Unavailable
            : unsupported.Count == 0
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
                    && candidate.CapabilityManifest.IsSupported(capabilityId))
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
    /// Evaluates <paramref name="capabilityId"/> with optional <c>lite</c>-tier feature-flag gating.
    /// When <paramref name="featureFlagKey"/> is non-blank and disabled on <paramref name="flagEvaluator"/>,
    /// returns <see cref="CapabilityCoverageMode.Unavailable"/> with empty source lists.
    /// </summary>
    public static CapabilityEvaluation EvaluateWithFlag(
        IReadOnlyList<ISourceDescriptor> selectedSources,
        CapabilityId capabilityId,
        IReadOnlyList<ISourceDescriptor> allRegisteredSources,
        IFeatureFlagEvaluator flagEvaluator,
        string? featureFlagKey,
        FeatureSurface surface)
    {
        ArgumentNullException.ThrowIfNull(selectedSources);
        ArgumentNullException.ThrowIfNull(allRegisteredSources);
        ArgumentNullException.ThrowIfNull(flagEvaluator);

        if (!Enum.IsDefined(surface))
        {
            throw new ArgumentOutOfRangeException(nameof(surface), surface, "Unknown feature surface.");
        }

        if (!Presence.IsBlank(featureFlagKey) && !flagEvaluator.IsEnabled(featureFlagKey))
        {
            return new CapabilityEvaluation(
                capabilityId,
                CapabilityCoverageMode.Unavailable,
                [],
                [],
                []);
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

        foreach (CapabilityDeclaration baseline in CapabilityCatalog.BaselineDefinitions)
        {
            if (seenIds.Add(baseline.Id))
            {
                orderedIds.Add(baseline.Id);
            }
        }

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
                CapabilityAvailability availability = source.CapabilityManifest.Find(id)?.Availability
                    ?? CapabilityAvailability.Unsupported;
                availabilityBySource[source.Id] = availability;

                if (availability == CapabilityAvailability.Exclusive)
                {
                    isExclusive = true;
                }

                if (!SourceCapabilityManifest.IsSupportedAvailability(availability))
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
                IsBaseline: baseline is not null,
                IsExclusive: isExclusive,
                metadata.AdminRoute,
                availabilityBySource.AsReadOnly(),
                IsFullParity: allSupported,
                HasGap: anyUnsupported,
                metadata.LabelKey,
                metadata.PageKey));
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
                else if (SourceCapabilityManifest.IsSupportedAvailability(availability))
                {
                    haveCount++;
                }
                else
                {
                    haveNotCount++;
                }

                if (row.IsBaseline && SourceCapabilityManifest.IsSupportedAvailability(availability))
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
                haveCount,
                haveMoreCount,
                haveNotCount,
                baselineCoveragePercent));
        }

        return new ParityReport(summaries.AsReadOnly(), rows.AsReadOnly());
    }
}
