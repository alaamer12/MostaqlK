using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Features.Profile.ViewModels;
using MostaqlK.Features.Profile.Views.Layouts;
using MostaqlK.Features.Sources;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Profile.Views;

/// <summary>
/// Mobile profile page hosting <see cref="ProfileMobileLayout"/> directly.
/// </summary>
public partial class ProfilePage : ContentPage
{
    private readonly ProfileEntryViewModel _viewModel;
    private readonly GlobalAppStatusService? _globalStatus;
    private SourceId? _lastLoadedSource;

    /// <summary>Initializes a new instance of <see cref="ProfilePage"/>.</summary>
    public ProfilePage(ProfileEntryViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _globalStatus = IPlatformApplication.Current?.Services?.GetService<GlobalAppStatusService>();
        BindingContext = _viewModel;
        Content = SourceChromeBar.Wrap(new ProfileMobileLayout(_viewModel));

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Every open re-reads the ACTIVE source's own row (R1.1): a profile is never merged across
        // sources, so switching source then opening this page must not show the other site's facts.
        _ = LoadSafelyAsync();
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        if (_globalStatus is null)
        {
            return;
        }

        _globalStatus.PropertyChanged -= OnStatusPropertyChanged;
        _globalStatus.PropertyChanged += OnStatusPropertyChanged;
        if (_lastLoadedSource != _globalStatus.ActiveSource)
        {
            _ = LoadSafelyAsync();
        }
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        if (_globalStatus is not null)
        {
            _globalStatus.PropertyChanged -= OnStatusPropertyChanged;
        }
    }

    private void OnStatusPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_globalStatus is null)
        {
            return;
        }

        // iOS bottom-sheet dismissal does not re-fire OnAppearing on the underlying tab, so reload
        // the underlying tab, so reload whenever the active source projection changes while loaded.
        if ((e.PropertyName is null or "" or nameof(GlobalAppStatusService.ActiveSource))
            && _lastLoadedSource != _globalStatus.ActiveSource)
        {
            MainThread.BeginInvokeOnMainThread(() => _ = LoadSafelyAsync());
        }
    }

[MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProfilePage.LoadSafelyAsync")]
    private async Task LoadSafelyAsync()
    {
        try
        {
            if (_globalStatus is not null)
            {
                _lastLoadedSource = _globalStatus.ActiveSource;
            }

            await _viewModel.LoadAsync();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfilePage.LoadSafelyAsync"), ex);
        }
    }
}
