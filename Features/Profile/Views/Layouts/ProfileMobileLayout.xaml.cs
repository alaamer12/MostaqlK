using MostaqlK.Core.Navigation;
using MostaqlK.Features.Profile.ViewModels;

namespace MostaqlK.Features.Profile.Views.Layouts;

public partial class ProfileMobileLayout : ContentView
{
    public ProfileMobileLayout()
    {
        InitializeComponent();
    }

    public ProfileMobileLayout(ProfileEntryViewModel viewModel) : this()
    {
        BindingContext = viewModel;
    }

    private async void OnProjectsNavClicked(object? sender, EventArgs e)
    {
        await AppRoutes.NavigateAsync(AppRoutes.Projects);
    }
}
