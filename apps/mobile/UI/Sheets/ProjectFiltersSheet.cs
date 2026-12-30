using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.PlatformComponents;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// Populates the project filters sheet: descriptor-driven server facets
/// (<see cref="ISourceDescriptor.FilterFacets"/> — choice chips + range pairs, prefilled via
/// <see cref="ISourceDescriptor.ParseFacetSelection"/>), client-side quick filters
/// (unread toggle, currency-labelled budget range, sort picker), and
/// <see cref="AppActionButton"/> footer CTAs. Apply returns BOTH the typed
/// <see cref="ProjectFilterResult"/> and the raw facet-selection map the caller hands to
/// <c>ProjectFeedViewModel.ApplyFilterSelection</c> (the module owns all query grammar).
/// </summary>
internal static class ProjectFiltersSheet
{
    public static void Populate(
        MobileSheetHost host,
        ProjectFilterResult current,
        ISourceDescriptor? descriptor,
        string storedQuery,
        IHapticService? haptics,
        Func<ProjectFilterResult, IReadOnlyDictionary<string, IReadOnlyList<string>>, Task> onApplied,
        Func<Task> dismissAsync)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(onApplied);
        ArgumentNullException.ThrowIfNull(dismissAsync);

        // Raw wire-string passthrough: facet keys/values the UI does not render (empty-vocabulary
        // choice facets, module-preserved params) survive a Parse → collect → Build round-trip
        // untouched — same contract the desktop FilterModal honours.
        var passthrough = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (descriptor is not null)
        {
            var parsed = descriptor.ParseFacetSelection(
                string.IsNullOrWhiteSpace(storedQuery)
                    ? null
                    : QueryString.From(PlainString.From(storedQuery)));
            foreach (var (key, values) in parsed)
            {
                passthrough[key.ToString()] = values.Select(static v => v.ToString()).ToList();
            }
        }

        var collectors = new List<Action<Dictionary<string, List<string>>>>();
        var clearers = new List<Action>();

        if (descriptor is not null)
        {
            foreach (var facet in descriptor.FilterFacets)
            {
                // Presence-by-data: a choice facet with no option vocabulary has nothing honest
                // to render; its parsed values still pass through untouched.
                if (facet.Kind == FilterFacetKind.MultiChoice && facet.Options.Count == 0)
                {
                    continue;
                }

                switch (facet.Kind)
                {
                    case FilterFacetKind.MultiChoice:
                        BuildChoiceFacet(host, facet, passthrough, collectors, clearers, haptics);
                        break;
                    case FilterFacetKind.Range:
                        BuildRangeFacet(host, facet, passthrough, collectors, clearers);
                        break;
                }
            }
        }

        AddSectionDivider(host);

