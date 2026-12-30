using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Features.Pipeline.ViewModels;
using MostaqlK.Services;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.PlatformComponents;
using MostaqlK.UI.PlatformComponents.PipelineRadar;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// Populates the live pipeline radar sheet using the shared <see cref="PipelineRadar"/> control
/// bound to <see cref="PipelineDashboardViewModel"/>: stat cards, scan telemetry, the live
/// worker roster, and a "check now" action. Returns a cleanup callback to stop the telemetry
/// refresh timer and detach handlers when the sheet closes.
/// </summary>
internal static class PipelineRadarSheet
{
    public static Action Populate(
        MobileSheetHost host,
        PipelineDashboardViewModel viewModel,
        Action? onCheckNow = null,
        IHapticService? haptics = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(viewModel);

        host.BindingContext = viewModel;
        // Border (TemplatedView) does not reliably propagate BindingContext into its template
        // content on Android — set it explicitly on the stacks that own the bound elements.
        host.BodyStack.BindingContext = viewModel;

        if (viewModel.HasActiveSourceName)
        {
            var sourceLabel = new Label
            {
                FontFamily = "TajawalBold",
                FontSize = 11.5,
                VerticalOptions = LayoutOptions.Center,
            };
            sourceLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");
            sourceLabel.BindingContext = viewModel;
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
        var rateCard = BuildStatCard("حد الطلبات", nameof(PipelineDashboardViewModel.RateLimitText));
        var queueCard = BuildQueueCard();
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

        var telemetryLabel = BuildTelemetryLabel();
        host.BodyStack.Children.Add(telemetryLabel);

        var workersHeader = new Label
        {
            Text = "العمال",
            FontFamily = "TajawalExtraBold",
            FontSize = 13,
        };
        workersHeader.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        host.BodyStack.Children.Add(workersHeader);

        var workersHost = new VerticalStackLayout { Spacing = 8 };
        host.BodyStack.Children.Add(workersHost);

        var workerCards = new List<(PipelineWorkerRow Row, Border Card, CircleDot Dot, Label TitleLabel, Label ProjectLabel, Label StateLabel, Label ElapsedLabel)>();
        var rowHandlers = new List<(PipelineWorkerRow Row, PropertyChangedEventHandler Handler)>();

        void DetachRowHandlers()
        {
            foreach (var (r, handler) in rowHandlers)
            {
                r.PropertyChanged -= handler;
            }

            rowHandlers.Clear();
        }

        void RebuildWorkers()
        {
            DetachRowHandlers();
            workerCards.Clear();
            workersHost.Children.Clear();
            foreach (var row in viewModel.Workers)
            {
                var card = BuildWorkerCard(row, out var dot, out var titleLabel, out var projectLabel, out var stateLabel, out var elapsedLabel);
                workersHost.Children.Add(card);
                PropertyChangedEventHandler handler = (_, _) =>
                    MainThread.BeginInvokeOnMainThread(() => UpdateWorkerCard(row, dot, titleLabel, projectLabel, stateLabel, elapsedLabel));
                row.PropertyChanged += handler;
                rowHandlers.Add((row, handler));
                workerCards.Add((row, card, dot, titleLabel, projectLabel, stateLabel, elapsedLabel));
                UpdateWorkerCard(row, dot, titleLabel, projectLabel, stateLabel, elapsedLabel);
            }
        }

        void HighlightWorker(int index)
        {
            for (var i = 0; i < workerCards.Count; i++)
            {
                var highlighted = i == index;
                workerCards[i].Card.SetDynamicResource(
                    Border.StrokeProperty,
                    highlighted ? "BrandBrush" : "HairlineBrush");
                workerCards[i].Card.StrokeThickness = highlighted ? 1.5 : 1;
            }
        }

        Action<RadarRegion, int> onRadarSelectionChanged = (_, _) => HighlightWorker(radar.FocusedWorker);
        Action<int> onRadarFocusedWorkerChanged = _ => HighlightWorker(radar.FocusedWorker);
        radar.SelectionChanged += onRadarSelectionChanged;
        radar.FocusedWorkerChanged += onRadarFocusedWorkerChanged;

        void OnWorkersCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Remove
                or NotifyCollectionChangedAction.Reset)
            {
                MainThread.BeginInvokeOnMainThread(RebuildWorkers);
            }
        }

        RebuildWorkers();
        viewModel.Workers.CollectionChanged += OnWorkersCollectionChanged;

        void RefreshTelemetry()
        {
            var scanning = viewModel.IsScanning;
            var scanAt = viewModel.LastScanCompletedAt;
            var relative = scanAt is { } at
                ? MostaqlK.Core.Formatting.ArabicRelativeTime.Since(
                    UtcTimestamp.From(UtcInstant.From(at))).Value
                : "—";
            telemetryLabel.Text = viewModel.HasScanError
                ? $"{viewModel.LastScanErrorMessage} {viewModel.LastScanFixMessage}".Trim()
                : scanning
                    ? $"جارٍ الفحص… آخر اكتمال {relative}"
                    : $"آخر اكتمال للفحص {relative}";
            telemetryLabel.SetDynamicResource(Label.TextColorProperty, viewModel.HasScanError ? "Danger" : "TextMuted");
        }

        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        RefreshTelemetry();

