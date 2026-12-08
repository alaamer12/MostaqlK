using MostaqlK.Core.Conventions;
using MostaqlK.Core.Languages;
using MostaqlK.Core.Types.Brands;
using MostaqlK.Core.Types.Shapes;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Declarative capability entry describing what a source exposes (or lacks), optional schema
/// mapping, admin route, and user-facing explanation/workaround when gated or unsupported.
/// </summary>
public sealed record CapabilityDeclaration
{
    /// <summary>
    /// Initializes a <see cref="CapabilityDeclaration"/> preserving explicit bilingual labels and
    /// optional raw schema/route strings alongside typed <see cref="ColumnRef"/>, <see cref="PageKey"/>,
    /// and <see cref="LabelKey"/> metadata.
    /// </summary>
    /// <param name="Id">Canonical capability identifier.</param>
    /// <param name="LabelEn">English display label.</param>
    /// <param name="LabelAr">Arabic display label.</param>
    /// <param name="Granularity">Hierarchy level (<see cref="CapabilityGranularity"/>).</param>
    /// <param name="Availability">Availability status on the declaring source.</param>
    /// <param name="SchemaTable">Optional SQLite schema table name associated with this capability.</param>
    /// <param name="SchemaColumn">Optional SQLite schema column name associated with this capability.</param>
    /// <param name="AdminRoute">Optional Admin web route associated with this capability.</param>
    /// <param name="Reason">Optional explanation when restricted or unsupported.</param>
    /// <param name="Workaround">Optional alternative guidance when restricted or unsupported.</param>
    /// <param name="LabelKey">Optional dictionary <see cref="Types.Brands.LabelKey"/>.</param>
    /// <param name="ColumnRef">Optional typed <see cref="SchemaColumnRef"/>.</param>
    /// <param name="PageKey">Optional typed <see cref="AdminPageKey"/>.</param>
    public CapabilityDeclaration(
        CapabilityId Id,
        string LabelEn,
        string LabelAr,
        CapabilityGranularity Granularity,
        CapabilityAvailability Availability,
        string? SchemaTable = null,
        string? SchemaColumn = null,
        string? AdminRoute = null,
        string? Reason = null,
        string? Workaround = null,
        LabelKey? LabelKey = null,
        SchemaColumnRef? ColumnRef = null,
        AdminPageKey? PageKey = null)
    {
        this.Id = Id;
        this.LabelEn = LabelEn;
        this.LabelAr = LabelAr;
        this.Granularity = Granularity;
        this.Availability = Availability;
        this.LabelKey = LabelKey;
        this.ColumnRef = ColumnRef ?? (SchemaColumnRef.TryCreate(SchemaTable, SchemaColumn, out SchemaColumnRef parsedColumn)
            ? parsedColumn
            : null);
        this.SchemaTable = this.ColumnRef?.Table ?? Presence.NullIfBlank(SchemaTable);
        this.SchemaColumn = this.ColumnRef?.Column ?? Presence.NullIfBlank(SchemaColumn);
        this.PageKey = PageKey ?? TryParseAdminPageKey(AdminRoute);
        this.AdminRoute = Presence.NullIfBlank(AdminRoute) ?? this.PageKey?.ToRoute();
        this.Reason = Presence.NullIfBlank(Reason);
        this.Workaround = Presence.NullIfBlank(Workaround);
    }

