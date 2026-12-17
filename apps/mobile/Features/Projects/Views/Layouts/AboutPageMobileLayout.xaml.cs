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
        await AppRoutes.NavigateAsync(AppRoutes.Projects);
    }

#pragma warning disable S1075 // Fixed public website URL - not a configurable path or secret.
    private const string MostaqlUrl = "https://mostaql.com";
#pragma warning restore S1075

    private async void OnMostaqlLinkTapped(object? sender, TappedEventArgs e)
    {
        try
        {
            await Launcher.Default.OpenAsync(new Uri(MostaqlUrl));
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Fault(
                MostaqlK.Types.Primitives.PlainString.From("AboutPage.OpenMostaqlLink"), ex);
        }
    }
}
