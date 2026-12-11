using MostaqlK.Types.Brands;

namespace MostaqlK.Core.Sources;

/// <summary>
/// One source's palette as <see cref="HexColor"/> tokens, kept platform-neutral (Core must not produce
/// MAUI <c>Color</c>s). The UI-side BrandTokens provider converts and swaps these;
/// every value here is seeded to the exact color the app renders today.
/// </summary>
/// <param name="Brand">Fills, edges, focus rings, selection.</param>
/// <param name="BrandInk">Readable brand color for small text on light surfaces.</param>
/// <param name="BrandSoft">Chip/tile backgrounds and the unread wash base.</param>
/// <param name="OnBrand">Text drawn on a solid <paramref name="Brand"/> fill.</param>
/// <param name="LinkLight">Source-link chip ink on the light theme (historically a link blue, not the brand hex).</param>
/// <param name="LinkDark">Source-link chip ink on the dark theme.</param>
/// <param name="BrandDark">Dark-theme counterpart of <paramref name="Brand"/>.</param>
/// <param name="BrandInkDark">Dark-theme counterpart of <paramref name="BrandInk"/>.</param>
/// <param name="BrandSoftDark">Dark-theme counterpart of <paramref name="BrandSoft"/> (ARGB with alpha).</param>
/// <param name="OnBrandDark">Dark-theme counterpart of <paramref name="OnBrand"/>.</param>
public sealed record BrandTokenSet(
    HexColor Brand,
    HexColor BrandInk,
    HexColor BrandSoft,
    HexColor OnBrand,
    HexColor LinkLight,
    HexColor LinkDark,
    HexColor BrandDark,
    HexColor BrandInkDark,
    HexColor BrandSoftDark,
    HexColor OnBrandDark);
