using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Profile.ViewModels;
using MostaqlK.Types.Brands;

namespace MostaqlK.Features.Profile.Views.Layouts;

public partial class ProfileWindowsLayout : ContentView
{
    public ProfileWindowsLayout()
    {
        InitializeComponent();
    }

    public ProfileWindowsLayout(ProfileEntryViewModel viewModel) : this()
    {
        BindingContext = viewModel;
    }

    /// <summary>
    /// The stage's own tap is the mockup's <c>.face-btn</c>: pressing the portrait opens the picker. It
    /// runs the page's existing command rather than a second one, so the photo still arrives through
    /// <c>IProfileAvatarStore</c> and the two affordances cannot drift.
    /// </summary>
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

    private async void OnNoopNavClicked(object? sender, EventArgs e)
    {
        await Task.CompletedTask;
    }

    private async void OnSettingsNavClicked(object? sender, EventArgs e)
    {
        await AppRoutes.NavigateAsync(AppRoutes.Settings);
    }

    private async void OnAboutNavClicked(object? sender, EventArgs e)
    {
        await AppRoutes.NavigateAsync(AppRoutes.About);
    }

    /// <summary>
    /// A profile belongs to one source only (R1.1), so a platform switch leaves this page. The wait
    /// is not cosmetic: tearing a page down while the source-morph reveal is still in flight is the
    /// native 0xC000027B fail-fast recorded in the details layout.
    /// </summary>
    private async void OnRailSourceChanged(object? sender, SourceId source)
    {
        _ = source;
        await Task.Delay(650);
        await AppRoutes.NavigateAsync(AppRoutes.Projects);
    }
}
