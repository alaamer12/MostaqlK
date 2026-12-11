using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Nafezly.Contributions;

/// <summary>
/// nafezly's own profile entry (v4 R2.2, D1): the same page, a separate per-source identity and a
/// separate row in <c>user_profile</c>. Registering it here — and nowhere in shared code — is what
/// makes the rail show it while nafezly is the active source.
/// </summary>
public sealed class NafezlyProfilePageContribution : ISourcePageContribution
{
    public SourceId Source => NafezlySource.Instance.Id;

    public AppRoutePath Route { get; } = AppRoutePath.From(PlainString.From(AppRouteNames.ProfilePageName));

    public NonEmptyString TitleAr { get; } = NonEmptyString.From(PlainString.From("ملفي"));

    public NonEmptyString Glyph { get; } = NonEmptyString.From(PlainString.From("أ"));

    public NonNegativeInt Order => NonNegativeInt.Zero;
}
