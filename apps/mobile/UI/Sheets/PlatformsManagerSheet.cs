using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Sources;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.Feedback;
using MostaqlK.UI.PlatformComponents;
using MostaqlK.UI.PlatformComponents.SourceRail;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// Builds the platforms enable/disable picker sheet from registered <see cref="ISourceDescriptor"/>
/// entries in <see cref="SourceRegistry"/> backed by <see cref="PlatformEnablement"/>.
/// Mirrors <c>#pf-sheet</c> in <c>onboarding.html</c> with zero hardcoded platform names or hex literals.
/// </summary>
internal static class PlatformsManagerSheet
{
    public static void Populate(
        MobileSheetHost host,
        SourceRegistry registry,
        PlatformEnablement enablement,
        IHapticService? haptics,
        IToastService? toasts,
        Action onChanged,
        Func<Task> dismissAsync,
        IMobileBackgroundPollController? backgroundController = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(enablement);
        ArgumentNullException.ThrowIfNull(onChanged);
        ArgumentNullException.ThrowIfNull(dismissAsync);

        var countLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        countLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var countChip = new Border
        {
            Padding = new Thickness(10, 4),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Content = countLabel,
        };
        countChip.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        countChip.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        host.SetHeaderAccessory(countChip);

        var rows = new List<(SourceId Id, Label NameLabel, Label SubLabel, SmoothToggleSwitch Toggle)>();

        var pollingPaused = backgroundController?.IsUserStopped.Value == true;

        void RefreshAll()
        {
            var enabledCount = 0;
            var locked = enablement.LockedSource;
            foreach (var row in rows)
            {
                var isOn = enablement.IsEnabled(row.Id).Value;
                if (isOn)
                {
                    enabledCount++;
                }

                row.NameLabel.SetDynamicResource(Label.TextColorProperty, isOn ? "BrandInk" : "TextPrimary");
                var stateText = isOn
                    ? (pollingPaused ? "مفعّلة · متوقفة مؤقتًا" : "قيد المراقبة")
                    : "متوقفة";
                var descriptor = registry.Get(row.Id);
                row.SubLabel.Text = $"{descriptor.Domain} · {stateText}";
                if (row.Toggle.IsOn != isOn)
                {
                    row.Toggle.IsOn = isOn;
                }

                // The last enabled platform cannot be switched off — mirror the
                // PlatformEnablement invariant in the view so the switch looks locked.
                row.Toggle.IsEnabled = !(locked == row.Id && isOn);
            }

            countLabel.Text = $"{enabledCount.ToString(CultureInfo.InvariantCulture)} مفعّلة";
        }

        var syncing = false;
        foreach (var descriptor in registry.All)
        {
            var isOn = enablement.IsEnabled(descriptor.Id).Value;
            var tile = BuildPlatformTile(descriptor);

            var nameLabel = new Label
            {
                Text = descriptor.DisplayNameAr.Value,
                FontFamily = "TajawalExtraBold",
                FontSize = 14,
            };
            nameLabel.SetDynamicResource(Label.TextColorProperty, isOn ? "BrandInk" : "TextPrimary");

            var subLabel = new Label
            {
                Text = $"{descriptor.Domain} · {(isOn ? (pollingPaused ? "مفعّلة · متوقفة مؤقتًا" : "قيد المراقبة") : "متوقفة")}",
                FontFamily = "TajawalMedium",
                FontSize = 11,
                LineBreakMode = LineBreakMode.TailTruncation,
            };
            subLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

            var textStack = new VerticalStackLayout
            {
                Spacing = 2,
                VerticalOptions = LayoutOptions.Center,
                Children = { nameLabel, subLabel },
            };

            var toggle = new SmoothToggleSwitch
            {
                IsOn = isOn,
                VerticalOptions = LayoutOptions.Center,
            };

            var capturedId = descriptor.Id;
            toggle.Toggled += async (_, value) =>
            {
                if (syncing)
                {
                    return;
                }

                var result = enablement.TrySetEnabled(capturedId, PlainBool.From(value));
                if (!result.Applied.Value && result.ReasonKey == PlatformEnablement.ReasonLastEnabledPlatform)
                {
                    syncing = true;
                    toggle.IsOn = true;
                    syncing = false;
                    haptics?.NotifyWarning();
                    if (toasts is not null)
                    {
                        try
                        {
                            await toasts.ShowAsync("يجب إبقاء منصة واحدة مفعّلة على الأقل", ct: CancellationToken.None);
                        }
                        catch (Exception ex)
                        {
                            InteractionLogger.Fault(PlainString.From("PlatformsManagerSheet.Toast"), ex);
                        }
                    }

                    return;
                }

                haptics?.Selection();
                syncing = true;
                RefreshAll();
                syncing = false;
                if (backgroundController is not null)
                {
                    var synced = backgroundController.EnsureSynced();
                    if (!synced.IsOk.Value)
                    {
                        InteractionLogger.Failure(PlainString.From("PlatformsManagerSheet.EnsureSynced"), synced.Error);
                    }
                }
                onChanged();
            };

            var rowGrid = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                },
                ColumnSpacing = 12,
                Padding = new Thickness(12, 10),
                MinimumHeightRequest = 58,
                Children = { tile, textStack, toggle },
            };
            Grid.SetColumn(textStack, 1);
            Grid.SetColumn(toggle, 2);

            var rowBorder = new Border
            {
                StrokeThickness = 0,
                BackgroundColor = Colors.Transparent,
                StrokeShape = new RoundRectangle { CornerRadius = 13 },
                Content = rowGrid,
            };
            rowBorder.Behaviors.Add(new PressableEffect());

            var rowTap = new TapGestureRecognizer();
            rowTap.Tapped += (_, _) => toggle.Toggle();
            rowBorder.GestureRecognizers.Add(rowTap);
            SemanticProperties.SetDescription(rowBorder, descriptor.DisplayNameAr.Value);

            rows.Add((capturedId, nameLabel, subLabel, toggle));
            host.BodyStack.Children.Add(rowBorder);
        }

        RefreshAll();

        var footNote = new Label
        {
            Text = "فعّل كل منصة تريد رصد مشاريعها — الفحص والتنبيهات تعمل على المختار فقط. يمكنك تغييرها لاحقًا من الإعدادات.",
            FontFamily = "Tajawal",
            FontSize = 11.5,
            LineHeight = 1.65,
            Margin = new Thickness(4, 4, 4, 0),
        };
        footNote.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        host.BodyStack.Children.Add(footNote);

        var doneButton = new AppActionButton
        {
            Text = "تم",
            Variant = AppButtonVariant.Secondary,
            HeightRequest = 48,
            HorizontalOptions = LayoutOptions.Fill,
        };
        doneButton.Clicked += async (_, _) =>
        {
            haptics?.Selection();
            await dismissAsync();
        };
        SemanticProperties.SetDescription(doneButton, "تم");
        host.SetFooter(doneButton);
    }

    private static Border BuildPlatformTile(ISourceDescriptor descriptor) =>
        SourceChromeKit.BuildGlyphSquare(
            descriptor,
            size: PositiveDouble.From(PlainDouble.From(46)),
            cornerRadius: NonNegativeDouble.From(PlainDouble.From(13)),
            strokeThickness: NonNegativeDouble.From(PlainDouble.From(1)),
            glyphFontFamily: NonEmptyString.From(PlainString.From("TajawalExtraBold")),
            glyphFontSize: NonNegativeDouble.From(PlainDouble.From(16)));
}