    /// <summary>
    /// Initializes a <see cref="CapabilityDeclaration"/> from typed domain brands, resolving
    /// <see cref="LabelEn"/> and <see cref="LabelAr"/> from <paramref name="dictionary"/>.
    /// </summary>
    public CapabilityDeclaration(
        CapabilityId id,
        CapabilityGranularity granularity,
        CapabilityAvailability availability,
        LabelKey? labelKey = null,
        SchemaColumnRef? columnRef = null,
        AdminPageKey? pageKey = null,
        string? reason = null,
        string? workaround = null,
        LanguageDictionaryService? dictionary = null)
        : this(
            Id: id,
            LabelEn: (dictionary ?? LanguageDictionaryService.Default).ResolveLabel(
                labelKey ?? Types.Brands.LabelKey.From($"cap.{id.Value}"),
                LanguageTag.English),
            LabelAr: (dictionary ?? LanguageDictionaryService.Default).ResolveLabel(
                labelKey ?? Types.Brands.LabelKey.From($"cap.{id.Value}"),
                LanguageTag.Arabic),
            Granularity: granularity,
            Availability: availability,
            SchemaTable: columnRef?.Table,
            SchemaColumn: columnRef?.Column,
            AdminRoute: pageKey?.ToRoute(),
            Reason: reason,
            Workaround: workaround,
            LabelKey: labelKey ?? Types.Brands.LabelKey.From($"cap.{id.Value}"),
            ColumnRef: columnRef,
            PageKey: pageKey)
    {
    }

    /// <summary>Canonical capability identifier.</summary>
    public CapabilityId Id { get; init; }

    /// <summary>English display label.</summary>
    public string LabelEn { get; init; }

    /// <summary>Arabic display label.</summary>
    public string LabelAr { get; init; }

    /// <summary>Hierarchy level (<see cref="CapabilityGranularity"/>).</summary>
    public CapabilityGranularity Granularity { get; init; }

    /// <summary>Availability status on the declaring source.</summary>
    public CapabilityAvailability Availability { get; init; }

    /// <summary>Optional SQLite schema table name associated with this capability.</summary>
    public string? SchemaTable { get; init; }

    /// <summary>Optional SQLite schema column name associated with this capability.</summary>
    public string? SchemaColumn { get; init; }

    /// <summary>Optional Admin web route associated with this capability.</summary>
    public string? AdminRoute { get; init; }

    /// <summary>Optional explanation when restricted or unsupported.</summary>
    public string? Reason { get; init; }

    /// <summary>Optional alternative guidance when restricted or unsupported.</summary>
    public string? Workaround { get; init; }

    /// <summary>Optional dictionary <see cref="Types.Brands.LabelKey"/> for multi-language labels.</summary>
    public LabelKey? LabelKey { get; init; }

    /// <summary>Optional typed SQLite <see cref="SchemaColumnRef"/>.</summary>
    public SchemaColumnRef? ColumnRef { get; init; }

    /// <summary>Optional typed Admin dashboard <see cref="AdminPageKey"/>.</summary>
    public AdminPageKey? PageKey { get; init; }

    /// <summary>
    /// Resolves a localized display label for <paramref name="language"/> via <see cref="LabelKey"/>
    /// when declared, falling back along <see cref="LanguageDictionaryService.ResolveFallbackChain"/>
    /// to <see cref="LabelAr"/> or <see cref="LabelEn"/>.
    /// </summary>
    public string ResolveLabel(LanguageTag language, LanguageDictionaryService? dictionary = null)
    {
        LanguageDictionaryService service = dictionary ?? LanguageDictionaryService.Default;
        if (LabelKey is { } key)
        {
            return service.ResolveLabel(key, language);
        }

        foreach (LanguageTag tag in service.ResolveFallbackChain(language))
        {
            if (tag == LanguageTag.Arabic)
            {
                return !Presence.IsBlank(LabelAr) ? LabelAr : LabelEn;
            }

            if (tag == LanguageTag.English)
            {
                return !Presence.IsBlank(LabelEn) ? LabelEn : LabelAr;
            }
        }

        return !Presence.IsBlank(LabelEn) ? LabelEn : LabelAr;
    }

    private static AdminPageKey? TryParseAdminPageKey(string? adminRoute)
    {
        if (Presence.IsBlank(adminRoute))
        {
            return null;
        }

        string trimmed = adminRoute.Trim();
        const string prefix = "/admin/";
        if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return AdminPageKey.TryFrom(trimmed[prefix.Length..], out AdminPageKey key)
            ? key
            : null;
    }
}
