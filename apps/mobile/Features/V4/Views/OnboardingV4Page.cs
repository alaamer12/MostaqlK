using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using MostaqlK.Core.Navigation;
using MostaqlK.Features.Chrome;
using MostaqlK.Features.Design;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.Tokens;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.V4Screens;

/// <summary>
/// <c>onboarding.html</c> parity: the 6-step first-run wizard — skip/dots top strip, step stage
/// (badge · «الخطوة N من 6» · title with accent word · desc · art tile), step-5 platform picker
/// row + interest chips + platform sheet, and the bottom back/next bar. Completing step 6 lands
/// on the done screen («تم الإعداد بنجاح») whose CTAs route to profile-edit / home.
/// </summary>
[QueryProperty(nameof(StepParam), "step")]
public sealed class OnboardingV4Page : ContentPage
{
    private const int Total = 6;

    private sealed record PlatformDef(string Id, string Name, string Tile, string Color, string On, string Domain, string? Banner);
    private sealed record InterestDef(string Key, string Name);

    private static readonly PlatformDef[] Platforms =
    [
        new("mostaql", "مستقل", "م", "#2386C8", "#FFFFFF", "mostaql.com", "banner_mostaql.png"),
        new("nafezly", "نفذلي", "ن", "#FFA200", "#3A2A00", "nafezly.com", "banner_nafezly.png"),
        new("upwork", "أب ورك", "U", "#14A800", "#FFFFFF", "upwork.com", null),
        new("harifa", "الحريفة", "ح", "#7C3AED", "#FFFFFF", "harifa.com", null),
    ];

    private static readonly InterestDef[] Interests =
    [
        new("development", "برمجة"), new("design", "تصميم"), new("writing", "كتابة وترجمة"),
        new("business", "أعمال واستشارات"), new("marketing", "تسويق"), new("training", "تدريب"),
    ];

    private sealed record StepDef(string? Badge, (string Pre, string Acc, string Post)[] Title, string Desc, string? Art, bool Centered);

    private static readonly StepDef[] Steps =
    [
        new("فحص مستمر", [("نرصد مشاريع المنصات ", "لحظة نشرها", "")],
            "يتفحص التطبيق منصّاتك المختارة بشكل دوري من الخلفية، فتصلك المشاريع الجديدة قبل أن يسبقك إليها أحد — دون أي تدخل منك.",
            "step1.png", false),
        new("تنبيهات فورية", [("تنبيهات ", "فورية", " عند وصول الجديد")],
            "عند اكتشاف مشروع يطابق اهتماماتك يصلك إشعار فوري — نظامك، في وقتك، بلا بريد مزعج.",
            "step2.png", false),
        new("أرشيف محلي", [("أرشيفك ", "المحلي", " يبقى معك")],
            "نحفظ تفاصيل المشاريع على جهازك، فتصفح سجلًا كاملًا بلا اتصال — لا يتغير ولا يُحذف من طرف آخر.",
            "step3.png", false),
        new("بحث ذكي", [("ابحث ", "بذكاء", " عن الفرص المناسبة")],
            "تصفّ المشاريع بمحرّك تصفية يبحث في العنوان والوصف والمهارات معًا، لترى الفرص الأقرب لك أولًا.",
            "step4.png", false),
        new("المنصات والاهتمامات", [("أي المنصات ", "تراقب؟", "")],
            "شغّل كل منصة تريد رصد مشاريعها، وحدّد مجالات اهتمامك — الفحص والتنبيهات ستعمل على ما يطابقها.",
            null, false),
        new(null, [("جاهز؟ ", "لنبدأ الرصد", "")],
            "كل شيء جاهز. الرصد والتنبيهات تعمل على المنصات والمجالات التي اخترتها.",
            "step5.png", true),
    ];

