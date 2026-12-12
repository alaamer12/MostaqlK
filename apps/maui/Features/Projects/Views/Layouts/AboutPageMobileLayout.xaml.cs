using MostaqlK.Core.Navigation;

namespace MostaqlK.Features.Projects.Views.Layouts;

public partial class AboutPageMobileLayout : ContentView
{
    public AboutPageMobileLayout()
    {
        InitializeComponent();
        try
        {
            VersionLabel.Text = $"v{AppInfo.Current.VersionString}";
        }
        catch
        {
            VersionLabel.Text = "v1.0.4";
        }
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