        void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(PipelineDashboardViewModel.IsScanning)
                or nameof(PipelineDashboardViewModel.LastScanCompletedAt)
                or nameof(PipelineDashboardViewModel.LastScanFailed)
                or nameof(PipelineDashboardViewModel.LastScanErrorMessage)
                or nameof(PipelineDashboardViewModel.LastScanFixMessage)
                or nameof(PipelineDashboardViewModel.HasScanError))
            {
                MainThread.BeginInvokeOnMainThread(RefreshTelemetry);
            }
        }

        if (onCheckNow is not null)
        {
            var checkButton = new AppActionButton
            {
                Text = "فحص الآن",
                Variant = AppButtonVariant.Secondary,
                HeightRequest = 48,
                HorizontalOptions = LayoutOptions.Fill,
            };
            checkButton.Clicked += (_, _) =>
            {
                haptics?.ImpactLight();
                onCheckNow();
            };
            SemanticProperties.SetDescription(checkButton, "فحص الآن");
            host.SetFooter(checkButton);
        }

        viewModel.Start();
        return () =>
        {
            radar.SelectionChanged -= onRadarSelectionChanged;
            radar.FocusedWorkerChanged -= onRadarFocusedWorkerChanged;
            viewModel.Workers.CollectionChanged -= OnWorkersCollectionChanged;
            DetachRowHandlers();
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            viewModel.Stop();
        };
    }

    private static void UpdateWorkerCard(
        PipelineWorkerRow row,
        CircleDot dot,
        Label titleLabel,
        Label projectLabel,
        Label stateLabel,
        Label elapsedLabel)
    {
        var token = row.State switch
        {
            WorkerState.Processing => "Positive",
            WorkerState.Completed => "DataCompleted",
            WorkerState.Error => "Danger",
            _ => "TextFaint",
        };
        dot.SetFillToken(token);
        titleLabel.Text = row.Title;
        projectLabel.Text = row.ProjectTitle;
        projectLabel.SetDynamicResource(Label.TextColorProperty, row.State == WorkerState.Error ? "Danger" : "TextSecondary");
        stateLabel.Text = row.StateText;
        elapsedLabel.Text = row.ElapsedText;
    }

    private static Border BuildWorkerCard(
        PipelineWorkerRow row,
        out CircleDot dot,
        out Label titleLabel,
        out Label projectLabel,
        out Label stateLabel,
        out Label elapsedLabel)
    {
        dot = CircleDot.Create(8, "TextFaint");
        dot.VerticalOptions = LayoutOptions.Center;

        titleLabel = new Label
        {
            Text = row.Title,
            FontFamily = "TajawalBold",
            FontSize = 12.5,
        };
        titleLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        projectLabel = new Label
        {
            Text = row.ProjectTitle,
            FontFamily = "Tajawal",
            FontSize = 11.5,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1,
        };
        projectLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

        elapsedLabel = new Label
        {
            Text = row.ElapsedText,
            FontFamily = "TajawalMedium",
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        elapsedLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        stateLabel = new Label
        {
            Text = row.StateText,
            FontFamily = "Tajawal",
            FontSize = 10.5,
            VerticalOptions = LayoutOptions.Center,
        };
        stateLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var textStack = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            Children = { titleLabel, projectLabel },
        };

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 10,
            Padding = new Thickness(12, 9),
            MinimumHeightRequest = 52,
            Children = { dot, textStack, stateLabel, elapsedLabel },
        };
        Grid.SetColumn(textStack, 1);
        Grid.SetColumn(stateLabel, 2);
        Grid.SetColumn(elapsedLabel, 3);

        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Content = grid,
        };
        card.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        return card;
    }

    private static Border BuildQueueCard()
    {
        var captionLabel = new Label
        {
            Text = "في الطابور",
            FontFamily = "Tajawal",
            FontSize = 12,
        };
        captionLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var countLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 16,
        };
        countLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        countLabel.SetBinding(Label.TextProperty, nameof(PipelineDashboardViewModel.QueueCountText));

        var capacityLabel = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center,
        };
        capacityLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        capacityLabel.SetBinding(Label.TextProperty, nameof(PipelineDashboardViewModel.QueueCapacityText), stringFormat: "/ {0}");

        var oldestLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 10.5,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1,
        };
        oldestLabel.SetDynamicResource(Label.TextColorProperty, "TextFaint");
        oldestLabel.SetBinding(Label.TextProperty, nameof(PipelineDashboardViewModel.OldestQueuedText), stringFormat: "الأقدم: {0}");

        var valueRow = new HorizontalStackLayout
        {
            Spacing = 4,
            Children = { countLabel, capacityLabel },
        };

        var card = new Border
        {
            Padding = new Thickness(12, 10),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Content = new VerticalStackLayout
            {
                Spacing = 4,
                Children = { captionLabel, valueRow, oldestLabel },
            },
        };
        card.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        return card;
    }

    private static Label BuildTelemetryLabel()
    {
        var label = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 11.5,
            LineHeight = 1.5,
            Margin = new Thickness(4, 0, 4, 0),
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        return label;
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
