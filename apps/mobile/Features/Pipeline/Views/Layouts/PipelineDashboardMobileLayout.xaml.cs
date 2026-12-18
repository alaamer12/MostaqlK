using MostaqlK.Features.Pipeline.ViewModels;

namespace MostaqlK.Features.Pipeline.Views.Layouts;

/// <summary>
/// Pipeline dashboard content for mobile: radar + today stats + discovery/queue/worker cards,
/// all bound to <see cref="PipelineDashboardViewModel"/> (which wraps
/// <c>GlobalAppStatusService</c>). Same telemetry the desktop
/// <c>PipelineDashboardPanel</c> shows, restacked for a phone.
/// </summary>
public partial class PipelineDashboardMobileLayout : ContentView
{
    private readonly PipelineDashboardViewModel? _viewModel;

    public PipelineDashboardMobileLayout()
    {
        InitializeComponent();
    }

    public PipelineDashboardMobileLayout(PipelineDashboardViewModel viewModel) : this()
    {
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    /// <summary>Starts the worker-telemetry refresh timer (call from the page's OnAppearing).</summary>
    public void Start() => _viewModel?.Start();

    /// <summary>Stops the refresh timer (call from the page's OnDisappearing).</summary>
    public void Stop() => _viewModel?.Stop();
}
