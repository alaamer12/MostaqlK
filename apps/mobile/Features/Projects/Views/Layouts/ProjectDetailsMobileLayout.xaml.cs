using MostaqlK.Core.Navigation;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Projects.Views.Layouts;

public partial class ProjectDetailsMobileLayout : ContentView
{
    public ProjectDetailsMobileLayout()
    {
        InitializeComponent();
    }

    public ProjectDetailsMobileLayout(ProjectDetailsViewModel viewModel) : this()
    {
        BindingContext = viewModel;
    }

    private async void OnBackClicked(object? sender, EventArgs e)
    {
        // FEED BUG HUNT (dev74): temporary.
        MostaqlK.Services.Diagnostics.FeedTrace.Diag(PlainString.From("FeedDiag.BackToFeed"), PlainString.From("mobileBack"), new { route = MostaqlK.Core.Navigation.AppRoutes.Projects.Primitive.Value });
        await AppRoutes.NavigateAsync(AppRoutes.Projects);
    }
}
