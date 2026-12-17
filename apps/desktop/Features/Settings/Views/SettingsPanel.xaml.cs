using MostaqlK.Features.Settings.ViewModels;
using MostaqlK.Features.Settings.Views.Layouts;

namespace MostaqlK.Features.Settings.Views;

public partial class SettingsPanel : ContentPage
{
    private readonly SettingsViewModel _viewModel;
    private readonly View? _activeLayout;

    public SettingsPanel(SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;

        _activeLayout = new SettingsPanelWindowsLayout(_viewModel);
        Content = _activeLayout;
    }
}
