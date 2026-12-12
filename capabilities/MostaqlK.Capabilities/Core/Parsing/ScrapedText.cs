using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Parsing;

/// <summary>
/// Single creation point for the Tier-2 scraped-detail brands
/// (<see cref="BudgetText"/>, <see cref="ProjectStatusText"/>, <see cref="ProjectTypeText"/>,
/// <see cref="RenewalPeriodText"/>, <see cref="ClientMetaText"/>, <see cref="PersonName"/>) from
/// raw parser output. Shape-invalid captures coerce to null — the same "absent" answer the
/// parsers already give for missing fields — so a mis-latched node can never leak a
/// non-vocabulary value (e.g. a bare float latched as a status) into the models.
/// </summary>
public static class ScrapedText
{
    private delegate bool TryParseBrand<TBrand>(PlainString input, out TBrand result)
        where TBrand : struct;

    private static TBrand? Coerce<TBrand>(PlainString? value, TryParseBrand<TBrand> tryParse)
        where TBrand : struct =>
        value is { } plain && tryParse(plain, out TBrand result) ? result : null;

    /// <summary>Verbatim scraped budget range/label, or null when absent or shape-invalid.</summary>
    public static BudgetText? Budget(PlainString? value) => Coerce<BudgetText>(value, BudgetText.TryFrom);

    /// <summary>Verbatim scraped project-status label, or null when absent or shape-invalid.</summary>
    public static ProjectStatusText? ProjectStatus(PlainString? value) => Coerce<ProjectStatusText>(value, ProjectStatusText.TryFrom);

    /// <summary>Verbatim scraped project-kind label, or null when absent or shape-invalid.</summary>
    public static ProjectTypeText? ProjectType(PlainString? value) => Coerce<ProjectTypeText>(value, ProjectTypeText.TryFrom);

    /// <summary>Verbatim scraped renewal-cadence label, or null when absent or shape-invalid.</summary>
    public static RenewalPeriodText? RenewalPeriod(PlainString? value) => Coerce<RenewalPeriodText>(value, RenewalPeriodText.TryFrom);

    /// <summary>Verbatim scraped owner-meta line, or null when absent or shape-invalid.</summary>
    public static ClientMetaText? ClientMeta(PlainString? value) => Coerce<ClientMetaText>(value, ClientMetaText.TryFrom);

    /// <summary>Verbatim scraped person display name, or null when absent or shape-invalid.</summary>
    public static PersonName? Person(PlainString? value) => Coerce<PersonName>(value, PersonName.TryFrom);
}
