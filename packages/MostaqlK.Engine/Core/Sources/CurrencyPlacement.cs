namespace MostaqlK.Core.Sources;

/// <summary>
/// Where a site puts its currency marker against an amount. This is a measured fact about the site, not
/// a presentation taste: §4.1 read <c>الميزانية $100.00 - $250.00</c> off a real Mostaql page and
/// <c>10 - 25 $</c> off a real Nafezly fixture, so one formatter cannot be right for both without the
/// placement being data the descriptor supplies.
/// <para>
/// The marker itself stays <see cref="ISourceDescriptor.CurrencySuffix"/> — the name is now slightly
/// historical, and renaming a member every source module implements is a worse trade than one doc line.
/// </para>
/// </summary>
public enum CurrencyPlacement
{
    /// <summary>«10 - 25 $» — the shipped form, and Nafezly's measured one.</summary>
    Suffix,

    /// <summary>«$ 2,500 - 5,500» — Mostaql's measured form.</summary>
    Prefix,
}
