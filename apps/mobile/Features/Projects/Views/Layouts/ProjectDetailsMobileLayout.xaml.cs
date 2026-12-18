using Microsoft.Maui.ApplicationModel.Communication;
using MostaqlK.Core.Navigation;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Projects.Views.Layouts;

public partial class ProjectDetailsMobileLayout : ContentView
{
    private readonly ProjectDetailsViewModel? _viewModel;

    public ProjectDetailsMobileLayout()
    {
        InitializeComponent();
    }

    public ProjectDetailsMobileLayout(ProjectDetailsViewModel viewModel) : this()
    {
        BindingContext = viewModel;
        _viewModel = viewModel;
    }

    // Resolves the page VM either from the constructor field or, when the layout was built via the
    // parameterless constructor, from the BindingContext — so the footer actions always act on the
    // project actually on screen (same pattern as ProjectDetailsWindowsLayout).
    private ProjectDetailsViewModel? ViewModel => _viewModel ?? BindingContext as ProjectDetailsViewModel;

    private async void OnBackClicked(object? sender, EventArgs e)
    {
        try
        {
            // FEED BUG HUNT (dev74): temporary.
            MostaqlK.Services.Diagnostics.FeedTrace.Diag(PlainString.From("FeedDiag.BackToFeed"), PlainString.From("mobileBack"), new { route = MostaqlK.Core.Navigation.AppRoutes.Projects.Primitive.Value });
            await AppRoutes.NavigateAsync(AppRoutes.Projects);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetails.BackClicked"), ex);
        }
    }

    /// <summary>Footer "نسخ رابط المشروع": copies the project's source URL to the clipboard.</summary>
    private async void OnCopyLinkClicked(object? sender, EventArgs e)
    {
        var url = ViewModel?.Details?.Url.ToString();
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            await Clipboard.Default.SetTextAsync(url);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetails.CopyLinkFailed"), ex, new { Url = url });
        }
    }

    /// <summary>
    /// Footer "تحديد كمقروء والعودة": persists the read flag through the shared repository path
    /// (<see cref="ProjectDetailsViewModel.MarkAsReadAsync"/>), then returns to the feed.
    /// </summary>
    private async void OnMarkAsReadClicked(object? sender, EventArgs e)
    {
        try
        {
            if (ViewModel is { } vm)
            {
                await vm.MarkAsReadAsync();
            }

            FeedTrace.Diag(PlainString.From("FeedDiag.BackToFeed"), PlainString.From("markAsReadAndReturn"), new { route = AppRoutes.Projects.Primitive.Value });
            await AppRoutes.NavigateAsync(AppRoutes.Projects);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProjectDetails.MarkAsReadAndReturn"), ex);
        }
    }
}
