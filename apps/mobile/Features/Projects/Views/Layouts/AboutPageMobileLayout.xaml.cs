using MostaqlK.Core.Navigation;
using MostaqlK.Core.Platform;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Projects.Views.Layouts;

public partial class AboutPageMobileLayout : ContentView
{
    private static readonly NonEmptyString FallbackVersion = NonEmptyString.From(PlainString.From("0.1.0"));

    public AboutPageMobileLayout()
    {
        InitializeComponent();
        VersionLabel.Text = FormatVersionLabel();
    }

    private static string FormatVersionLabel()
    {
        PlainString? raw = null;
        try
        {
            raw = PlainString.From(AppInfo.Current.VersionString);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("AboutPage.ReadVersion"), ex);
        }

        return AppVersionDisplay.Format(raw, FallbackVersion).Value;
    }

    private async void OnBackClicked(object? sender, EventArgs e)
    {
        try
        {
            await AppRoutes.NavigateAsync(AppRoutes.Projects);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("AboutPage.BackClicked"), ex);
        }
    }
}
