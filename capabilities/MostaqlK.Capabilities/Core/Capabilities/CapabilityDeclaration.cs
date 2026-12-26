using MostaqlK.Core.Languages;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Declarative capability entry describing what a source exposes (or lacks), optional schema
/// mapping, admin page route, and user-facing explanation/workaround when gated or unsupported.
/// </summary>
public sealed record CapabilityDeclaration
{
    /// <summary>
    /// Initializes a catalog-backed <see cref="CapabilityDeclaration"/> resolving localized labels
    /// from <paramref name="labelKey"/> (defaults to <c>cap.{id}</c>).
    /// </summary>
    public CapabilityDeclaration(
        CapabilityId id,
        CapabilityGranularity granularity,
        CapabilityAvailability availability,
        LabelKey? labelKey = null,
        SchemaColumnRef? columnRef = null,
        AdminPageKey? pageKey = null,
        NonEmptyString? reason = null,
        NonEmptyString? workaround = null,
        IReadOnlyList<CapabilityArtifactBinding>? artifactBindings = null)
    {
        if (id == default)
        {
            throw new ArgumentException("CapabilityId must be initialized.", nameof(id));
        }

        Id = id;
        Granularity = granularity;
        Availability = availability;
        LabelKey = labelKey ?? Types.Brands.LabelKey.From(PlainString.From($"cap.{id}"));
        ColumnRef = columnRef;
        PageKey = pageKey;
        Reason = reason;
        Workaround = workaround;
        ArtifactBindings = DeriveBindings(columnRef, pageKey, artifactBindings);
    }

    /// <summary>
    /// Initializes a custom <see cref="CapabilityDeclaration"/> with explicit bilingual override labels
    /// (for custom or third-party sources without built-in dictionary entries).
    /// </summary>
    public CapabilityDeclaration(
        CapabilityId id,
        NonEmptyString labelEn,
        NonEmptyString labelAr,
        CapabilityGranularity granularity,
        CapabilityAvailability availability,
        SchemaColumnRef? columnRef = null,
        AdminPageKey? pageKey = null,
        NonEmptyString? reason = null,
        NonEmptyString? workaround = null,
        IReadOnlyList<CapabilityArtifactBinding>? artifactBindings = null)
    {
        if (id == default)
        {
            throw new ArgumentException("CapabilityId must be initialized.", nameof(id));
        }

        Id = id;
        LabelEnOverride = labelEn;
        LabelArOverride = labelAr;
        Granularity = granularity;
        Availability = availability;
        ColumnRef = columnRef;
        PageKey = pageKey;
        Reason = reason;
        Workaround = workaround;
        ArtifactBindings = DeriveBindings(columnRef, pageKey, artifactBindings);
    }

    /// <summary>
    /// Composes explicit bindings with the coordinates already declared on this entry:
    /// a <see cref="SchemaColumnRef"/> implies a <see cref="CapabilityArtifactKind.SchemaColumn"/>
    /// binding and an <see cref="AdminPageKey"/> implies a
    /// <see cref="CapabilityArtifactKind.DashboardWidget"/> binding, so consumers never
    /// re-derive them by hand.
    /// </summary>
    private static IReadOnlyList<CapabilityArtifactBinding> DeriveBindings(
        SchemaColumnRef? columnRef,
        AdminPageKey? pageKey,
        IReadOnlyList<CapabilityArtifactBinding>? explicitBindings)
    {
        var bindings = explicitBindings is null ? new List<CapabilityArtifactBinding>() : new List<CapabilityArtifactBinding>(explicitBindings);
        if (columnRef is { } column)
        {
            bindings.Add(new CapabilityArtifactBinding(
                CapabilityArtifactKind.SchemaColumn,
                NonEmptyString.From(PlainString.From($"{column.Table}.{column.Column}"))));
        }

        if (pageKey is { } page)
        {
            bindings.Add(new CapabilityArtifactBinding(
                CapabilityArtifactKind.DashboardWidget,
                NonEmptyString.From(PlainString.From($"admin.{page}"))));
        }

        return bindings.Distinct().ToList();
    }

    /// <summary>Canonical capability identifier.</summary>
    public CapabilityId Id { get; init; }

    /// <summary>Hierarchy level (<see cref="CapabilityGranularity"/>).</summary>
    public CapabilityGranularity Granularity { get; init; }

    /// <summary>Availability status on the declaring source.</summary>
    public CapabilityAvailability Availability { get; init; }

    /// <summary>Optional dictionary <see cref="Types.Brands.LabelKey"/> for multi-language labels.</summary>
    public LabelKey? LabelKey { get; init; }

    /// <summary>Optional explicit English override when <see cref="LabelKey"/> is omitted.</summary>
    public NonEmptyString? LabelEnOverride { get; init; }

    /// <summary>Optional explicit Arabic override when <see cref="LabelKey"/> is omitted.</summary>
    public NonEmptyString? LabelArOverride { get; init; }

    /// <summary>Optional typed SQLite <see cref="SchemaColumnRef"/>.</summary>
    public SchemaColumnRef? ColumnRef { get; init; }

    /// <summary>Optional typed Admin dashboard <see cref="AdminPageKey"/>.</summary>
    public AdminPageKey? PageKey { get; init; }

    /// <summary>Optional explanation when restricted or unsupported.</summary>
    public NonEmptyString? Reason { get; init; }

    /// <summary>Optional alternative guidance when restricted or unsupported.</summary>
    public NonEmptyString? Workaround { get; init; }

    /// <summary>
    /// Zero-or-more concrete artifact coordinates (endpoints, widgets, facets, schema fields)
    /// this declaration binds to. Pure metadata; consumers resolve coordinates in their own tier.
    /// </summary>
    public IReadOnlyList<CapabilityArtifactBinding> ArtifactBindings { get; init; } = [];

    /// <summary>
    /// Resolves a localized display label for <paramref name="language"/> via <see cref="LabelKey"/>
    /// when declared, falling back along <see cref="LanguageDictionaryService.ResolveFallbackChain"/>
    /// to explicit bilingual overrides.
    /// </summary>
    public NonEmptyString ResolveLabel(LanguageTag language, LanguageDictionaryService? dictionary = null)
    {
        LanguageDictionaryService service = dictionary ?? LanguageDictionaryService.Default;
        if (LabelKey is { } key)
        {
            return NonEmptyString.From(service.ResolveLabel(key, language));
        }

        foreach (LanguageTag tag in service.ResolveFallbackChain(language))
        {
            if (tag == LanguageTag.Arabic && LabelArOverride is { } ar)
            {
                return ar;
            }

            if (tag == LanguageTag.English && LabelEnOverride is { } en)
            {
                return en;
            }
        }

        return LabelEnOverride
            ?? LabelArOverride
            ?? NonEmptyString.From(PlainString.From(Id.ToString()));
    }
}