        // --- Client-side quick filters (local feed view; never sent to the source) ---
        var sectionTitle = new Label
        {
            Text = "فلاتر العرض",
            FontFamily = "TajawalBold",
            FontSize = 13.5,
        };
        sectionTitle.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.TextPrimary);
        host.BodyStack.Children.Add(sectionTitle);

        var unreadToggle = BuildToggle();
        unreadToggle.IsOn = current.UnreadOnly.Value;
        unreadToggle.Toggled += (_, _) => haptics?.Selection();
        host.BodyStack.Children.Add(BuildToggleRow("غير مقروءة فقط", "عرض المشاريع التي لم تفتح بعد", unreadToggle));

        var currency = descriptor?.CurrencySuffix.Value ?? "$";
        var budgetTitle = new Label
        {
            Text = $"نطاق الميزانية ({currency})",
            FontFamily = "TajawalBold",
            FontSize = 13.5,
            Margin = new Thickness(0, 4, 0, 0),
        };
        budgetTitle.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.TextPrimary);
        host.BodyStack.Children.Add(budgetTitle);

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

        var sortTitle = new Label
        {
            Text = "الترتيب",
            FontFamily = "TajawalBold",
            FontSize = 13.5,
            Margin = new Thickness(0, 4, 0, 0),
        };
        sortTitle.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.TextPrimary);
        host.BodyStack.Children.Add(sortTitle);

        var sortState = current.Sort;
        var sortChips = BuildSortChips(sortState, picked =>
        {
            sortState = picked;
            haptics?.Selection();
        });
        host.BodyStack.Children.Add(sortChips);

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
            minField.Text = string.Empty;
            maxField.Text = string.Empty;
            foreach (var clear in clearers)
            {
                clear();
            }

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
                minVal,
                maxVal,
                sortState);

            // Merge passthrough first, then let each facet collector overwrite/remove its own key.
            var selection = new Dictionary<string, List<string>>(passthrough, StringComparer.Ordinal);
            foreach (var collect in collectors)
            {
                collect(selection);
            }

            var frozen = selection.ToDictionary(
                kvp => kvp.Key,
                kvp => (IReadOnlyList<string>)kvp.Value.ToList(),
                StringComparer.Ordinal);
            _ = ApplyAsync(result, frozen, onApplied, dismissAsync);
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

    private static void AddSectionDivider(MobileSheetHost host)
    {
        var divider = new BoxView { HeightRequest = 1 };
        divider.SetDynamicResource(BoxView.ColorProperty, ThemeTokenKeys.Hairline);
        divider.Margin = new Thickness(0, 10, 0, 10);
        host.BodyStack.Children.Add(divider);
    }

    private static void BuildChoiceFacet(
        MobileSheetHost host,
        FilterFacetSpec facet,
        IReadOnlyDictionary<string, List<string>> passthrough,
        List<Action<Dictionary<string, List<string>>>> collectors,
        List<Action> clearers,
        IHapticService? haptics)
    {
        var facetKey = facet.Key.ToString();
        var selected = passthrough.TryGetValue(facetKey, out var stored)
            ? new HashSet<string>(stored, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        var chips = new FlexLayout { Direction = FlexDirection.Row, Wrap = FlexWrap.Wrap };
        var cells = new List<(Border Chip, Label Caption, FilterFacetOption Option)>();
        foreach (var option in facet.Options)
        {
            var optionValue = option.Value.ToString();
            var (chip, caption) = BuildFacetChip(option.LabelAr.Value, selected.Contains(optionValue));
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                if (!selected.Remove(optionValue))
                {
                    selected.Add(optionValue);
                }

                var on = selected.Contains(optionValue);
                PaintFacetChip(chip, caption, on);
                haptics?.Selection();
            };
            chip.GestureRecognizers.Add(tap);
            SemanticProperties.SetDescription(chip, option.LabelAr.Value);
            cells.Add((chip, caption, option));
            chips.Children.Add(chip);
        }

        collectors.Add(target =>
        {
            var chosen = facet.Options
                .Select(static o => o.Value.ToString())
                .Where(selected.Contains)
                .ToList();
            if (chosen.Count > 0)
            {
                target[facetKey] = chosen;
            }
            else
            {
                target.Remove(facetKey);
            }
        });
        clearers.Add(() =>
        {
            selected.Clear();
            foreach (var (chip, caption, _) in cells)
            {
                PaintFacetChip(chip, caption, pressed: false);
            }
        });

        var group = new VerticalStackLayout { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        group.Children.Add(BuildFacetCaption(facet.LabelAr.Value));
        group.Children.Add(chips);
        host.BodyStack.Children.Add(group);
    }

    private static void BuildRangeFacet(
        MobileSheetHost host,
        FilterFacetSpec facet,
        IReadOnlyDictionary<string, List<string>> passthrough,
        List<Action<Dictionary<string, List<string>>>> collectors,
        List<Action> clearers)
    {
        var facetKey = facet.Key.ToString();
        var parsed = passthrough.TryGetValue(facetKey, out var stored) ? stored : [];
        var initialMin = parsed.Count > 0 ? parsed[0] : string.Empty;
        var initialMax = parsed.Count > 1 ? parsed[1] : string.Empty;

        var minField = new AppInputField
        {
            Label = $"{facet.LabelAr.Value} — الدنيا",
            Placeholder = facet.MinDefault?.Value ?? string.Empty,
            Text = initialMin,
            Keyboard = Keyboard.Numeric,
            ReturnType = ReturnType.Next,
            IsClearable = true,
            FlowDirection = FlowDirection.LeftToRight,
        };

        var maxField = new AppInputField
        {
            Label = $"{facet.LabelAr.Value} — القصوى",
            Placeholder = facet.MaxDefault?.Value ?? string.Empty,
            Text = initialMax,
            Keyboard = Keyboard.Numeric,
            ReturnType = ReturnType.Done,
            IsClearable = true,
            FlowDirection = FlowDirection.LeftToRight,
        };
        minField.NextFocusTarget = maxField;

        var row = new Grid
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
        row.Children.Add(minField);
        row.Children.Add(maxField);

        var group = new VerticalStackLayout { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        group.Children.Add(BuildFacetCaption(facet.LabelAr.Value));
        group.Children.Add(row);
        host.BodyStack.Children.Add(group);

        collectors.Add(target =>
        {
            var min = NormalizeDigits(minField.Text);
            var max = NormalizeDigits(maxField.Text);
            if (min.Length == 0 && max.Length == 0)
            {
                // Both bounds blank → the facet is unset; a one-sided band is not the site's
                // grammar, so a partial band is dropped rather than guessed at.
                target.Remove(facetKey);
                return;
            }

            target[facetKey] = [min, max];
        });
        clearers.Add(() =>
        {
            minField.Text = string.Empty;
            maxField.Text = string.Empty;
        });
    }

    private static View BuildSortChips(FeedSortMode current, Action<FeedSortMode> onPicked)
    {
        var wrap = new FlexLayout { Direction = FlexDirection.Row, Wrap = FlexWrap.Wrap };
        var cells = new List<(Border Chip, Label Caption, FeedSortMode Mode)>();
        var options = new (FeedSortMode Mode, string Label)[]
        {
            (FeedSortMode.Recent, "الأحدث اكتشافاً"),
            (FeedSortMode.BudgetDesc, "الأعلى ميزانية"),
            (FeedSortMode.ProposalsAsc, "الأقل عروضاً"),
        };

        foreach (var (mode, label) in options)
        {
            var (chip, caption) = BuildFacetChip(label, mode == current);
            var picked = mode;
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                onPicked(picked);
                foreach (var (otherChip, otherCaption, otherMode) in cells)
                {
                    PaintFacetChip(otherChip, otherCaption, otherMode == picked);
                }
            };
            chip.GestureRecognizers.Add(tap);
            SemanticProperties.SetDescription(chip, label);
            cells.Add((chip, caption, mode));
            wrap.Children.Add(chip);
        }

        return wrap;
    }

    private static (Border Chip, Label Caption) BuildFacetChip(string label, bool selected)
    {
        var caption = new Label
        {
            Text = label,
            FontFamily = "TajawalMedium",
            FontSize = 12,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
        };
        var chip = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Padding = new Thickness(13, 6),
            MinimumHeightRequest = 38,
            Content = caption,
        };
        PaintFacetChip(chip, caption, selected);
        return (chip, caption);
    }

    private static void PaintFacetChip(Border chip, Label caption, bool pressed)
    {
        if (pressed)
        {
            chip.SetDynamicResource(VisualElement.BackgroundColorProperty, ThemeTokenKeys.BrandSoft);
            chip.SetDynamicResource(Border.StrokeProperty, ThemeTokenKeys.BrandBrush);
            caption.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.BrandInk);
        }
        else
        {
            chip.SetDynamicResource(VisualElement.BackgroundColorProperty, ThemeTokenKeys.SurfaceElevated);
            chip.SetDynamicResource(Border.StrokeProperty, ThemeTokenKeys.HairlineBrush);
            caption.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.TextSecondaryStrong);
        }
    }

    private static Label BuildFacetCaption(string text)
    {
        var caption = new Label
        {
            Text = text,
            FontFamily = "TajawalMedium",
            FontSize = 12,
        };
        caption.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.TextMuted);
        return caption;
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
        row.Tapped += (_, _) => toggle.Toggle();
        return row;
    }

    private static string NormalizeDigits(string? raw) =>
        TextNormalization.ToAsciiDigits(PlainString.From(raw ?? string.Empty)).Value.Trim();

    private static async Task ApplyAsync(
        ProjectFilterResult result,
        IReadOnlyDictionary<string, IReadOnlyList<string>> selection,
        Func<ProjectFilterResult, IReadOnlyDictionary<string, IReadOnlyList<string>>, Task> onApplied,
        Func<Task> dismissAsync)
    {
        await dismissAsync();
        await onApplied(result, selection);
    }

    private static bool TryParseOptionalNonNegativeDecimal(string? raw, out NonNegativeDecimal? value)
    {
        var normalized = NormalizeDigits(raw);
        if (normalized.Length == 0)
        {
            value = null;
            return true;
        }

        if (decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)
            && NonNegativeDecimal.TryFrom(PlainDecimal.From(parsed), out var typed))
        {
            value = typed;
            return true;
        }

        value = null;
        return false;
    }
}
