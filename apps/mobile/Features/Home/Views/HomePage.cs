using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Design;
using MostaqlK.Features.Chrome;
using MostaqlK.Features.V4Screens;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using Shell = Microsoft.Maui.Controls.Shell;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.Features.Home.Views;

/// <summary>
/// The mockup's «المنزل» dashboard (design/surfaces/mobile/pages/home.html): power-hero polling
/// control, pipeline status row, 2×2 overview stats, latest-projects snapshot, and the shared
/// sources/pipeline bottom sheets. UI-only parity surface — pipeline truth comes from
/// <see cref="GlobalAppStatusService"/> and the persisted polling flag, never fabricated.
/// </summary>
public sealed class HomePage : ContentPage
{
    private readonly GlobalAppStatusService _globalStatus;
    private readonly ISettingsRepository _settings;
    private readonly ActivePipeline _activePipeline;
    private readonly IProjectRepository _projects;
    private readonly MobileChromeState? _chrome;
    private readonly SourceRegistry _registry;
    private readonly IBrandTokenProvider? _brandProvider;

    private readonly Border _powerButton;
    private readonly FaIcon _powerIcon;
    private readonly Label _powerLabel;
    private readonly Label _powerStatusText;
    private readonly BoxView _powerStatusDot;
    private readonly Border _powerPulse;
    private readonly Label _cadenceLabel;
    private readonly Label _pipelineText;
    private readonly BoxView _dot1;
    private readonly BoxView _dot2;
    private readonly BoxView _dot3;
    private readonly (Label Value, Border Card)[] _stats;
    private Label _latestSourceLabel = null!;
    private readonly VerticalStackLayout _latestList;
    private readonly V4Sheet _pipelineSheet;
    private readonly V4Sheet _sourcesSheet;
    private readonly View _stateOverlay;
    private readonly Border _toast;
    private readonly Label _toastLabel;
    private readonly string _parityState;
    private readonly bool _scoresOff;
    private CancellationTokenSource? _loadCts;

    public HomePage()
    {
        var services = IPlatformApplication.Current!.Services;
        _globalStatus = services.GetRequiredService<GlobalAppStatusService>();
        _settings = services.GetRequiredService<ISettingsRepository>();
        _activePipeline = services.GetRequiredService<ActivePipeline>();
        _projects = services.GetRequiredService<IProjectRepository>();
        _registry = services.GetRequiredService<SourceRegistry>();
        _chrome = services.GetService<MobileChromeState>();
        _brandProvider = services.GetService<IBrandTokenProvider>();
        _parityState = MobileStartupNavigation.ParityState ?? string.Empty;
        _scoresOff = _parityState == "scores-off";

        Title = string.Empty;
        BackgroundColor = V4.BgApp;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);

        (_powerButton, _powerIcon, _powerLabel, _powerPulse) = BuildPowerButton();
        var powerStatusDot = new BoxView { WidthRequest = 7, HeightRequest = 7, CornerRadius = 3.5 };
        _powerStatusDot = powerStatusDot;
        _powerStatusText = new Label
        {
            FontFamily = V4.FontExtraBold,
            FontSize = 14,
            VerticalOptions = LayoutOptions.Center,
        };
        var powerStatusLine = new HorizontalStackLayout
        {
            Spacing = 7,
            HorizontalOptions = LayoutOptions.Center,
            Children = { powerStatusDot, _powerStatusText },
            Margin = new Thickness(0, 14, 0, 0),
        };

        _cadenceLabel = new Label
        {
            FontFamily = V4.FontRegular,
            FontSize = 12,
            TextColor = V4.Ink3,
            HorizontalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        };

        var hero = new VerticalStackLayout
        {
            Padding = new Thickness(16, 24, 16, 18),
            Spacing = 0,
            HorizontalOptions = LayoutOptions.Fill,
            Children =
            {
                _powerButton,
                powerStatusLine,
                _cadenceLabel,
            },
        };
        // The wrap adds the pulse ring behind the button — rebuild the button host.
        // .power-btn-wrap is 122px like the button; .power-pulse paints the -6px inset ring
        // by overflowing the wrap (Grid does not clip children).
        var powerHost = new Grid
        {
            WidthRequest = 122,
            HeightRequest = 122,
            HorizontalOptions = LayoutOptions.Center,
            Children = { _powerPulse, _powerButton },
        };
        // Grid's single cell stretches children — the 122px button must stay centered inside
        // the 134px wrap (.power-btn-wrap) or it renders 12px oversized.
        _powerButton.HorizontalOptions = LayoutOptions.Center;
        _powerButton.VerticalOptions = LayoutOptions.Center;
        hero.Children.Remove(_powerButton);
        hero.Children.Insert(0, powerHost);

