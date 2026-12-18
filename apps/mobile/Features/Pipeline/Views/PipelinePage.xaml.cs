using MostaqlK.Features.Pipeline.ViewModels;
using MostaqlK.Features.Pipeline.Views.Layouts;
using MostaqlK.Features.Sources;

namespace MostaqlK.Features.Pipeline.Views;

/// <summary>
/// Mobile pipeline dashboard page hosting <see cref="PipelineDashboardMobileLayout"/> directly.
/// The worker-telemetry refresh timer runs only while the page is visible.
/// </summary>
public partial class PipelinePage : ContentPage
{
    private readonly PipelineDashboardMobileLayout _layout;

    public PipelinePage(PipelineDashboardViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        _layout = new PipelineDashboardMobileLayout(viewModel);
        Content = SourceChromeBar.Wrap(_layout);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _layout.Start();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _layout.Stop();
    }
}
