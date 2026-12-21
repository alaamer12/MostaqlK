using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.PlatformComponents;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// Populates the project filters sheet with unread/high-score toggles (<see cref="SmoothToggleSwitch"/>),
/// chrome-less numeric budget range inputs (<see cref="AppInputField"/> with focus chaining),
/// and <see cref="AppActionButton"/> footer CTAs. Returns Tier-1 typed <see cref="ProjectFilterResult"/>.
/// </summary>
internal static class ProjectFiltersSheet
{
    public static void Populate(
        MobileSheetHost host,
        ProjectFilterResult current,
        IHapticService? haptics,
        Func<ProjectFilterResult, Task> onApplied,
        Func<Task> dismissAsync)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(current);

        var unreadToggle = BuildToggle();
        unreadToggle.IsOn = current.UnreadOnly.Value;
        unreadToggle.Toggled += (_, _) => haptics?.Selection();

        var highScoreToggle = BuildToggle();
        highScoreToggle.IsOn = current.HighScoreOnly.Value;
        highScoreToggle.Toggled += (_, _) => haptics?.Selection();

        host.BodyStack.Children.Add(BuildToggleRow("غير مقروءة فقط", "عرض المشاريع التي لم تفتح بعد", unreadToggle));
        host.BodyStack.Children.Add(BuildToggleRow("أعلى تقييماً فقط", "التركيز على الفرص ذات ملاءمة مرتفعة", highScoreToggle));

        var sectionTitle = new Label
        {
            Text = "نطاق الميزانية ($)",
            FontFamily = "TajawalBold",
            FontSize = 13.5,
            Margin = new Thickness(0, 4, 0, 0),
        };
        sectionTitle.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.TextPrimary);
        host.BodyStack.Children.Add(sectionTitle);

        var maxField = new AppInputField
        {
            Label = "الحد الأعلى",
            Placeholder = "0",
            Text = current.MaxBudget?.Value.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            Keyboard = Keyboard.Numeric,
            ReturnType = ReturnType.Done,
            IsClearable = true,
            FlowDirection = FlowDirection.LeftToRight,
        };

        var minField = new AppInputField
        {
            Label = "الحد الأدنى",
            Placeholder = "0",
            Text = current.MinBudget?.Value.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            Keyboard = Keyboard.Numeric,
            ReturnType = ReturnType.Next,
            NextFocusTarget = maxField,
            IsClearable = true,
            FlowDirection = FlowDirection.LeftToRight,
        };

        var budgetGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Star },
            },
            ColumnSpacing = 10,
        };
        Grid.SetColumn(minField, 0);
        Grid.SetColumn(maxField, 1);
        budgetGrid.Children.Add(minField);
        budgetGrid.Children.Add(maxField);
        host.BodyStack.Children.Add(budgetGrid);

        void ClearErrors()
        {
            minField.ErrorText = string.Empty;
            maxField.ErrorText = string.Empty;
        }

        minField.PropertyChanged += (_, e) =>
        {
            if (string.Equals(e.PropertyName, nameof(AppInputField.Text), StringComparison.Ordinal))
            {
                ClearErrors();
            }
        };
        maxField.PropertyChanged += (_, e) =>
        {
            if (string.Equals(e.PropertyName, nameof(AppInputField.Text), StringComparison.Ordinal))
            {
                ClearErrors();
            }
        };

        var resetButton = new AppActionButton
        {
            Text = "إعادة ضبط",
            Variant = AppButtonVariant.Secondary,
            HeightRequest = 48,
        };
        resetButton.Clicked += (_, _) =>
        {
            haptics?.Selection();
            unreadToggle.IsOn = false;
            highScoreToggle.IsOn = false;
            minField.Text = string.Empty;
            maxField.Text = string.Empty;
            ClearErrors();
        };

        var applyButton = new AppActionButton
        {
            Text = "تطبيق",
            Variant = AppButtonVariant.Primary,
            HeightRequest = 48,
        };
        applyButton.Clicked += (_, _) =>
        {
            if (!TryParseOptionalNonNegativeDecimal(minField.Text, out var minVal))
            {
                haptics?.NotifyWarning();
                minField.ErrorText = "أدخل رقماً صحيحاً أو عشرياً ≥ 0";
                return;
            }

            if (!TryParseOptionalNonNegativeDecimal(maxField.Text, out var maxVal))
            {
                haptics?.NotifyWarning();
                maxField.ErrorText = "أدخل رقماً صحيحاً أو عشرياً ≥ 0";
                return;
            }

            if (minVal is { } lo && maxVal is { } hi && lo.Value > hi.Value)
            {
                haptics?.NotifyWarning();
                minField.ErrorText = "الأدنى يجب أن يكون ≤ الأعلى";
                return;
            }

            haptics?.ImpactLight();
            var result = new ProjectFilterResult(
                PlainBool.From(unreadToggle.IsOn),
                PlainBool.From(highScoreToggle.IsOn),
                minVal,
                maxVal);
            _ = ApplyAsync(result, onApplied, dismissAsync);
        };

        var footerGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Star },
            },
            ColumnSpacing = 10,
        };
        Grid.SetColumn(resetButton, 0);
        Grid.SetColumn(applyButton, 1);
        footerGrid.Children.Add(resetButton);
        footerGrid.Children.Add(applyButton);
        host.SetFooter(footerGrid);
    }

    private static async Task ApplyAsync(
        ProjectFilterResult result,
        Func<ProjectFilterResult, Task> onApplied,
        Func<Task> dismissAsync)
    {
        await dismissAsync();
        await onApplied(result);
    }

    private static SmoothToggleSwitch BuildToggle()
    {
        var toggle = new SmoothToggleSwitch
        {
            VerticalOptions = LayoutOptions.Center,
        };
        toggle.SetDynamicResource(SmoothToggleSwitch.OnColorProperty, ThemeTokenKeys.Brand);
        toggle.SetDynamicResource(SmoothToggleSwitch.OffColorProperty, ThemeTokenKeys.BorderMuted);
        toggle.SetDynamicResource(SmoothToggleSwitch.ThumbColorProperty, ThemeTokenKeys.SwitchThumb);
        return toggle;
    }

    private static PressableRow BuildToggleRow(string title, string subtitle, SmoothToggleSwitch toggle)
    {
        var titleLabel = new Label
        {
            Text = title,
            FontFamily = "TajawalBold",
            FontSize = 14,
        };
        titleLabel.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.TextPrimary);

        var subLabel = new Label
        {
            Text = subtitle,
            FontFamily = "Tajawal",
            FontSize = 12,
        };
        subLabel.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.TextMuted);

        var textStack = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { titleLabel, subLabel },
        };

        var rowGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            ColumnSpacing = 12,
            MinimumHeightRequest = 48,
        };
        Grid.SetColumn(textStack, 0);
        Grid.SetColumn(toggle, 1);
        rowGrid.Children.Add(textStack);
        rowGrid.Children.Add(toggle);

        var row = new PressableRow
        {
            UseElevatedSurface = true,
            Padding = new Thickness(12, 10),
            Content = rowGrid,
        };
        SemanticProperties.SetDescription(row, title);
        row.Tapped += (_, _) => toggle.IsOn = !toggle.IsOn;
        return row;
    }

    private static bool TryParseOptionalNonNegativeDecimal(string? raw, out NonNegativeDecimal? value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = null;
            return true;
        }

        if (decimal.TryParse(raw.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)
            && NonNegativeDecimal.TryFrom(PlainDecimal.From(parsed), out var typed))
        {
            value = typed;
            return true;
        }

        value = null;
        return false;
    }
}
