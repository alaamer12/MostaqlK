using MostaqlK.Features.Settings.ViewModels;
using MostaqlK.Features.Settings.Views.Layouts;
using MostaqlK.Features.Sources;

namespace MostaqlK.Features.Settings.Views;

/// <summary>
/// Mobile settings page hosting <see cref="SettingsPanelMobileLayout"/> directly.
/// </summary>
public partial class SettingsPanel : ContentPage
{
    public SettingsPanel(SettingsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        Content = SourceChromeBar.Wrap(new SettingsPanelMobileLayout(viewModel));
    }
}
