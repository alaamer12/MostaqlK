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

    /// <summary>Pressing the portrait opens the picker — the page's existing command, not a second one.</summary>
    private void OnStagePickRequested(object? sender, EventArgs e)
    {
        if (BindingContext is ProfileEntryViewModel viewModel && viewModel.ChoosePhotoCommand.CanExecute(null))
        {
            viewModel.ChoosePhotoCommand.Execute(null);
        }
    }

    private async void OnProjectsNavClicked(object? sender, EventArgs e)
    {
        await AppRoutes.NavigateAsync(AppRoutes.Projects);
    }
}
