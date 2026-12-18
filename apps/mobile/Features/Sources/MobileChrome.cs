using System.ComponentModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Features.Notifications.ViewModels;
using MostaqlK.UI.DesignSystem.BrandTokens;

namespace MostaqlK.Features.Sources;

/// <summary>
/// Mobile chrome attachments that decorate existing feed chrome without editing the layouts
/// that own it. Today that is the unread-count badge on the feed's notifications bell — the
/// mobile counterpart of the desktop rail's <c>UnreadBadge</c> pill (same 18px brand circle,
/// same "9+" cap, same live <see cref="NotificationCenterViewModel.UnreadBadgeCount"/> source).
/// </summary>
public static class MobileChrome
{
    /// <summary>The feed header bell's AutomationId (see <c>MainWindowMobileLayout.xaml</c>).</summary>
    public const string NotificationsButtonAutomationId = "Projects_Mobile_NotificationsButton";

    private const string BadgeAutomationId = "Projects_Mobile_NotificationsBadge";

    /// <summary>
    /// Finds the notifications bell inside <paramref name="root"/>'s visual tree and overlays the
    /// unread badge on it. Idempotent (a second call is a no-op) and tolerant: if the bell is not
    /// present — e.g. the layout was restructured — the feed simply renders without a badge rather
    /// than throwing inside a page constructor.
    /// </summary>
    public static void AttachUnreadBadge(VisualElement root, NotificationCenterViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(viewModel);

        if (FindByAutomationId(root, BadgeAutomationId) is not null)
        {
            return;
        }

        if (FindByAutomationId(root, NotificationsButtonAutomationId) is not Border bell)
        {
            return;
        }

        var inner = bell.Content;
        if (inner is null)
        {
            return;
        }

        var (badge, badgeLabel) = BuildBadge();
        var host = new Grid();
        host.Children.Add(inner);
        host.Children.Add(badge);
        bell.Content = host;

        void Update()
        {
            var count = viewModel.UnreadBadgeCount;
            badge.IsVisible = count > 0;
            badgeLabel.Text = count > 9 ? "9+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        void UpdateOnMainThread()
        {
            if (MainThread.IsMainThread)
            {
                Update();
            }
            else
            {
                MainThread.BeginInvokeOnMainThread(Update);
            }
        }

        void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is null or nameof(NotificationCenterViewModel.UnreadBadgeCount))
            {
                UpdateOnMainThread();
            }
        }

        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        bell.Loaded += (_, _) =>
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            UpdateOnMainThread();
        };
        bell.Unloaded += (_, _) => viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        UpdateOnMainThread();
    }

    private static (Border Badge, Label Label) BuildBadge()
    {
        var label = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 10,
            HorizontalTextAlignment = TextAlignment.Center,
            Text = "0",
            VerticalTextAlignment = TextAlignment.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, BrandPalette.OnBrandKey);

        var badge = new Border
        {
            AutomationId = BadgeAutomationId,
            WidthRequest = 18,
            HeightRequest = 18,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            // The host grid sizes to the 14px glyph, not the 44px cell — pull the badge out to
            // the cell's top-inline-end corner like the desktop rail pill.
            Margin = new Thickness(0, -10, -10, 0),
            IsVisible = false,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 9 },
            Content = label,
        };
        badge.SetDynamicResource(VisualElement.BackgroundColorProperty, BrandPalette.BrandKey);
        return (badge, label);
    }

    private static VisualElement? FindByAutomationId(VisualElement element, string automationId)
    {
        if (string.Equals(element.AutomationId, automationId, StringComparison.Ordinal))
        {
            return element;
        }

        foreach (var child in ChildrenOf(element))
        {
            if (FindByAutomationId(child, automationId) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static IEnumerable<VisualElement> ChildrenOf(VisualElement element)
    {
        // Single-content hosts first (ContentView/Page/ScrollView via IContentView, Border
        // explicitly — it does not implement IContentView on every TFM), then layout children.
        object? content = null;
        if (element is IContentView contentView)
        {
            content = contentView.Content;
        }
        else if (element is Border border)
        {
            content = border.Content;
        }

        if (content is VisualElement single)
        {
            yield return single;
        }

        if (element is Microsoft.Maui.ILayout layout)
        {
            foreach (var child in layout)
            {
                if (child is VisualElement visual)
                {
                    yield return visual;
                }
            }
        }
    }
}
