using MostaqlK.Features.Design;
using MostaqlK.Features.Chrome;
using MostaqlK.UI.DesignSystem.Tokens;
using Shell = Microsoft.Maui.Controls.Shell;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;

namespace MostaqlK.Features.V4Screens;

/// <summary>
/// <c>search.html</c> parity: active-query strip, keywords field, skill chips, budget range,
/// and an apply action that returns to the projects feed. Rendered inside the shared
/// <see cref="TabScaffold"/> chrome like the mockup's <c>#view-search</c> tab view.
/// </summary>
public sealed class SearchPage : ContentPage
{
    private readonly Entry _keywords;
    private readonly Label _activeQuery;
    private readonly List<SkillChip> _chips = [];
    private readonly Entry _minBudget;
    private readonly Entry _maxBudget;

    public SearchPage()
    {
        Title = string.Empty;
        BackgroundColor = V4.BgApp;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);

        _activeQuery = new Label
        {
            FontFamily = V4.FontBold,
            FontSize = 12.5,
            TextColor = V4.Ink1,
            VerticalOptions = LayoutOptions.Center,
        };

        var queryStrip = new Border
        {
            BackgroundColor = V4.Surface,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = V4Kit.CardRadius },
            Padding = new Thickness(14, 12),
            Content = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                Children =
                {
                    new HorizontalStackLayout
                    {
                        Spacing = 6,
                        Children =
                        {
                            new FaIcon { Icon = FaGlyph.Filter, FontSize = 11, TextColor = V4.Ink3, VerticalOptions = LayoutOptions.Center },
                            new Label { Text = "الاستعلام النشط:", FontFamily = V4.FontRegular, FontSize = 12.5, TextColor = V4.Ink3, VerticalOptions = LayoutOptions.Center },
                        },
                    },
                    _activeQuery,
                },
            },
        };
        Grid.SetColumn(_activeQuery, 1);

        _keywords = new Entry
        {
            Placeholder = "مثال: تطبيق، متجر، React، تصميم...",
            FontFamily = V4.FontRegular,
            FontSize = 13,
            TextColor = V4.Ink1,
            PlaceholderColor = V4.Ink3,
            BackgroundColor = Colors.Transparent,
            // .v4-input totals ~34dp (8+8 padding + ~18dp text); the stock Entry is ~44dp.
            HeightRequest = 18, VerticalTextAlignment = TextAlignment.Center,
        };
        var keywordsFrame = V4Kit.InputFrame(_keywords, height: 34);

        var skillsLabel = V4Kit.FieldLabel("المهارات المطلوبة");
        var skillsWrap = new FlexLayout { Wrap = FlexWrap.Wrap };
        foreach (var skill in new[] { "تصميم واجهات", "Flutter", "React", "Python", "PHP", "متاجر إلكترونية" })
        {
            var chip = new SkillChip(skill) { Margin = new Thickness(0, 0, 7, 7) };
            _chips.Add(chip);
            skillsWrap.Children.Add(chip);
        }
        // Each field group is label + control; .field-label's own margin-bottom:6 is the
        // intra-group gap, so the wrapper spacing must be 0 (6 + 6 would double it).
        var skillsGroup = new VerticalStackLayout { Spacing = 0, Children = { skillsLabel, skillsWrap } };

        _minBudget = new Entry { Placeholder = "500", Keyboard = Keyboard.Numeric, FontFamily = V4.FontRegular, FontSize = 13, TextColor = V4.Ink1, PlaceholderColor = V4.Ink3, BackgroundColor = Colors.Transparent, HeightRequest = 18, VerticalTextAlignment = TextAlignment.Center };
        _maxBudget = new Entry { Placeholder = "5000", Keyboard = Keyboard.Numeric, FontFamily = V4.FontRegular, FontSize = 13, TextColor = V4.Ink1, PlaceholderColor = V4.Ink3, BackgroundColor = Colors.Transparent, HeightRequest = 18, VerticalTextAlignment = TextAlignment.Center };

        var formCard = V4Kit.Card();
        formCard.Padding = new Thickness(15);
        formCard.Content = new VerticalStackLayout
        {
            Spacing = 14,
            Children =
            {
                new VerticalStackLayout { Spacing = 0, Children = { V4Kit.FieldLabel("كلمات البحث"), keywordsFrame } },
                skillsGroup,
                // .grid-2 renders min-left/max-right (LTR reading order for the numbers).
                new Grid
                {
                    FlowDirection = FlowDirection.LeftToRight,
                    ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
                    ColumnSpacing = 10,
                    Children =
                    {
                        new VerticalStackLayout { Spacing = 0, Children = { V4Kit.FieldLabel("الميزانية الدنيا"), V4Kit.InputFrame(_minBudget, height: 34) } },
                        new VerticalStackLayout { Spacing = 0, Children = { V4Kit.FieldLabel("الميزانية القصوى"), V4Kit.InputFrame(_maxBudget, height: 34) } },
                    },
                },
            },
        };
        Grid.SetColumn(formCard, 0);

        var apply = V4Kit.PrimaryButton("تطبيق والانتقال للمشاريع", FaGlyph.MagnifyingGlass, ApplySearch);
        // .form-pad — uniform 14px padding, 14px gaps.
        var pad = new VerticalStackLayout
        {
            Spacing = 14,
            Padding = new Thickness(14),
            Children = { queryStrip, formCard, apply },
        };
        var scroll = new ScrollView { Content = pad };

        Content = new TabScaffold { Body = scroll };
    }

    private sealed class SkillChip : Border
    {
        public string Skill { get; }
        public bool Pressed { get; private set; }

        public SkillChip(string skill)
        {
            Skill = skill;
            HorizontalOptions = LayoutOptions.Start;
            StrokeShape = new RoundRectangle { CornerRadius = 9 };
            Padding = new Thickness(12, 6);
            Content = new Label
            {
                Text = skill,
                FontFamily = V4.FontBold,
                FontSize = 12,
                TextColor = V4.Ink2,
            };
            Apply();
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => { Pressed = !Pressed; Apply(); };
            GestureRecognizers.Add(tap);
        }

        private void Apply()
        {
            BackgroundColor = Pressed ? V4.BrandSoft : V4.Surface;
            Stroke = Pressed ? V4.Brand : V4.Line;
            StrokeThickness = 1;
            ((Label)Content!).TextColor = Pressed ? V4.BrandInk : V4.Ink2;
        }
    }

    private void ApplySearch()
    {
        var pressed = _chips.Where(c => c.Pressed).Select(c => c.Skill).ToList();
        var kw = _keywords.Text?.Trim() ?? string.Empty;
        var label = kw.Length > 0 ? kw : pressed.Count > 0 ? string.Join(" + ", pressed) : "كل المشاريع";
        _activeQuery.Text = label;
        _ = Shell.Current?.GoToAsync("//MainWindowPage");
    }
}
