using MostaqlK.Features.Profile.ViewModels;
using MostaqlK.Features.Profile.Views.Layouts;

namespace MostaqlK.Features.Profile.Views;

public partial class ProfilePage : ContentPage
{
    private readonly ProfileEntryViewModel _viewModel;
    private readonly View? _activeLayout;

    public ProfilePage(ProfileEntryViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;

        _activeLayout = new ProfileWindowsLayout(_viewModel);
        Content = _activeLayout;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Every open re-reads the ACTIVE source's own row (R1.1): a profile is never merged across
        // sources, so switching source then opening this page must not show the other site's facts.
        _ = _viewModel.LoadAsync();
    }
}
