using System.ComponentModel;
using MostaqlK.Features.Settings.ViewModels;
using MostaqlK.Features.Settings.Views.Layouts;
using MostaqlK.Features.Sources;
using MostaqlK.Services;
using MostaqlK.Types.Brands;

namespace MostaqlK.Features.Settings.Views;

/// <summary>
/// Mobile settings page hosting <see cref="SettingsPanelMobileLayout"/> directly.
/// </summary>
public partial class SettingsPanel : ContentPage
{
    private readonly SettingsViewModel _viewModel;
    private SourceId _lastRefreshedSource;

    /// <summary>Initializes a new instance of <see cref="SettingsPanel"/>.</summary>
    public SettingsPanel(SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _lastRefreshedSource = viewModel.GlobalStatus.ActiveSource;
        BindingContext = viewModel;
        Content = SourceChromeBar.Wrap(new SettingsPanelMobileLayout(viewModel));

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _lastRefreshedSource = _viewModel.GlobalStatus.ActiveSource;
        _viewModel.RefreshForActiveSource();
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        _viewModel.GlobalStatus.PropertyChanged -= OnStatusPropertyChanged;
        _viewModel.GlobalStatus.PropertyChanged += OnStatusPropertyChanged;
        RefreshIfSourceChanged();
    }

    private void OnUnloaded(object? sender, EventArgs e) =>
        _viewModel.GlobalStatus.PropertyChanged -= OnStatusPropertyChanged;

    private void OnStatusPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "" or nameof(GlobalAppStatusService.ActiveSource))
        {
            MainThread.BeginInvokeOnMainThread(RefreshIfSourceChanged);
        }
    }

    private void RefreshIfSourceChanged()
    {
        var active = _viewModel.GlobalStatus.ActiveSource;
        if (_lastRefreshedSource == active)
        {
            return;
        }

        _lastRefreshedSource = active;
        _viewModel.RefreshForActiveSource();
    }
}
