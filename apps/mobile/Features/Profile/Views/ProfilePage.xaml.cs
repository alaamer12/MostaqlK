using MostaqlK.Features.Profile.ViewModels;
using MostaqlK.Features.Profile.Views.Layouts;
using MostaqlK.Features.Sources;

namespace MostaqlK.Features.Profile.Views;

/// <summary>
/// Mobile profile page hosting <see cref="ProfileMobileLayout"/> directly.
/// </summary>
public partial class ProfilePage : ContentPage
{
    private readonly ProfileEntryViewModel _viewModel;

    public ProfilePage(ProfileEntryViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        Content = SourceChromeBar.Wrap(new ProfileMobileLayout(_viewModel));
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Every open re-reads the ACTIVE source's own row (R1.1): a profile is never merged across
        // sources, so switching source then opening this page must not show the other site's facts.
        _ = _viewModel.LoadAsync();
    }
}
