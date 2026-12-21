using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Sources;
using MostaqlK.Services;
using MostaqlK.Types.Brands;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.PlatformComponents.SourceRail;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// Builds the source-switcher sheet body from registered <see cref="ISourceDescriptor"/> entries
/// in <see cref="SourceRegistry"/> with live unread counts from <see cref="SourceFeedStore"/>.
/// Zero hardcoded platform names or inline hex literals.
/// </summary>
internal static class SourceSwitcherSheet
{
    public static void Populate(
        MobileSheetHost host,
        SourceRegistry registry,
        SourceFeedStore? feedStore,
        IHapticService? haptics,
        SourceId? activeSource,
        Func<SourceId, Task> onSelected,
        Func<Task> dismissAsync)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(registry);

        var totalUnread = 0;
        foreach (var descriptor in registry.All)
        {
            var unread = ResolveUnreadCount(feedStore, descriptor.Id);
            totalUnread += unread;
            host.BodyStack.Children.Add(
                BuildRow(descriptor, activeSource == descriptor.Id, unread, haptics, onSelected, dismissAsync));
        }

        if (totalUnread > 0)
        {
            var chipLabel = new Label
            {
                Text = $"{totalUnread.ToString(CultureInfo.InvariantCulture)} غير مقروء",
                FontFamily = "TajawalBold",
                FontSize = 11.5,
                VerticalOptions = LayoutOptions.Center,
            };
            chipLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

            var chip = new Border
            {
                Padding = new Thickness(9, 4),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                Content = chipLabel,
            };
            chip.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
            chip.SetDynamicResource(Border.StrokeProperty, "BrandBrush");
            host.SetHeaderAccessory(chip);
        }
    }

    private static int ResolveUnreadCount(SourceFeedStore? feedStore, SourceId id)
    {
        var snapshot = feedStore?.Peek(id);
        return snapshot is null ? 0 : Math.Max(0, snapshot.Counts.Unread.Value);
    }

    private static Border BuildRow(
        ISourceDescriptor descriptor,
        bool isActive,
        int unreadCount,
        IHapticService? haptics,
        Func<SourceId, Task> onSelected,
        Func<Task> dismissAsync)
    {
        var tile = BuildSourceTile(descriptor);

        var nameLabel = new Label
        {
            Text = descriptor.DisplayNameAr.Value,
            FontFamily = "TajawalBold",
            FontSize = 15,
            VerticalOptions = LayoutOptions.Center,
        };
        nameLabel.SetDynamicResource(Label.TextColorProperty, isActive ? "BrandInk" : "TextPrimary");

        var domainLabel = new Label
        {
            Text = descriptor.Domain.ToString(),
            FontFamily = "Tajawal",
            FontSize = 12,
            FlowDirection = FlowDirection.LeftToRight,
            HorizontalOptions = LayoutOptions.Start,
        };
        domainLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var textStack = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { nameLabel, domainLabel },
        };

        var trailing = new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
        };
        if (unreadCount > 0)
        {
            var countLabel = new Label
            {
                Text = unreadCount > 99 ? "99+" : unreadCount.ToString(CultureInfo.InvariantCulture),
                FontFamily = "TajawalExtraBold",
                FontSize = 11,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            };
            countLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

            var badge = new Border
            {
                MinimumWidthRequest = 24,
                HeightRequest = 24,
                Padding = new Thickness(7, 0),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 12 },
                Content = countLabel,
            };
            badge.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
            trailing.Children.Add(badge);
        }

        if (isActive)
        {
            var check = new FaIcon
            {
                Icon = FaGlyph.CircleCheck,
                FontSize = 18,
                VerticalOptions = LayoutOptions.Center,
            };
            check.SetDynamicResource(Label.TextColorProperty, "BrandInk");
            trailing.Children.Add(check);
        }

        var rowGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            ColumnSpacing = 12,
            Padding = new Thickness(12, 10),
            MinimumHeightRequest = 56,
        };
        Grid.SetColumn(tile, 0);
        Grid.SetColumn(textStack, 1);
        Grid.SetColumn(trailing, 2);
        rowGrid.Children.Add(tile);
        rowGrid.Children.Add(textStack);
        rowGrid.Children.Add(trailing);

        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Content = rowGrid,
        };
        card.SetDynamicResource(VisualElement.BackgroundColorProperty, isActive ? "BrandSoft" : "SurfaceElevated");
        card.SetDynamicResource(Border.StrokeProperty, isActive ? "BrandBrush" : "HairlineBrush");
        card.Behaviors.Add(new PressableEffect());

        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            haptics?.Selection();
            await dismissAsync();
            await onSelected(descriptor.Id);
        };
        card.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(
            card,
            isActive
                ? $"{descriptor.DisplayNameAr.Value} (المصدر النشط)"
                : $"الانتقال إلى {descriptor.DisplayNameAr.Value}");

        return card;
    }

    private static Border BuildSourceTile(ISourceDescriptor descriptor)
    {
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var fillHex = (isDark ? descriptor.Brands.BrandDark : descriptor.Brands.Brand).ToString();
        var onHex = (isDark ? descriptor.Brands.OnBrandDark : descriptor.Brands.OnBrand).ToString();

        var fill = Color.TryParse(fillHex, out var parsedFill) ? parsedFill : Colors.Transparent;
        var onColor = Color.TryParse(onHex, out var parsedOn) ? parsedOn : Colors.White;

        View content = SourceGlyphImage.TryLoad(descriptor) is { } icon
            ? new Image { Source = icon, Aspect = Aspect.AspectFit }
            : new Label
            {
                Text = descriptor.RailGlyph.Value,
                FontFamily = "TajawalExtraBold",
                FontSize = 17,
                TextColor = onColor,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            };

        return new Border
        {
            WidthRequest = 44,
            HeightRequest = 44,
            StrokeThickness = 0,
            BackgroundColor = fill,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            VerticalOptions = LayoutOptions.Center,
            Content = content,
        };
    }
}
