using MostaqlK.Features.Projects.Views.Layouts;

namespace MostaqlK.Features.Projects.Views;

public partial class AboutPage : ContentPage
{
    private readonly View? _activeLayout;

    public AboutPage(Services.GlobalAppStatusService globalStatus)
    {
        InitializeComponent();
        BindingContext = globalStatus;

        _activeLayout = new AboutPageWindowsLayout(globalStatus);
        Content = _activeLayout;
    }
}
