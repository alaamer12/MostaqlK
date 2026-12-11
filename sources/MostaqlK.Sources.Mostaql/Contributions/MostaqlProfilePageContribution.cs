using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql.Contributions;

/// <summary>
/// The module's own profile entry (v4 R2.2, D2): mostaql's identity in the shell rail is its OWN
/// profile page, and the entry exists because this module registered it — shared rail code renders
/// whatever <c>SourceContributionRegistry.PagesFor</c> returns and never names a source.
/// </summary>
public sealed class MostaqlProfilePageContribution : ISourcePageContribution
{
    public SourceId Source => MostaqlSource.Instance.Id;

    public AppRoutePath Route { get; } = AppRoutePath.From(PlainString.From(AppRouteNames.ProfilePageName));

    public NonEmptyString TitleAr { get; } = NonEmptyString.From(PlainString.From("ملفي"));

    public NonEmptyString Glyph { get; } = NonEmptyString.From(PlainString.From("أ"));

    public NonNegativeInt Order => NonNegativeInt.Zero;
}
