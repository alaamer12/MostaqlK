using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Features.Pipeline.ViewModels;
using MostaqlK.UI.PlatformComponents.PipelineRadar;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// Populates the live pipeline radar sheet using the shared <see cref="PipelineRadar"/> control
/// bound to <see cref="PipelineDashboardViewModel"/>. Returns a cleanup callback to stop the
/// telemetry refresh timer when the sheet closes.
/// </summary>
internal static class PipelineRadarSheet
{
    public static Action Populate(MobileSheetHost host, PipelineDashboardViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(viewModel);

        host.BindingContext = viewModel;

        if (viewModel.HasActiveSourceName)
        {
            var sourceLabel = new Label
            {
                FontFamily = "TajawalBold",
                FontSize = 11.5,
                VerticalOptions = LayoutOptions.Center,
            };
            sourceLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");
            sourceLabel.SetBinding(Label.TextProperty, nameof(PipelineDashboardViewModel.ActiveSourceName));

            var chip = new Border
            {
                Padding = new Thickness(9, 4),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                Content = sourceLabel,
            };
            chip.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
            host.SetHeaderAccessory(chip);
        }

        var radar = new PipelineRadar
        {
            Diameter = 196,
            ShowTooltip = false,
            HorizontalOptions = LayoutOptions.Center,
        };
        radar.SetBinding(PipelineRadar.DiscoveryProgressProperty, nameof(PipelineDashboardViewModel.DiscoveryProgress));
        radar.SetBinding(PipelineRadar.EnrichmentActivityProperty, nameof(PipelineDashboardViewModel.EnrichmentActivity));
        radar.SetBinding(PipelineRadar.IsSnapshotActiveProperty, nameof(PipelineDashboardViewModel.IsSnapshotActive));
        radar.SetBinding(PipelineRadar.QueueCapacityProperty, nameof(PipelineDashboardViewModel.QueueCapacity));
        radar.SetBinding(PipelineRadar.QueueCountProperty, nameof(PipelineDashboardViewModel.QueueCount));
        radar.SetBinding(PipelineRadar.QueuePressureProperty, nameof(PipelineDashboardViewModel.QueuePressure));

        var radarCard = new Border
        {
            Padding = new Thickness(16),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Content = radar,
        };
        radarCard.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        radarCard.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        host.BodyStack.Children.Add(radarCard);

        var statsGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Star },
            },
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Auto },
            },
            ColumnSpacing = 10,
            RowSpacing = 10,
        };

        var todayCard = BuildStatCard("أُضيفت اليوم", "Status.ProjectsAddedTodayText");
        var rateCard = BuildStatCard("معدل الاكتشاف", nameof(PipelineDashboardViewModel.RateLimitText));
        var queueCard = BuildStatCard("في الطابور", nameof(PipelineDashboardViewModel.QueueCountText));
        var waitCard = BuildStatCard("متوسط الانتظار", nameof(PipelineDashboardViewModel.AverageWaitText));

        Grid.SetRow(todayCard, 0);
        Grid.SetColumn(todayCard, 0);
        Grid.SetRow(rateCard, 0);
        Grid.SetColumn(rateCard, 1);
        Grid.SetRow(queueCard, 1);
        Grid.SetColumn(queueCard, 0);
        Grid.SetRow(waitCard, 1);
        Grid.SetColumn(waitCard, 1);

        statsGrid.Children.Add(todayCard);
        statsGrid.Children.Add(rateCard);
        statsGrid.Children.Add(queueCard);
        statsGrid.Children.Add(waitCard);
        host.BodyStack.Children.Add(statsGrid);

        viewModel.Start();
        return viewModel.Stop;
    }

    private static Border BuildStatCard(string caption, string bindingPath)
    {
        var captionLabel = new Label
        {
            Text = caption,
            FontFamily = "Tajawal",
            FontSize = 12,
        };
        captionLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var valueLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 16,
        };
        valueLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        valueLabel.SetBinding(Label.TextProperty, bindingPath);

        var card = new Border
        {
            Padding = new Thickness(12, 10),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Content = new VerticalStackLayout
            {
                Spacing = 4,
                Children = { captionLabel, valueLabel },
            },
        };
        card.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        return card;
    }
}
