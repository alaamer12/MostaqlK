using MostaqlK.Features.Projects.Views.Layouts;
using MostaqlK.Features.Sources;
using MostaqlK.Services;

namespace MostaqlK.Features.Projects.Views;

/// <summary>
/// Mobile about page hosting <see cref="AboutPageMobileLayout"/> directly.
/// </summary>
public partial class AboutPage : ContentPage
{
    public AboutPage(GlobalAppStatusService globalStatus)
    {
        InitializeComponent();
        BindingContext = globalStatus;
        Content = SourceChromeBar.Wrap(new AboutPageMobileLayout());
    }
}