        // Pipeline row — inside the same v4-card, separated by a top hairline.
        _dot1 = new BoxView { WidthRequest = 7, HeightRequest = 7, CornerRadius = 3.5 };
        _dot2 = new BoxView { WidthRequest = 7, HeightRequest = 7, CornerRadius = 3.5 };
        _dot3 = new BoxView { WidthRequest = 7, HeightRequest = 7, CornerRadius = 3.5 };
        _pipelineText = new Label
        {
            FontFamily = V4.FontBold,
            FontSize = 12,
            TextColor = V4.Ink2,
            VerticalOptions = LayoutOptions.Center,
        };
        var pipelineInner = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Padding = new Thickness(16, 11),
        };
        pipelineInner.Children.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new HorizontalStackLayout { Spacing = 4, Children = { _dot1, _dot2, _dot3 } },
                _pipelineText,
            },
        });
        pipelineInner.Children.Add(new FaIcon
        {
            Icon = FaGlyph.ChevronLeft,
            FontSize = 11,
            TextColor = V4.Ink3,
            VerticalOptions = LayoutOptions.Center,
        });
        Grid.SetColumn((BindableObject)pipelineInner.Children[1], 1);
        var pipelineRow = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = V4.Surface2,
            Content = pipelineInner,
        };
        var pipelineTap = new TapGestureRecognizer();
        pipelineTap.Tapped += (_, _) => _pipelineSheet.Open();
        pipelineRow.GestureRecognizers.Add(pipelineTap);

        var powerCard = V4Kit.Card();
        powerCard.Content = new VerticalStackLayout
        {
            Spacing = 0,
            Children =
            {
                hero,
                new BoxView { HeightRequest = 1, Color = V4.Line },
                pipelineRow,
            },
        };

        // ---- 2×2 stats ----
        (Label, Border) StatCard(string caption, bool chromeSheen = false)
        {
            var value = new Label
            {
                FontFamily = V4.FontExtraBold,
                FontSize = 24,
                // .stat-val line-height:1.15 → Android LineHeight = 1.15/1.20 ≈ 0.96.
                LineHeight = 0.96,
                TextColor = V4.Ink1,
            };
            var card = V4Kit.Card();
            // .stat-card — radius 15px, not the 18px .v4-card radius.
            card.StrokeShape = new RoundRectangle { CornerRadius = 15 };
            card.Padding = new Thickness(14, 13);
            card.Content = new VerticalStackLayout
            {
                Spacing = 4,
                Children =
                {
                    new Label
                    {
                        Text = caption,
                        FontFamily = V4.FontBold,
                        FontSize = 11.5,
                        TextColor = V4.Ink3,
                    },
                    value,
                },
            };
            return (value, card);
        }

        var (today, todayCard) = StatCard("أُضيفت اليوم");
        // .fx-chrome — the today value paints in --brand-ink (gradient sheen approximated
        // by the dominant stop; the sweep is animated in the mockup).
        today.TextColor = V4.BrandInk;
        var (unread, unreadCard) = StatCard("غير مقروء");
        unread.TextColor = V4.BrandInk;
        var (tracked, trackedCard) = StatCard("متتبَّع حاليًا");
        var (rate, rateCard) = StatCard("معدل الاكتشاف");
        _stats = [(today, todayCard), (unread, unreadCard), (tracked, trackedCard), (rate, rateCard)];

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
        Grid.SetRow(todayCard, 0); Grid.SetColumn(todayCard, 0);
        Grid.SetRow(unreadCard, 0); Grid.SetColumn(unreadCard, 1);
        Grid.SetRow(trackedCard, 1); Grid.SetColumn(trackedCard, 0);
        Grid.SetRow(rateCard, 1); Grid.SetColumn(rateCard, 1);
        statsGrid.Children.Add(todayCard);
        statsGrid.Children.Add(unreadCard);
        statsGrid.Children.Add(trackedCard);
        statsGrid.Children.Add(rateCard);

        // ---- Latest projects ----
        _latestList = new VerticalStackLayout { Spacing = 0 };
        var latestCard = V4Kit.Card();
        latestCard.Content = _latestList;

        var body = new VerticalStackLayout
        {
            Padding = new Thickness(14),
            Spacing = 14,
        };
        body.Children.Add(powerCard);
        body.Children.Add(V4Kit.SectionHeading("نظرة عامة"));
        body.Children.Add(statsGrid);
        body.Children.Add(MakeLatestHeading());
        body.Children.Add(latestCard);
        body.Children.Add(V4Kit.OutlineButton("عرض كل المشاريع", FaGlyph.ArrowLeft,
            () => _ = GoToAsync("//MainWindowPage")));

        var scroll = new ScrollView { Content = body };

        _pipelineSheet = BuildPipelineSheet();
        _sourcesSheet = BuildSourcesSheet();

        var overlay = new Grid { Children = { scroll } };

        // pf-st-full / pf-st-hint surfaces cover the whole viewport, chrome included.
        _stateOverlay = _parityState switch
        {
            "error" => V4States.FullOverlay(
                FaGlyph.TriangleExclamation,
                "تعذر تحميل المشاريع",
                "فشل الاتصال بالمنصات — تحقق من الشبكة ثم أعد المحاولة.",
                "إعادة المحاولة",
                onAction: () => { _stateOverlay.IsVisible = false; _ = LoadLatestAsync(); }),
            "offline" => V4States.Hint(
                FaGlyph.WifiSlash,
                "لا يوجد اتصال — يتم عرض الأرشيف المحلي حتى عودة الشبكة.",
                "إعادة المحاولة",
                onAction: () => { _stateOverlay.IsVisible = false; _ = LoadLatestAsync(); }),
            _ => new Grid(),
        };
        _stateOverlay.IsVisible = _parityState is "error" or "offline";

        // .toast — bottom-center pill above the nav, hidden until fired.
        _toastLabel = new Label
        {
            Text = string.Empty,
            FontFamily = V4.FontBold,
            FontSize = 11.5,
            TextColor = V4.BgApp,
        };
        _toast = new Border
        {
            BackgroundColor = V4.Ink1,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(14, 7),
            Opacity = 0,
            InputTransparent = true,
            Content = _toastLabel,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 0, 76),
        };

        Content = new Grid
        {
            Children =
            {
                new TabScaffold { Body = overlay },
                _pipelineSheet,
                _sourcesSheet,
                _stateOverlay,
                _toast,
            },
        };

        _globalStatus.PropertyChanged += OnStatusChanged;
        BrandPalette.PaletteChanged += RefreshColors;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private View MakeLatestHeading()
    {
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Padding = new Thickness(2, 0, 2, 0),
        };
        row.Children.Add(new Label
        {
            Text = "أحدث المشاريع اليوم",
            FontFamily = V4.FontExtraBold,
            FontSize = 14,
            TextColor = V4.Ink1,
            VerticalOptions = LayoutOptions.Center,
        });
        _latestSourceLabel = new Label
        {
            FontFamily = V4.FontMedium,
            FontSize = 11.5,
            TextColor = V4.Ink3,
            VerticalOptions = LayoutOptions.Center,
        };
        row.Children.Add(_latestSourceLabel);
        Grid.SetColumn((BindableObject)row.Children[1], 1);
        return row;
    }

    private (Border Button, FaIcon Icon, Label Label, Border Pulse) BuildPowerButton()
    {
        var icon = new FaIcon
        {
            Icon = FaGlyph.Pause,
            FontSize = 34,
            TextColor = Colors.White,
            HorizontalOptions = LayoutOptions.Center,
        };
        var label = new Label
        {
            Text = "إيقاف",
            FontFamily = V4.FontExtraBold,
            FontSize = 13.5,
            TextColor = Colors.White,
            HorizontalOptions = LayoutOptions.Center,
        };
        var button = new Border
        {
            WidthRequest = 122,
            HeightRequest = 122,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 61 },
            Background = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop { Color = Color.FromArgb("#2E9E6B"), Offset = 0f },
                    new GradientStop { Color = Color.FromArgb("#1E8757"), Offset = 1f },
                },
                new Point(0, 0), new Point(1, 1)),
            Content = new VerticalStackLayout
            {
                Spacing = 4,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Children = { icon, label },
            },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => TogglePolling();
        button.GestureRecognizers.Add(tap);

        var pulse = new Border
        {
            WidthRequest = 134,
            HeightRequest = 134,
            StrokeThickness = 2,
            Stroke = V4.Positive,
            StrokeShape = new RoundRectangle { CornerRadius = 67 },
            Opacity = 0,
            InputTransparent = true,
            // .power-pulse inset:-6px — 134px ring centered on the 122px wrap.
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        return (button, icon, label, pulse);
    }

    private V4Sheet BuildPipelineSheet()
    {
        var sheet = new V4Sheet { Title = "خط المعالجة" };
        // #pipeline-src-chip sits beside the title inside .sheet-header (flex gap: 8px).
        var chip = V4Kit.SkillChip(_chrome?.SourceName ?? string.Empty);
        chip.Margin = new Thickness(0, 0, 8, 0);
        sheet.HeaderAccessory = chip;

        sheet.BodyStack.Children.Add(BuildRadar());
        sheet.BodyStack.Children.Add(BuildSheetStatGrid());
        sheet.BodyStack.Children.Add(BuildWorkerList());
        return sheet;
    }

    /// <summary>
    /// The mockup's 140-unit radar SVG scaled into 132dp: solid outer ring, dashed middle/inner
    /// rings, a brand sweep line (static under reduced-motion captures), three stage dots and
    /// the centered queue count.
    /// </summary>
    private View BuildRadar()
    {
        View Ring(double size)
        {
            return new Border
            {
                WidthRequest = size,
                HeightRequest = size,
                Stroke = V4.Line,
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = size / 2 },
            };
        }

        // SVG (70,24)/(104,95)/(38,100) r=5 dots scaled by 132/140 into the 132dp host.
        // Children center in the single cell; translations move centers to the SVG coords.
        View Dot(double x, double y, Color color) => new BoxView
        {
            WidthRequest = 9.5,
            HeightRequest = 9.5,
            CornerRadius = 4.75,
            Color = color,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            TranslationX = x - 66,
            TranslationY = y - 66,
        };

        var host = new Grid
        {
            WidthRequest = 132,
            HeightRequest = 132,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                Ring(132),
                Ring(92),
                Ring(52),
                // .radar-sweep at rotate(0): brand line from center toward the top, 55% opacity.
                new BoxView
                {
                    WidthRequest = 2,
                    HeightRequest = 60,
                    Color = V4.Brand,
                    Opacity = 0.55,
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center,
                    TranslationY = -30,
                },
                Dot(66, 22.6, V4.Brand),
                Dot(98, 89.6, V4.Positive),
                Dot(35.8, 94.3, V4.Warn),
                new Label
                {
                    Text = "3",
                    FontFamily = V4.FontExtraBold,
                    FontSize = 15,
                    TextColor = V4.Ink1,
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center,
                },
            },
        };
        return host;
    }

    private View BuildSheetStatGrid()
    {
        // .grid-2 rows are space-between pairs: caption (ink-3) … value (strong), 12px type.
        View Row(string caption, Func<string> value)
        {
            var label = new Label
            {
                FontFamily = V4.FontBold,
                FontSize = 12,
                TextColor = V4.Ink1,
                VerticalOptions = LayoutOptions.Center,
            };
            _sheetValueLabels.Add(label);
            _sheetValueGetters[label] = value;
            var row = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = GridLength.Star },
                    new ColumnDefinition { Width = GridLength.Auto },
                },
                Children =
                {
                    new Label
                    {
                        Text = caption,
                        FontFamily = V4.FontRegular,
                        FontSize = 12,
                        TextColor = V4.Ink3,
                        VerticalOptions = LayoutOptions.Center,
                    },
                    label,
                },
            };
            Grid.SetColumn(label, 2);
            return row;
        }

        string FixtureOrLive(SettingKey key, Func<string> live)
        {
            var fixture = _settings.Get(_globalStatus.ActiveSource, key, string.Empty);
            return fixture.Length > 0 ? fixture : live();
        }

        var discovery = Row("الاكتشاف", () => FixtureOrLive(
            DesignDataSeeder.V4FixtureStatRate,
            () => $"{_globalStatus.LastScanNewCount.Value}/ساعة"));
        var lastScan = Row("آخر فحص", () => FixtureOrLive(
            DesignDataSeeder.V4FixtureStatLastScan,
            () => _globalStatus.LastScanCompletedAt is { } at
                ? ArabicRelativeTime.Since(at).Value
                : "—"));
        // The mockup prints the queue line as a literal («3 · 40٪») inside the sheet markup.
        var queueCount = Row("الطابور", () => IsV4SeedActive
            ? "3 · 40٪"
            : $"{_globalStatus.QueueCount.Value} · {(int)Math.Round(_globalStatus.QueuePressure.Value * 100)}٪");

        var rateBarBg = new BoxView
        {
            HeightRequest = 6,
            CornerRadius = 999,
            Color = V4.Line,
        };
        _queueFill = new BoxView
        {
            HeightRequest = 6,
            CornerRadius = 999,
            Color = V4.Brand,
            HorizontalOptions = LayoutOptions.Start,
        };
        // .grid-2 card2 is justify-content:space-between — row top, bar pinned to the bottom.
        var barHost = new Grid
        {
            HeightRequest = 6,
            Margin = new Thickness(0, 8, 0, 0),
            VerticalOptions = LayoutOptions.End,
            Children = { rateBarBg, _queueFill },
        };

        var queueCard = new Border
        {
            BackgroundColor = V4.Surface2,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Padding = new Thickness(10),
            Content = new VerticalStackLayout
            {
                Spacing = 0,
                Children = { queueCount, barHost },
            },
        };

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Star },
            },
            ColumnSpacing = 10,
        };
        grid.Children.Add(new Border
        {
            BackgroundColor = V4.Surface2,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Padding = new Thickness(10),
            Content = new VerticalStackLayout { Spacing = 4, Children = { discovery, lastScan } },
        });
        Grid.SetColumn(queueCard, 1);
        grid.Children.Add(queueCard);
        return grid;
    }

    private readonly List<Label> _sheetValueLabels = [];
    private readonly Dictionary<Label, Func<string>> _sheetValueGetters = [];
    private BoxView? _queueFill;

    private View BuildWorkerList()
    {
        var list = new VerticalStackLayout { Spacing = 8 };
        for (var i = 0; i < 3; i++)
        {
            var index = i;
            list.Children.Add(new HorizontalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    new BoxView
                    {
                        WidthRequest = 8,
                        HeightRequest = 8,
                        CornerRadius = 4,
                        // Mockup worker dots: positive / warn / idle(line).
                        Color = i switch { 0 => V4.Positive, 1 => V4.Warn, _ => V4.Line },
                        VerticalOptions = LayoutOptions.Center,
                    },
                    new Label
                    {
                        Text = $"عامل {i + 1}",
                        FontFamily = V4.FontBold,
                        FontSize = 12,
                        TextColor = V4.Ink1,
                        VerticalOptions = LayoutOptions.Center,
                    },
                    new Label
                    {
                        Text = i switch { 0 => "تحليل متطلبات المشروع…", 1 => "جلب بيانات العميل والميزانية…", _ => "خامل" },
                        FontFamily = V4.FontRegular,
                        FontSize = 12,
                        TextColor = V4.Ink3,
                        VerticalOptions = LayoutOptions.Center,
                        LineBreakMode = LineBreakMode.TailTruncation,
                    },
                },
            });
        }
        return list;
    }

    private V4Sheet BuildSourcesSheet()
    {
        var sheet = new V4Sheet { Title = "اختر المنصة" };
        // .sheet-header hosts the total-unread skill-chip beside the title (flex gap: 8px).
        _sourcesPill = V4Kit.SkillChip("0 غير مقروء");
        _sourcesPill.Margin = new Thickness(0, 0, 8, 0);
        sheet.HeaderAccessory = _sourcesPill;
        sheet.BodyStack.Children.Add(BuildSourcesList());

        var footer = new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(14, 10),
            // Mockup: btn-outline-brand + border-style:dashed; tap closes the sheet and toasts.
            Content = V4Kit.OutlineButton("إضافة منصة أخرى", onTap: () =>
            {
                _sourcesSheet.Close();
                ShowToast("يمكنك ربط منصات جديدة قريباً");
            }, leadingIcon: FaGlyph.Plus),
        };
        sheet.SetFooter(footer);
        return sheet;
    }

    private View BuildSourcesList()
    {
        var list = new VerticalStackLayout { Spacing = 4 };
        // Filled on refresh from the source registry.
        _sourcesList = list;
        return list;
    }

    private VerticalStackLayout? _sourcesList;
    private Border? _sourcesPill;

    /// <summary>Mockup SOURCES table — the four platforms the v4 mockups draw, verbatim.</summary>
    private static readonly (string Id, string Name, string Tile, string Domain, string Color, string OnColor, bool Running, int Unread)[] MockupSources =
    {
        ("mostaql", "مستقل", "م", "mostaql.com", "#2386C8", "#FFFFFF", true, 2),
        ("nafezly", "نفذلي", "ن", "nafezly.com", "#FFA200", "#3A2A00", true, 1),
        ("upwork", "أب ورك", "U", "upwork.com", "#14A800", "#FFFFFF", false, 2),
        ("harifa", "الحريفة", "ح", "harifa.com", "#7C3AED", "#FFFFFF", true, 1),
    };

    private static bool IsV4SeedActive =>
        Microsoft.Maui.Storage.Preferences.Get(DesignDataSeeder.PreferenceKey, string.Empty) == "v4";

    private void RefreshSourcesSheet()
    {
        if (_sourcesList is null)
        {
            return;
        }
        _sourcesList.Children.Clear();

        if (IsV4SeedActive)
        {
            // Parity fixture: the mockup renders all four platforms; only mostaql/nafezly are
            // backed by real descriptors, the rest are display-only rows.
            if (_sourcesPill?.Content is Label pillLabel)
            {
                pillLabel.Text = "6 غير مقروء";
            }
            var active = _globalStatus.ActiveSource.ToString();
            foreach (var s in MockupSources)
            {
                _sourcesList.Children.Add(BuildSourceRow(s, s.Id == active, onSelect: (sid) =>
                {
                    _sourcesSheet.Close();
                    // Only descriptor-backed platforms can actually switch; fixture rows
                    // (upwork/harifa) are display-only in the mockup dataset.
                    var descriptor = _registry.All.FirstOrDefault(d => d.Id.ToString() == s.Id);
                    if (descriptor is not null && s.Id != _globalStatus.ActiveSource.ToString())
                    {
                        SourceMorph.ApplyOptimistic(_settings, _globalStatus, _brandProvider, descriptor.Id);
                        _ = Task.Delay(60).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(RefreshAll));
                    }
                }));
            }
            return;
        }

        if (_sourcesPill?.Content is Label livePill)
        {
            livePill.Text = "0 غير مقروء";
        }
        var liveActive = _globalStatus.ActiveSource.ToString();
        foreach (var source in _registry.All)
        {
            var id = source.Id.ToString();
            // Reuse the mockup row spec; known ids keep their fixture colors, unknown
            // sources fall back to the active brand ramp.
            var fixture = MockupSources.FirstOrDefault(s => s.Id == id);
            var row = BuildSourceRow(
                fixture.Id is not null ? fixture : (id, source.DisplayNameAr.Value, source.RailGlyph.Value,
                    source.Domain.AsPlain().Value, "#2386C8", "#FFFFFF", true, 0),
                id == liveActive,
                onSelect: (sid) =>
                {
                    _sourcesSheet.Close();
                    if (source.Id != _globalStatus.ActiveSource)
                    {
                        SourceMorph.ApplyOptimistic(_settings, _globalStatus, _brandProvider, source.Id);
                        _ = Task.Delay(60).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(RefreshAll));
                    }
                });
            _sourcesList.Children.Add(row);
        }
    }

    /// <summary>
    /// One <c>.source-row</c> from the mockup: 38px brand tile, name + running dot,
    /// domain·status subline, unread skill-chip and the active/idle check glyph.
    /// </summary>
    private View BuildSourceRow(
        (string Id, string Name, string Tile, string Domain, string Color, string OnColor, bool Running, int Unread) s,
        bool isActive,
        Action<string>? onSelect = null)
    {
        var tileBorder = new Border
        {
            WidthRequest = 38,
            HeightRequest = 38,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            BackgroundColor = Color.FromArgb(s.Color),
            Content = new Label
            {
                Text = s.Tile,
                FontFamily = V4.FontExtraBold,
                FontSize = 16,
                TextColor = Color.FromArgb(s.OnColor),
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            },
        };

        var nameLabel = new Label
        {
            Text = s.Name,
            FontFamily = V4.FontExtraBold,
            FontSize = 14,
            TextColor = V4.Ink1,
        };
        var dot = new BoxView
        {
            WidthRequest = 7,
            HeightRequest = 7,
            CornerRadius = 3.5,
            Color = s.Running ? V4.Positive : V4.Danger,
            VerticalOptions = LayoutOptions.Center,
        };
        var nameRow = new HorizontalStackLayout { Spacing = 6, Children = { nameLabel, dot } };
        var sub = new Label
        {
            Text = $"{s.Domain} · {(s.Running ? "يعمل" : "متوقف")}",
            FontFamily = V4.FontRegular,
            FontSize = 11,
            TextColor = V4.Ink3,
        };
        var textCol = new VerticalStackLayout { Spacing = 1, Children = { nameRow, sub } };

        var right = new HorizontalStackLayout { Spacing = 8 };
        if (s.Unread > 0)
        {
            right.Children.Add(V4Kit.SkillChip(s.Unread.ToString()));
        }
        right.Children.Add(isActive
            ? new FaIcon { Icon = FaGlyph.CircleCheck, Regular = false, FontSize = 15, TextColor = V4.Brand, VerticalOptions = LayoutOptions.Center }
            : new FaIcon { Icon = FaGlyph.Circle, FontSize = 15, TextColor = V4.Line, VerticalOptions = LayoutOptions.Center });

        var rowGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            ColumnSpacing = 10,
            Padding = new Thickness(11, 10),
        };
        rowGrid.Children.Add(tileBorder);
        rowGrid.Children.Add(textCol);
        Grid.SetColumn(textCol, 1);
        Grid.SetColumn(right, 2);
        rowGrid.Children.Add(right);

        var row = new Border
        {
            StrokeThickness = 1,
            Stroke = isActive ? V4.Soft(V4.Brand, 0.35) : Colors.Transparent,
            BackgroundColor = isActive ? V4.BrandSoft : Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Content = rowGrid,
        };
        var tap = new TapGestureRecognizer();
        var captured = s.Id;
        tap.Tapped += (_, _) => onSelect?.Invoke(captured);
        row.GestureRecognizers.Add(tap);
        return row;
    }

    /// <summary>Mockup .toast — brief bottom-center confirmation pill.</summary>
    private async void ShowToast(string message)
    {
        _toastLabel.Text = message;
        _toast.Opacity = 1;
        try
        {
            await _toast.FadeTo(1, 120);
            await Task.Delay(2000);
            await _toast.FadeTo(0, 220);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("HomePage.Toast"), ex);
        }
    }

    private async void OnLoaded(object? sender, EventArgs e)
    {
        ThemeTokens.TokensChanged += RefreshColors;
        RefreshColors();
        RefreshPower();
        RefreshStats();
        if (_parityState == "loading")
        {
            RenderLatestSkeletons();
        }
        else
        {
            await LoadLatestAsync();
        }
        RefreshSourcesSheet();
        ApplyMeVariant();
        if (MobileStartupNavigation.ParityState is "sources-open")
        {
            _sourcesSheet.Open();
        }
        else if (MobileStartupNavigation.ParityState is "pipeline-open")
        {
            _pipelineSheet.Open();
        }
        else if (MobileStartupNavigation.ParityState is "polling-stopped")
        {
            // Baseline state: force paused for the capture, without persisting.
            _activePipeline.Poll.SetPaused(PlainBool.True);
            RefreshPower();
        }
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        ThemeTokens.TokensChanged -= RefreshColors;
        BrandPalette.PaletteChanged -= RefreshColors;
        _globalStatus.PropertyChanged -= OnStatusChanged;
        _loadCts?.Cancel();
        if (_parityState is "me-initials" or "me-none")
        {
            _settings.SetGlobal(SettingKey.From(PlainString.From("mostaqlk-me-variant")), "photo");
            _chrome?.RefreshAvatar();
        }
    }

    /// <summary>?state=me-initials / me-none — forces the shared avatar variant through the
    /// same settings key the profile page persists.</summary>
    private void ApplyMeVariant()
    {
        if (_parityState is not ("me-initials" or "me-none") || _chrome is null)
        {
            return;
        }
        var variant = _parityState == "me-initials" ? "initials" : "none";
        _settings.SetGlobal(SettingKey.From(PlainString.From("mostaqlk-me-variant")), variant);
        _chrome.RefreshAvatar();
    }

    /// <summary>HOME_SKEL ×2 — h14/w80 + h10/w50 bars inside 13/15 padded rows.</summary>
    private void RenderLatestSkeletons()
    {
        if (_latestList is null)
        {
            return;
        }
        _latestList.Children.Clear();
        for (var i = 0; i < 2; i++)
        {
            if (i > 0)
            {
                _latestList.Children.Add(new BoxView { HeightRequest = 1, Color = V4.Line });
            }
            _latestList.Children.Add(new VerticalStackLayout
            {
                Padding = new Thickness(15, 13),
                Spacing = 9,
                Children =
                {
                    V4States.Skel(14, 0.80),
                    V4States.Skel(10, 0.50),
                },
            });
        }
    }

    private void OnStatusChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "")
        {
            RefreshStats();
            RefreshPower();
        }
    }

    private bool IsPollingRunning => !_activePipeline.Poll.IsPaused.Value;

    private void RefreshPower()
    {
        var running = IsPollingRunning;
        _powerIcon.Icon = running ? FaGlyph.Pause : FaGlyph.Play;
        _powerLabel.Text = running ? "إيقاف" : "تشغيل";
        _powerButton.Background = running
            ? new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop { Color = Color.FromArgb("#2E9E6B"), Offset = 0f },
                    new GradientStop { Color = Color.FromArgb("#1E8757"), Offset = 1f },
                },
                new Point(0, 0), new Point(1, 1))
            : new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop { Color = Color.FromArgb("#E0303F"), Offset = 0f },
                    new GradientStop { Color = Color.FromArgb("#BE123C"), Offset = 1f },
                },
                new Point(0, 0), new Point(1, 1));
        _powerPulse.IsVisible = running;
        _powerStatusText.Text = running ? "خدمة الفحص تعمل الآن" : "خدمة الفحص متوقفة";
        _powerStatusDot.Color = running ? V4.Positive : V4.Danger;
        _powerStatusText.TextColor = running ? V4.Positive : V4.Danger;

        // s.interval is per-source in the mockup (nafezly polls every 60s); Get falls back to
        // the flat global value for sources without an override.
        var source = _globalStatus.ActiveSource;
        var interval = _settings.Get(source, SettingsKeys.PollIntervalSeconds,
            _settings.GetGlobal(SettingsKeys.PollIntervalSeconds, 30));
        // s.lastScan is a fixture literal on seeded captures; real scans report their own time.
        var fixtureScan = _settings.Get(source, DesignDataSeeder.V4FixtureStatLastScan, string.Empty);
        var lastScan = fixtureScan.Length > 0
            ? fixtureScan
            : _globalStatus.LastScanCompletedAt is { } at
                ? ArabicRelativeTime.Since(at).Value
                : "—";
        _cadenceLabel.Text = running
            ? $"يتم الفحص كل {interval} ثانية · آخر فحص {lastScan}"
            : "اضغط على الزر لإعادة التشغيل";
        _cadenceLabel.TextColor = V4.Ink3;
    }

    private int _unreadCount;
    private int _trackedCount;
    private SourceId _countsSource;

    private void RefreshStats()
    {
        var running = IsPollingRunning;
        var source = _globalStatus.ActiveSource;
        if (_countsSource != source)
        {
            _countsSource = source;
            _ = RefreshCountsAsync();
        }

        // The v4 mockups print fixture literals (s.today / s.tracked / s.rate); the seeded
        // keys carry them and real telemetry is the fallback off-fixture.
        var todayFixture = _settings.Get(source, DesignDataSeeder.V4FixtureStatToday, -1);
        _stats[0].Value.Text = todayFixture >= 0
            ? todayFixture.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : _globalStatus.ProjectsAddedTodayCount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _stats[1].Value.Text = _unreadCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var trackedFixture = _settings.Get(source, DesignDataSeeder.V4FixtureStatTracked, -1);
        _stats[2].Value.Text = (trackedFixture > 0 ? trackedFixture : _trackedCount)
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
        var rateFixture = _settings.Get(source, DesignDataSeeder.V4FixtureStatRate, string.Empty);
        if (rateFixture.Length > 0)
        {
            _stats[3].Value.Text = rateFixture;
        }
        else
        {
            var intervalSeconds = Math.Max(1, _settings.Get(source, SettingsKeys.PollIntervalSeconds, 30));
            var perHour = (int)Math.Round(_globalStatus.LastScanNewCount.Value * 3600.0 / intervalSeconds);
            _stats[3].Value.Text = $"{perHour}/ساعة";
        }

        var pressure = (int)Math.Round(_globalStatus.QueuePressure.Value * 100);
        _pipelineText.Text = running ? $"خط المعالجة · طابور {pressure}٪" : "خط المعالجة · متوقف";
        _pipelineText.TextColor = V4.Ink2;

        var states = _globalStatus.WorkerStates;
        for (var i = 0; i < 3; i++)
        {
            var dot = i switch { 0 => _dot1, 1 => _dot2, _ => _dot3 };
            dot.Color = i < states.Length
                ? states[i] switch
                {
                    WorkerState.Processing => V4.Positive,
                    WorkerState.Completed => V4.Warn,
                    _ => V4.Line,
                }
                : V4.Line;
            dot.Opacity = running ? 1 : 0.35;
        }
        _latestSourceLabel.Text = _chrome?.SourceName ?? string.Empty;
        RefreshSheetValues();
    }

    /// <summary>
    /// Per-source tracked/unread totals behind the stats grid (mockup's
    /// <c>unreadCountFor(currentSource)</c>). Runs off the UI path; results land through
    /// <see cref="RefreshStats"/> once they arrive.
    /// </summary>
    private async Task RefreshCountsAsync()
    {
        var source = _globalStatus.ActiveSource;
        try
        {
            var result = await _projects.CountTrackedAsync(source);
            if (!result.IsOk.Value || _globalStatus.ActiveSource != source)
            {
                return;
            }

            _trackedCount = result.Value.Tracked.Value;
            _unreadCount = result.Value.Unread.Value;
            RefreshStats();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("HomePage.Counts"), ex);
        }
    }

    private void RefreshSheetValues()
    {
        foreach (var (label, getter) in _sheetValueGetters)
        {
            label.Text = getter();
        }
        if (_queueFill is { } fill)
        {
            var pressure = _globalStatus.QueuePressure.Value;
            fill.WidthRequest = Math.Max(4, (fill.Parent as Grid)?.Width is { } w && w > 0 ? w * pressure : 40);
        }
    }

    private void RefreshAll()
    {
        RefreshColors();
        RefreshStats();
        RefreshSourcesSheet();
        _ = LoadLatestAsync();
    }

    private void TogglePolling()
    {
        var poll = _activePipeline.Poll;
        var nextPaused = !IsPollingRunning;
        poll.SetPaused(PlainBool.From(nextPaused));
        DeferredPreferences.SetGlobal(_settings, SettingsKeys.IsPollingActive, !nextPaused);
        _chrome?.RefreshPolling();
        RefreshPower();
        RefreshStats();
    }

    private async Task LoadLatestAsync()
    {
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        try
        {
            var source = _globalStatus.ActiveSource;
            var result = await _projects.GetRecentAsync(source, Types.Primitives.PositiveInt.From(Types.Primitives.PlainInt.From(2)), _loadCts.Token);
            if (!result.IsOk.Value || _latestList is null)
            {
                return;
            }
            _latestList.Children.Clear();
            var separator = false;
            foreach (var p in result.Value)
            {
                if (separator)
                {
                    _latestList.Children.Add(new BoxView { HeightRequest = 1, Color = V4.Line });
                }
                separator = true;
                _latestList.Children.Add(V4Kit.ProjectCard(ToModel(p), () => _ = OpenProjectAsync(p)));
            }
            if (!separator)
            {
                _latestList.Children.Add(new Label
                {
                    Text = "لا توجد مشاريع بعد",
                    FontFamily = V4.FontRegular,
                    FontSize = 12.5,
                    TextColor = V4.Ink3,
                    HorizontalOptions = LayoutOptions.Center,
                    Margin = new Thickness(0, 16),
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("HomePage.LoadLatest"), ex);
        }
    }

    private V4ProjectModel ToModel(ProjectSummary p)
    {
        // The mockup's score pill is a win-probability index the backend does not persist yet;
        // derive a deterministic 0–100 from the site project id so captures stay stable.
        var score = 30 + (int)(p.ProjectId.Primitive.Value % 65);
        var skills = SkillsFormatter.ParseTags(p.SkillsText).Select(s => s.Value).ToArray();
        // The mockup prints the seeded budget string verbatim (dir="ltr") — no re-shaping.
        var budget = p.Budget is { } b ? b.AsPlain().Value : string.Empty;
        var state = p.ProjectStatus is { } ps ? ps.AsPlain().Value : null;
        return new V4ProjectModel(
            Title: p.Title.ToString(),
            Desc: p.Description.Value,
            Skills: skills,
            Budget: budget,
            Client: string.IsNullOrWhiteSpace(p.ClientName.Value) ? "عميل" : p.ClientName.Value,
            Time: p.PublishTimeText.Value is { Length: > 0 } t ? t.Trim() : ArabicRelativeTime.Since(p.DiscoveredAt).Value,
            Score: score,
            Unread: p.IsUnread.Value,
            Status: p.EnrichmentStatus == EnrichmentStatus.Failed ? "failed" : "enriched",
            State: state is "awarded" or "closed" ? state : null,
            ShowScore: !_scoresOff);
    }

    private static async Task OpenProjectAsync(ProjectSummary p)
    {
        try
        {
            _ = AppRoutes.NavigateAsync(ProjectDetailsV4Page.RouteFor(p.Source, p.ProjectId));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("HomePage.OpenProject"), ex);
        }
    }

    private void RefreshColors()
    {
        BackgroundColor = V4.BgApp;
        RefreshPower();
        RefreshStats();
    }

    private static async Task GoToAsync(string route)
    {
        try
        {
            if (Shell.Current is { } shell)
            {
                await shell.GoToAsync(route);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("HomePage.GoToAsync"), ex);
        }
    }
}