    private readonly List<PlatformDef> _platforms = [.. Platforms];
    private readonly List<InterestDef> _interests = [];
    private readonly List<View> _dots = [];
    private readonly VerticalStackLayout _stageHost = new();
    private readonly Border _backBtn;
    private readonly Border _nextBtn;
    private readonly Label _nextLabel;
    private Border? _pfRow;
    private Label? _pfCount;
    private HorizontalStackLayout? _pfStack;
    private Label? _intCount;
    private FlexLayout? _intChips;
    private readonly Grid _donePanel;
    private HorizontalStackLayout? _doneChips;
    private Label? _doneLede;
    private readonly V4Sheet _pfSheet;
    private int _step;
    private bool _done;
    private bool _built;

    public string StepParam { get; set; } = string.Empty;

    public OnboardingV4Page()
    {
        Title = string.Empty;
        BackgroundColor = V4.BgApp;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
#if ANDROID
        ParityChrome.Apply(this);
#endif

        var top = BuildTop();
        var (foot, backBtn, nextBtn, nextLabel) = BuildFoot();
        _backBtn = backBtn;
        _nextBtn = nextBtn;
        _nextLabel = nextLabel;
        _donePanel = BuildDone();

        var stageScroll = new ScrollView { Content = _stageHost };

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto),
            },
            Children = { top, stageScroll, foot, _donePanel },
        };
        Microsoft.Maui.Controls.Grid.SetRow(stageScroll, 1);
        Microsoft.Maui.Controls.Grid.SetRow(foot, 2);
        Microsoft.Maui.Controls.Grid.SetRow(_donePanel, 1);
        Microsoft.Maui.Controls.Grid.SetRowSpan(_donePanel, 2);
        _donePanel.IsVisible = false;
        Content = root;

        // Platform picker sheet.
        _pfSheet = new V4Sheet { Title = "المنصات" };
        foreach (var p in Platforms)
        {
            _pfSheet.BodyStack.Children.Add(BuildPfItem(p));
        }
        _pfSheet.BodyStack.Children.Add(new Label
        {
            Text = "فعّل كل منصة تريد رصد مشاريعها — الفحص والتنبيهات تعمل على المختار فقط. يمكنك تغييرها لاحقًا من الإعدادات.",
            FontFamily = V4.FontRegular,
            FontSize = 11,
            TextColor = V4.Ink3,
            LineHeight = 1.7,
            Padding = new Thickness(16, 10, 16, 4),
        });
        var doneBtn = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            BackgroundColor = V4.Surface,
            Stroke = V4.Line,
            StrokeThickness = 1,
            Padding = new Thickness(14, 11),
            Content = new Label { Text = "تم", FontFamily = V4.FontExtraBold, FontSize = 13, TextColor = V4.BrandInk, HorizontalTextAlignment = TextAlignment.Center },
        };
        var doneTap = new TapGestureRecognizer();
        doneTap.Tapped += (_, _) => _pfSheet.Close();
        doneBtn.GestureRecognizers.Add(doneTap);
        var footer = new Grid { Padding = new Thickness(14, 8, 14, 14) };
        footer.Children.Add(doneBtn);
        _pfSheet.SetFooter(footer);
        ((Grid)Content!).Children.Add(_pfSheet);
        Microsoft.Maui.Controls.Grid.SetRowSpan(_pfSheet, 3);
    }

    private string CountText => $"{_platforms.Count} مفعّلة";

    protected override void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        if (_built)
        {
            return;
        }
        _built = true;

        // ?step=N (1..6) or parity-state "stepN" jumps straight to a step,
        // matching the mockup URL contract (?step= / onboarding--stepN baselines).
        var stepSource = !string.IsNullOrEmpty(StepParam) ? StepParam : MobileStartupNavigation.ParityState;
        if (stepSource is not null
            && stepSource.StartsWith("step", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(stepSource[4..], out var n)
            && n is >= 1 and <= Total)
        {
            _step = n - 1;
        }
        else if (int.TryParse(StepParam, out var plain) && plain is >= 1 and <= Total)
        {
            _step = plain - 1;
        }
        BuildSteps();
        Render();
    }

    // ---------- chrome ----------

    private Grid BuildTop()
    {
        var skip = new Label
        {
            Text = "تخطي",
            FontFamily = V4.FontExtraBold,
            FontSize = 12.5,
            TextColor = V4.Ink3,
            Padding = new Thickness(4, 8),
            VerticalOptions = LayoutOptions.Center,
        };
        var skipTap = new TapGestureRecognizer();
        skipTap.Tapped += (_, _) =>
        {
            // Mockup: «تخطي» resets selections to defaults, then completes.
            _platforms.Clear();
            _platforms.AddRange(Platforms);
            _interests.Clear();
            RenderPfRow();
            RenderIntChips();
            Complete();
        };
        skip.GestureRecognizers.Add(skipTap);

        var dotsHost = new HorizontalStackLayout
        {
            Spacing = 7,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        for (var i = 0; i < Total; i++)
        {
            var idx = i;
            var dot = new Border
            {
                WidthRequest = 6,
                HeightRequest = 6,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                BackgroundColor = V4.Line,
                VerticalOptions = LayoutOptions.Center,
            };
            var dotTap = new TapGestureRecognizer();
            dotTap.Tapped += (_, _) => GoTo(idx);
            dot.GestureRecognizers.Add(dotTap);
            _dots.Add(dot);
            dotsHost.Children.Add(dot);
        }

        var top = new Grid
        {
            BackgroundColor = V4.BgApp,
            Padding = new Thickness(16, 14, 16, 4),
            MinimumHeightRequest = 52,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            Children = { skip, dotsHost },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(dotsHost, 1);
        return top;
    }

    private (Grid Foot, Border Back, Border Next, Label NextLabel) BuildFoot()
    {
        var back = new Border
        {
            WidthRequest = 46,
            HeightRequest = 46,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            BackgroundColor = V4.Surface2,
            Content = new FaIcon { Icon = FaGlyph.ArrowRight, FontSize = 14, TextColor = V4.Ink1 },
        };
        var backTap = new TapGestureRecognizer();
        backTap.Tapped += (_, _) => GoTo(_step - 1);
        back.GestureRecognizers.Add(backTap);

        var nextLabel = new Label
        {
            Text = "التالي",
            FontFamily = V4.FontExtraBold,
            FontSize = 14.5,
            TextColor = V4.BrandOn,
        };
        var nextInner = new HorizontalStackLayout
        {
            Spacing = 9,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                nextLabel,
                new FaIcon { Icon = FaGlyph.ArrowLeft, FontSize = 11, TextColor = V4.BrandOn, VerticalOptions = LayoutOptions.Center },
            },
        };
        var next = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            BackgroundColor = V4.Brand,
            Padding = new Thickness(18, 0),
            HeightRequest = 50,
            Shadow = new Shadow
            {
                Brush = V4.Soft(V4.Brand, 0.32),
                Offset = new Point(0, 6),
                Radius = 18,
            },
            Content = nextInner,
        };
        var nextTap = new TapGestureRecognizer();
        nextTap.Tapped += (_, _) =>
        {
            if (_step == Total - 1)
            {
                Complete();
            }
            else
            {
                GoTo(_step + 1);
            }
        };
        next.GestureRecognizers.Add(nextTap);

        var foot = new Grid
        {
            BackgroundColor = V4.Surface,
            Padding = new Thickness(18, 12, 18, 14),
            ColumnSpacing = 10,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            Children = { back, next },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(next, 1);
        var footLine = new BoxView { HeightRequest = 1, Color = V4.Line, VerticalOptions = LayoutOptions.Start };
        Microsoft.Maui.Controls.Grid.SetColumnSpan(footLine, 2);
        foot.Children.Add(footLine);
        return (foot, back, next, nextLabel);
    }

    // ---------- steps ----------

    private void BuildSteps()
    {
        _stageHost.Children.Clear();
        for (var i = 0; i < Total; i++)
        {
            var stepView = BuildStep(i);
            stepView.IsVisible = i == _step;
            _stageHost.Children.Add(stepView);
        }
        // Step-5 choices live outside the step panels (always built once).
        RenderPfRow();
        RenderIntChips();
    }

    private View BuildStep(int index)
    {
        var def = Steps[index];
        var step = new VerticalStackLayout
        {
            Spacing = 14,
            Padding = new Thickness(22, 8, 22, 12),
        };

        // .ob-stepcount — «الخطوة N من 6» with 22px rules on both sides (centered on last step).
        var countRow = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = def.Centered ? LayoutOptions.Center : LayoutOptions.Start,
        };
        countRow.Children.Add(new BoxView { WidthRequest = 22, HeightRequest = 1, Color = V4.Line, VerticalOptions = LayoutOptions.Center });
        var countText = new Label
        {
            FontFamily = V4.FontExtraBold,
            FontSize = 11,
            TextColor = V4.Ink3,
            CharacterSpacing = 0.4,
        };
        var countFormatted = new FormattedString();
        countFormatted.Spans.Add(new Span { Text = "الخطوة " });
        countFormatted.Spans.Add(new Span { Text = (index + 1).ToString(), TextColor = V4.BrandInk });
        countFormatted.Spans.Add(new Span { Text = $" من {Total}" });
        countText.FormattedText = countFormatted;
        countRow.Children.Add(countText);
        countRow.Children.Add(new BoxView { WidthRequest = 22, HeightRequest = 1, Color = V4.Line, VerticalOptions = LayoutOptions.Center });
        step.Children.Add(countRow);

        if (def.Badge is { } badge)
        {
            step.Children.Add(new Border
            {
                BackgroundColor = V4.BrandSoft,
                Stroke = V4.Soft(V4.Brand, 0.22),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                Padding = new Thickness(12, 5),
                HorizontalOptions = LayoutOptions.Start,
                Content = new HorizontalStackLayout
                {
                    Spacing = 7,
                    Children =
                    {
                        new Border
                        {
                            WidthRequest = 12,
                            HeightRequest = 12,
                            Stroke = V4.Soft(V4.Brand, 0.18),
                            StrokeThickness = 3,
                            StrokeShape = new RoundRectangle { CornerRadius = 6 },
                            BackgroundColor = Colors.Transparent,
                            HorizontalOptions = LayoutOptions.Center,
                            VerticalOptions = LayoutOptions.Center,
                            Content = new Border
                            {
                                WidthRequest = 6,
                                HeightRequest = 6,
                                BackgroundColor = V4.Brand,
                                StrokeThickness = 0,
                                StrokeShape = new RoundRectangle { CornerRadius = 3 },
                                HorizontalOptions = LayoutOptions.Center,
                                VerticalOptions = LayoutOptions.Center,
                            },
                        },
                        new Label { Text = badge, FontFamily = V4.FontExtraBold, FontSize = 11, TextColor = V4.BrandInk, VerticalOptions = LayoutOptions.Center },
                    },
                },
            });
        }

        // .ob-title 26px/800 lh1.55 — accent word in brand-ink.
        var title = new Label
        {
            FontFamily = V4.FontExtraBold,
            FontSize = 26,
            LineHeight = 1.55,
            TextColor = V4.Ink1,
            HorizontalTextAlignment = def.Centered ? TextAlignment.Center : TextAlignment.Start,
        };
        var formatted = new FormattedString();
        foreach (var (pre, acc, post) in def.Title)
        {
            formatted.Spans.Add(new Span { Text = pre });
            formatted.Spans.Add(new Span { Text = acc, TextColor = V4.BrandInk });
            formatted.Spans.Add(new Span { Text = post });
        }
        title.FormattedText = formatted;
        step.Children.Add(title);

        step.Children.Add(new Label
        {
            Text = def.Desc,
            FontFamily = V4.FontRegular,
            FontSize = 14,
            LineHeight = 2,
            TextColor = V4.Ink2,
            WidthRequest = 310,
            HorizontalTextAlignment = def.Centered ? TextAlignment.Center : TextAlignment.Start,
            HorizontalOptions = def.Centered ? LayoutOptions.Center : LayoutOptions.Start,
        });

        if (index == 4)
        {
            step.Children.Add(BuildPlatformSection());
        }
        else if (def.Art is { } art)
        {
            var artBox = new Border
            {
                Background = new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop { Color = V4.Surface2, Offset = 0f },
                        new GradientStop { Color = V4.Surface, Offset = 1f },
                    },
                    new Point(0.3, 0), new Point(0.7, 1)),
                Stroke = V4.Line,
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 20 },
                Padding = new Thickness(0),
                Margin = new Thickness(0, 4, 0, 0),
                Content = new Image
                {
                    Source = art,
                    Aspect = Aspect.AspectFill,
                },
            };
            // .ob-art { aspect-ratio:1/1; max-height:340px } — square, capped at 340.
            artBox.SizeChanged += (_, _) =>
            {
                var side = Math.Min(artBox.Width, 340);
                if (Math.Abs(artBox.HeightRequest - side) > 0.5)
                {
                    artBox.HeightRequest = side;
                }
            };
            step.Children.Add(artBox);
        }
        return step;
    }

    private View BuildPlatformSection()
    {
        var section = new VerticalStackLayout { Spacing = 14 };

        // .ob-pf-row — summary row opening the platform sheet.
        _pfStack = new HorizontalStackLayout();
        var pfText = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
        pfText.Children.Add(new Label { Text = "المنصات", FontFamily = V4.FontExtraBold, FontSize = 13.5, TextColor = V4.Ink1 });
        _pfCount = new Label { FontFamily = V4.FontMedium, FontSize = 11, TextColor = V4.Ink3 };
        pfText.Children.Add(_pfCount);
        var chevron = new FaIcon { Icon = FaGlyph.ChevronLeft, FontSize = 12, TextColor = V4.Ink3, VerticalOptions = LayoutOptions.Center };
        _pfRow = new Border
        {
            BackgroundColor = V4.Surface,
            Stroke = V4.Line,
            StrokeThickness = 1.5,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(14, 13),
            Content = new Grid
            {
                ColumnSpacing = 12,
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                },
                Children =
                {
                    _pfStack,
                    pfText,
                    chevron,
                },
            },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(pfText, 1);
        Microsoft.Maui.Controls.Grid.SetColumn(chevron, 2);
        var pfTap = new TapGestureRecognizer();
        pfTap.Tapped += (_, _) => _pfSheet.Open();
        _pfRow.GestureRecognizers.Add(pfTap);
        section.Children.Add(_pfRow);

        // «مجالات الاهتمام» group label + chips.
        var groupRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            Margin = new Thickness(0, 8, 0, 0),
            Children =
            {
                new Label { Text = "مجالات الاهتمام", FontFamily = V4.FontExtraBold, FontSize = 12, TextColor = V4.Ink2, VerticalOptions = LayoutOptions.Center },
            },
        };
        _intCount = new Label { FontFamily = V4.FontMedium, FontSize = 10.5, TextColor = V4.Ink3, VerticalOptions = LayoutOptions.Center };
        Microsoft.Maui.Controls.Grid.SetColumn(_intCount, 1);
        groupRow.Children.Add(_intCount);
        section.Children.Add(groupRow);

        _intChips = new FlexLayout { Wrap = FlexWrap.Wrap };
        section.Children.Add(_intChips);

        section.Children.Add(new Label
        {
            Text = "بدون اختيار اهتمامات تُعرض كل المجالات — يمكنك تغييرها لاحقًا من شاشة البحث.",
            FontFamily = V4.FontRegular,
            FontSize = 11,
            TextColor = V4.Ink3,
            LineHeight = 1.7,
        });
        return section;
    }

    private View BuildPfItem(PlatformDef p)
    {
        var row = new Grid
        {
            ColumnSpacing = 12,
            Padding = new Thickness(12, 11),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        var thumb = new Border
        {
            WidthRequest = 46,
            HeightRequest = 46,
            BackgroundColor = V4.Surface2,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Content = p.Banner is { } banner
                ? (View)new Image { Source = banner, Aspect = Aspect.AspectFill }
                : new Label
                {
                    Text = p.Tile,
                    FontFamily = V4.FontBlack,
                    FontSize = 16,
                    TextColor = Color.FromArgb(p.On),
                    BackgroundColor = Color.FromArgb(p.Color),
                    HorizontalTextAlignment = TextAlignment.Center,
                    VerticalTextAlignment = TextAlignment.Center,
                },
        };
        var texts = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
        texts.Children.Add(new Label { Text = p.Name, FontFamily = V4.FontExtraBold, FontSize = 14, TextColor = V4.Ink1 });
        texts.Children.Add(new Label
        {
            Text = $"{p.Domain} · {(IsPlatformOn(p.Id) ? "قيد المراقبة" : "غير مرقّبة")}",
            FontFamily = V4.FontMedium,
            FontSize = 10.5,
            TextColor = V4.Ink3,
        });
        var check = new Border
        {
            WidthRequest = 24,
            HeightRequest = 24,
            Stroke = V4.Line,
            StrokeThickness = 1.5,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            BackgroundColor = Colors.Transparent,
            Content = new FaIcon { Icon = FaGlyph.Check, FontSize = 10, TextColor = V4.BrandOn, IsVisible = false },
        };
        void Sync()
        {
            var on = IsPlatformOn(p.Id);
            check.BackgroundColor = on ? V4.Brand : Colors.Transparent;
            check.Stroke = on ? V4.Brand : V4.Line;
            if (check.Content is FaIcon ic)
            {
                ic.IsVisible = on;
            }
            if (texts.Children[0] is Label nameLabel)
            {
                nameLabel.TextColor = on ? V4.BrandInk : V4.Ink1;
            }
            if (texts.Children[1] is Label subLabel)
            {
                subLabel.Text = $"{p.Domain} · {(on ? "قيد المراقبة" : "غير مرقّبة")}";
            }
        }
        Sync();
        row.Children.Add(thumb);
        Microsoft.Maui.Controls.Grid.SetColumn(texts, 1);
        row.Children.Add(texts);
        Microsoft.Maui.Controls.Grid.SetColumn(check, 2);
        row.Children.Add(check);
        var direct = new TapGestureRecognizer();
        direct.Tapped += (_, _) =>
        {
            var on = IsPlatformOn(p.Id);
            if (on && _platforms.Count == 1)
            {
                ShowToast("يجب إبقاء منصة واحدة مفعّلة على الأقل");
                return;
            }
            if (on)
            {
                _platforms.RemoveAll(x => x.Id == p.Id);
            }
            else
            {
                _platforms.Add(p);
            }
            Sync();
            RenderPfRow();
            OnPropertyChanged(nameof(CountText));
        };
        row.GestureRecognizers.Add(direct);
        return row;
    }

    private bool IsPlatformOn(string id) => _platforms.Any(p => p.Id == id);

    private void RenderPfRow()
    {
        if (_pfStack is null || _pfCount is null)
        {
            return;
        }
        _pfStack.Children.Clear();
        foreach (var p in _platforms.Take(3))
        {
            if (p.Banner is { } banner)
            {
                _pfStack.Children.Add(new Border
                {
                    WidthRequest = 30,
                    HeightRequest = 30,
                    BackgroundColor = V4.Surface2,
                    Stroke = V4.Surface,
                    StrokeThickness = 2,
                    StrokeShape = new RoundRectangle { CornerRadius = 9 },
                    Content = new Image { Source = banner, Aspect = Aspect.AspectFill },
                    Margin = new Thickness(0, 0, -8, 0),
                });
            }
            else
            {
                _pfStack.Children.Add(new Border
                {
                    WidthRequest = 30,
                    HeightRequest = 30,
                    BackgroundColor = Color.FromArgb(p.Color),
                    Stroke = V4.Surface,
                    StrokeThickness = 2,
                    StrokeShape = new RoundRectangle { CornerRadius = 9 },
                    Content = new Label
                    {
                        Text = p.Tile,
                        FontFamily = V4.FontBlack,
                        FontSize = 12,
                        TextColor = Color.FromArgb(p.On),
                        HorizontalTextAlignment = TextAlignment.Center,
                        VerticalTextAlignment = TextAlignment.Center,
                    },
                    Margin = new Thickness(0, 0, -8, 0),
                });
            }
        }
        // First thumb has no overlap offset.
        if (_pfStack.Children.Count > 0 && _pfStack.Children[0] is Border first)
        {
            first.Margin = new Thickness(0);
        }
        _pfCount.Text = $"{_platforms.Count} من {Platforms.Length} مفعّلة — اضغط للتغيير";
    }

    private void RenderIntChips()
    {
        if (_intChips is null || _intCount is null)
        {
            return;
        }
        _intChips.Children.Clear();
        foreach (var it in Interests)
        {
            var interest = it;
            var on = _interests.Contains(interest);
            var chip = new Border
            {
                HorizontalOptions = LayoutOptions.Start,
                BackgroundColor = on ? V4.BrandSoft : V4.Surface,
                Stroke = on ? V4.Brand : V4.Line,
                StrokeThickness = 1.5,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                Padding = new Thickness(14, 8),
                Content = new Label
                {
                    Text = interest.Name,
                    FontFamily = V4.FontBold,
                    FontSize = 12.5,
                    TextColor = on ? V4.BrandInk : V4.Ink2,
                },
                Margin = new Thickness(0, 0, 8, 8),
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                if (_interests.Contains(interest))
                {
                    _interests.Remove(interest);
                }
                else
                {
                    _interests.Add(interest);
                }
                RenderIntChips();
            };
            chip.GestureRecognizers.Add(tap);
            _intChips.Children.Add(chip);
        }
        _intCount.Text = _interests.Count > 0 ? $"{_interests.Count} مجالات" : "كل المجالات";
    }

    // ---------- done ----------

    private Grid BuildDone()
    {
        _doneLede = new Label
        {
            FontFamily = V4.FontRegular,
            FontSize = 13,
            LineHeight = 1.9,
            TextColor = V4.Ink2,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        _doneChips = new HorizontalStackLayout
        {
            Spacing = 6,
            HorizontalOptions = LayoutOptions.Center,
        };
        var primary = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            BackgroundColor = V4.Brand,
            Padding = new Thickness(16, 13),
            Content = new Label { Text = "إنشاء ملفك الشخصي", FontFamily = V4.FontExtraBold, FontSize = 14, TextColor = V4.BrandOn, HorizontalTextAlignment = TextAlignment.Center },
        };
        var primaryTap = new TapGestureRecognizer();
        primaryTap.Tapped += async (_, _) => await GoToRouteAsync("ProfileEditPage");
        primary.GestureRecognizers.Add(primaryTap);
        var ghost = new Border
        {
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            BackgroundColor = V4.Surface,
            Padding = new Thickness(16, 13),
            Content = new Label { Text = "الانتقال إلى التطبيق", FontFamily = V4.FontExtraBold, FontSize = 14, TextColor = V4.Ink1, HorizontalTextAlignment = TextAlignment.Center },
        };
        var ghostTap = new TapGestureRecognizer();
        ghostTap.Tapped += async (_, _) => await GoToRouteAsync("//MainWindowPage");
        ghost.GestureRecognizers.Add(ghostTap);
        var cta = new VerticalStackLayout { Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        cta.Children.Add(primary);
        cta.Children.Add(ghost);

        return new Grid
        {
            Padding = new Thickness(26, 30, 26, 30),
            Children =
            {
                new VerticalStackLayout
                {
                    Spacing = 14,
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center,
                    Children =
                    {
                        new Border
                        {
                            WidthRequest = 88,
                            HeightRequest = 88,
                            BackgroundColor = V4.BrandSoft,
                            Stroke = V4.Soft(V4.Brand, 0.30),
                            StrokeThickness = 3,
                            StrokeShape = new RoundRectangle { CornerRadius = 44 },
                            Content = new FaIcon { Icon = FaGlyph.Check, FontSize = 34, TextColor = V4.BrandInk },
                        },
                        new Label { Text = "تم الإعداد بنجاح", FontFamily = V4.FontBlack, FontSize = 20, TextColor = V4.Ink1, HorizontalTextAlignment = TextAlignment.Center },
                        _doneLede,
                        _doneChips,
                        cta,
                    },
                },
            },
        };
    }

    // ---------- state ----------

    private void GoTo(int target)
    {
        if (target < 0 || target >= Total || _done)
        {
            return;
        }
        _step = target;
        Render();
    }

    private void Complete()
    {
        _done = true;
        Render();
    }

    private void Render()
    {
        if (Content is not Grid root)
        {
            return;
        }
        // Rows: 0 top, 1 stage, 2 foot — done panel overlays rows 1-2.
        foreach (var child in root.Children)
        {
            if (child is ScrollView sv)
            {
                sv.IsVisible = !_done;
            }
            else if (child is Grid g && !ReferenceEquals(g, _donePanel) && !ReferenceEquals(g, _pfSheet))
            {
                // top strip and foot bar are the Auto-row grids.
                if (Microsoft.Maui.Controls.Grid.GetRow(g) == 0 || Microsoft.Maui.Controls.Grid.GetRow(g) == 2)
                {
                    g.IsVisible = !_done;
                }
            }
        }
        _donePanel.IsVisible = _done;
        if (_done)
        {
            var names = _platforms.Select(p => p.Name).ToList();
            if (_doneLede is not null)
            {
                _doneLede.Text = "سيبدأ الرصد والتنبيهات على " + string.Join("، ", names) +
                    (_interests.Count > 0
                        ? " في مجالات: " + string.Join("، ", _interests.Select(i => i.Name))
                        : " في كل المجالات");
            }
            if (_doneChips is not null)
            {
                _doneChips.Children.Clear();
                foreach (var nm in names)
                {
                    _doneChips.Children.Add(V4Kit.SkillChip(nm));
                }
            }
            return;
        }

        for (var i = 0; i < _stageHost.Children.Count; i++)
        {
            if (_stageHost.Children[i] is VisualElement stepView)
            {
                stepView.IsVisible = i == _step;
            }
        }
        for (var i = 0; i < _dots.Count; i++)
        {
            if (_dots[i] is not Border dot)
            {
                continue;
            }
            if (i == _step)
            {
                dot.WidthRequest = 26;
                dot.BackgroundColor = V4.Brand;
                dot.Stroke = V4.Soft(V4.Brand, 0.14);
                dot.StrokeThickness = 4;
            }
            else
            {
                dot.WidthRequest = 6;
                dot.BackgroundColor = i < _step ? V4.Soft(V4.Brand, 0.45) : V4.Line;
                dot.StrokeThickness = 0;
            }
        }
        _backBtn.IsVisible = true;
        _backBtn.Opacity = _step > 0 ? 1 : 0;
        _nextLabel.Text = _step == Total - 1 ? "ابدأ" : "التالي";
        RenderPfRow();
        RenderIntChips();
    }

    private void ShowToast(string message)
    {
        try
        {
            var toast = new Border
            {
                BackgroundColor = V4.IsDark ? Color.FromArgb("#334155") : Color.FromArgb("#1E293B"),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                Padding = new Thickness(16, 9),
                Content = new Label { Text = message, FontFamily = V4.FontBold, FontSize = 12.5, TextColor = Colors.White },
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.End,
                Margin = new Thickness(0, 0, 0, 110),
            };
            if (Content is Grid root)
            {
                root.Children.Add(toast);
                Microsoft.Maui.Controls.Grid.SetRowSpan(toast, 3);
            }
            _ = toast.FadeTo(1, 120).ContinueWith(async _ =>
            {
                await Task.Delay(1800);
                await toast.FadeTo(0, 200);
                MainThread.BeginInvokeOnMainThread(() => (toast.Parent as Grid)?.Children.Remove(toast));
            });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("OnboardingV4Page.Toast"), ex);
        }
    }

    private static async Task GoToRouteAsync(string route)
    {
        try
        {
            _ = AppRoutes.NavigateAsync(AppRoutePath.From(PlainString.From(route)));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("OnboardingV4Page.GoTo"), ex);
        }
    }
}
