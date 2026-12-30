using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Microsoft.Maui.Storage;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Onboarding.ViewModels;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Controls;
using MostaqlK.UI.Design;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.Feedback;
using MostaqlK.UI.PlatformComponents;
using MostaqlK.UI.PlatformComponents.SourceRail;
using MostaqlK.UI.Sheets;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Onboarding.Views;

/// <summary>
/// Multi-step onboarding flow aligned with <c>design/surfaces/mobile/pages/onboarding.html</c>
/// and backed by shared <see cref="OnboardingViewModel"/> (live platforms from
/// <see cref="SourceRegistry"/>, shared interest vocabulary, and <see cref="PlatformEnablement"/>).
/// Uses a compact platform summary row opening the native <see cref="IMobileSheetService.ShowPlatformsManagerAsync"/>
/// bottom sheet, short pill interest chips, signature accent-word marker highlighting, highlighted
/// step counter kicker, and arrow-only back button paired with a trailing-arrow primary button.
/// </summary>
[QueryProperty(nameof(StepParam), "step")]
public sealed class OnboardingPage : ContentPage
{
    private const string DotAnimName = "Onboarding_Dot";
    private const int StepEnterDurationMs = 260;
    private const int StepExitDurationMs = 160;
    private const int MaxStackedPlatformTiles = 3;

    private static readonly Dictionary<string, string> ShortInterestLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["development"] = "برمجة",
        ["design"] = "تصميم",
        ["writing-translation"] = "كتابة وترجمة",
        ["writing"] = "كتابة وترجمة",
        ["business"] = "أعمال واستشارات",
        ["marketing"] = "تسويق",
        ["training"] = "تدريب",
    };

    private readonly OnboardingViewModel? _viewModel;
    private readonly OnboardingStateService? _stateService;
    private readonly SourceRegistry? _registry;
    private readonly PlatformEnablement? _enablement;
    private readonly IMobileSheetService? _sheetService;
    private readonly IHapticService? _haptics;

    private readonly List<(Border Halo, CircleDot Dot)> _dots = [];
    private readonly VerticalStackLayout _stage = new() { Spacing = 14, Padding = new Thickness(22, 8, 22, 16) };
    private readonly AppActionButton _skipButton;
    private readonly Border _backButton;
    private readonly Border _nextButton;
    private readonly Label _nextText;
    private readonly FaIcon _nextArrow;
    private readonly ActivityIndicator _nextSpinner;
    private readonly HorizontalStackLayout _countRow;
    private readonly Label _stepCountLabel;
    private readonly Border _badgeBorder;
    private readonly Label _badgeLabel;
    private readonly FlexLayout _titleHost;
    private readonly Label _titleBeforeLabel;
    private readonly Border _titleAccentHighlight;
    private readonly Label _titleAccentLabel;
    private readonly Label _titleAfterLabel;
    private readonly Label _descLabel;
    private readonly Border _artContainer;
    private readonly OnboardingStepImage _artImage;
    private readonly VerticalStackLayout _choicePanel = new() { Spacing = 12, IsVisible = false };
    private readonly HorizontalStackLayout _platformTileStack;
    private readonly Label _platformCountLabel;
    private readonly Label _interestCountLabel;
    private readonly FlexLayout _interestChips = new() { Wrap = FlexWrap.Wrap };
    private readonly VerticalStackLayout _quickProfileCard;
    private readonly AppInputField _nameField;
    private readonly AppInputField _headlineField;
    private readonly ScrollView _scroll;
    private readonly VerticalStackLayout _footer;
    private readonly Border _donePanel;
    private readonly Label _doneLede;
    private readonly FlexLayout _doneChips = new() { Wrap = FlexWrap.Wrap, JustifyContent = FlexJustify.Center };

    private double _lastScrollY;
    private bool _subscribed;
    private bool _initialStepApplied;
    private bool _isOpeningPlatforms;
    private bool _isFinishing;
    private int _completionHandled;

    public string StepParam { get; set; } = string.Empty;

    public OnboardingPage()
    {
        var services = IPlatformApplication.Current?.Services;
        _viewModel = services?.GetService<OnboardingViewModel>();
        _stateService = services?.GetService<OnboardingStateService>();
        _registry = services?.GetService<SourceRegistry>();
        _enablement = services?.GetService<PlatformEnablement>();
        _sheetService = services?.GetService<IMobileSheetService>();
        _haptics = services?.GetService<IHapticService>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        // Top strip: Skip button + centered tappable progress dots.
        _skipButton = new AppActionButton
        {
            Text = "تخطي",
            Variant = AppButtonVariant.Ghost,
        };
        _skipButton.Clicked += async (_, _) => await SkipAndFinishAsync();

        var dotsHost = new HorizontalStackLayout
        {
            Spacing = 7,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        for (var i = 0; i < OnboardingViewModel.TotalSteps; i++)
        {
            var targetStep = i;
            var dot = CircleDot.Create(6, "Hairline");
            dot.HorizontalOptions = LayoutOptions.Center;
            dot.VerticalOptions = LayoutOptions.Center;

            var halo = new Border
            {
                Padding = new Thickness(3),
                StrokeThickness = 0,
                BackgroundColor = Colors.Transparent,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Content = dot,
            };
            var dotTap = new TapGestureRecognizer();
            dotTap.Tapped += (_, _) => _ = JumpToStepAsync(targetStep);
            halo.GestureRecognizers.Add(dotTap);
            SemanticProperties.SetDescription(halo, $"خطوة {i + 1}");

            _dots.Add((halo, dot));
            dotsHost.Children.Add(halo);
        }

        var topSpacer = new BoxView { WidthRequest = 44, HeightRequest = 1, Color = Colors.Transparent };
        var topBar = new Grid
        {
            Padding = new Thickness(14, 12, 14, 4),
            MinimumHeightRequest = 52,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            Children = { _skipButton, dotsHost, topSpacer },
        };
        Grid.SetColumn(dotsHost, 1);
        Grid.SetColumn(topSpacer, 2);

        // Step counter kicker: "الخطوة N من 6" with N highlighted in BrandInk, flanked by rules.
        _stepCountLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };

        var leftRule = new BoxView { WidthRequest = 22, HeightRequest = 1, VerticalOptions = LayoutOptions.Center };
        leftRule.SetDynamicResource(BoxView.ColorProperty, "Hairline");
        var rightRule = new BoxView { WidthRequest = 22, HeightRequest = 1, VerticalOptions = LayoutOptions.Center };
        rightRule.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        _countRow = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.Start,
            Children = { leftRule, _stepCountLabel, rightRule },
        };

        // Badge pill with leading dot + soft Brand halo ring.
        _badgeLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        _badgeLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var badgeInnerDot = CircleDot.Create(6, "Brand");
        badgeInnerDot.HorizontalOptions = LayoutOptions.Center;
        badgeInnerDot.VerticalOptions = LayoutOptions.Center;
        var badgeHalo = new Border
        {
            WidthRequest = 12,
            HeightRequest = 12,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            Padding = 0,
            VerticalOptions = LayoutOptions.Center,
            Content = badgeInnerDot,
        };
        badgeHalo.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
        badgeHalo.SetDynamicResource(Border.StrokeProperty, "BrandBrush");

        _badgeBorder = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(12, 5),
            HorizontalOptions = LayoutOptions.Start,
            Content = new HorizontalStackLayout
            {
                Spacing = 7,
                VerticalOptions = LayoutOptions.Center,
                Children = { badgeHalo, _badgeLabel },
            },
        };
        _badgeBorder.SetDynamicResource(BackgroundColorProperty, "BrandSoft");
        _badgeBorder.SetDynamicResource(Border.StrokeProperty, "BrandBrush");

        // Heading with signature bottom-half marker highlight behind the accent word (.ob-title .acc).
        _titleBeforeLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 26,
            LineHeight = 1.4,
            VerticalOptions = LayoutOptions.End,
        };
        _titleBeforeLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        _titleAccentHighlight = new Border
        {
            HeightRequest = 13,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            VerticalOptions = LayoutOptions.End,
            HorizontalOptions = LayoutOptions.Fill,
            Margin = new Thickness(0, 0, 0, 3),
            InputTransparent = true,
        };

        _titleAccentLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 26,
            LineHeight = 1.4,
            Padding = new Thickness(4, 0),
            VerticalOptions = LayoutOptions.End,
        };
        _titleAccentLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var titleAccentHost = new Grid
        {
            VerticalOptions = LayoutOptions.End,
            Children = { _titleAccentHighlight, _titleAccentLabel },
        };

        _titleAfterLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 26,
            LineHeight = 1.4,
            VerticalOptions = LayoutOptions.End,
        };
        _titleAfterLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        _titleHost = new FlexLayout
        {
            Direction = FlexDirection.Row,
            Wrap = FlexWrap.Wrap,
            AlignItems = FlexAlignItems.End,
            JustifyContent = FlexJustify.Start,
            Children = { _titleBeforeLabel, titleAccentHost, _titleAfterLabel },
        };

        _descLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 14,
            LineHeight = 1.9,
            MaximumWidthRequest = 320,
            HorizontalOptions = LayoutOptions.Start,
        };
        _descLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

        _artImage = new OnboardingStepImage
        {
            Aspect = Aspect.AspectFill,
            HeightRequest = 270,
            HorizontalOptions = LayoutOptions.Fill,
        };
        _artContainer = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 20 },
            Padding = new Thickness(0),
            Margin = new Thickness(0, 4, 0, 0),
            Content = _artImage,
        };
        _artContainer.SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");
        _artContainer.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");

        // Step 5 choice panel: compact platforms summary row (opens native bottom sheet) + interest chips.
        _platformTileStack = new HorizontalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Center,
        };

        var pfTitle = new Label
        {
            Text = "المنصات",
            FontFamily = "TajawalExtraBold",
            FontSize = 13.5,
        };
        pfTitle.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        _platformCountLabel = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 11,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        _platformCountLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var pfTextStack = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            Children = { pfTitle, _platformCountLabel },
        };

        var pfChevron = new FaIcon
        {
            Icon = FaGlyph.ChevronLeft,
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center,
        };
        pfChevron.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var pfRowGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 12,
            Children = { _platformTileStack, pfTextStack, pfChevron },
        };
        Grid.SetColumn(pfTextStack, 1);
        Grid.SetColumn(pfChevron, 2);

        var platformRow = new Border
        {
            StrokeThickness = 1.5,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(14, 13),
            MinimumHeightRequest = 60,
            Content = pfRowGrid,
        };
        platformRow.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");
        platformRow.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        platformRow.Behaviors.Add(new PressableEffect());
        var pfTap = new TapGestureRecognizer();
        pfTap.Tapped += (_, _) => _ = OpenPlatformsSheetAsync();
        platformRow.GestureRecognizers.Add(pfTap);
        SemanticProperties.SetDescription(platformRow, "المنصات — اضغط للتغيير");

        _interestCountLabel = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        _interestCountLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var interestsHeader = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            Margin = new Thickness(0, 8, 0, 0),
            Children =
            {
                SectionTitle("مجالات الاهتمام"),
                _interestCountLabel,
            },
        };
        Grid.SetColumn(_interestCountLabel, 1);

        var interestsNote = new Label
        {
            Text = "بدون اختيار اهتمامات تُعرض كل المجالات — يمكنك تغييرها لاحقًا من شاشة البحث.",
            FontFamily = "Tajawal",
            FontSize = 11.5,
            LineHeight = 1.7,
        };
        interestsNote.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        _choicePanel.Children.Add(platformRow);
        _choicePanel.Children.Add(interestsHeader);
        _choicePanel.Children.Add(_interestChips);
        _choicePanel.Children.Add(interestsNote);

        // Optional quick profile inputs shown on final step.
        _nameField = new AppInputField
        {
            Label = "اسمك المعروض (اختياري)",
            Placeholder = "سيظهر في ملفك الشخصي",
            ReturnType = ReturnType.Next,
            IsClearable = true,
            MaxLength = 80,
            LeadingIconText = "\uf007",
        };
        _headlineField = new AppInputField
        {
            Label = "تخصصك (اختياري)",
            Placeholder = "مثال: تطوير تطبيقات",
            ReturnType = ReturnType.Done,
            IsClearable = true,
            MaxLength = 100,
            LeadingIconText = "\uf0b1",
        };
        _nameField.NextFocusTarget = _headlineField;
        _nameField.Completed += (_, _) => _headlineField.FocusInput();
        _headlineField.Completed += async (_, _) => await NextOrFinishAsync();

        var quickCard = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(14),
            Content = new VerticalStackLayout
            {
                Spacing = 12,
                Children = { SectionTitle("إعداد سريع لملفك"), _nameField, _headlineField },
            },
        };
        quickCard.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
        quickCard.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        _quickProfileCard = new VerticalStackLayout
        {
            IsVisible = false,
            Margin = new Thickness(0, 4, 0, 0),
            Children = { quickCard },
        };

        _stage.Children.Add(_countRow);
        _stage.Children.Add(_badgeBorder);
        _stage.Children.Add(_titleHost);
        _stage.Children.Add(_descLabel);
        _stage.Children.Add(_artContainer);
        _stage.Children.Add(_choicePanel);
        _stage.Children.Add(_quickProfileCard);

        _scroll = new ScrollView { Content = _stage };
        _scroll.Scrolled += OnScrollDismissKeyboard;

        // Bottom bar: 46x46 arrow-only back button + 50dp primary next/start button with trailing arrow.
        var backIcon = new FaIcon
        {
            Icon = FaGlyph.ArrowRight,
            FontSize = 15,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        backIcon.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        _backButton = new Border
        {
            WidthRequest = 46,
            HeightRequest = 46,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = backIcon,
        };
        _backButton.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        _backButton.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        _backButton.Behaviors.Add(new PressableEffect());
        var backTap = new TapGestureRecognizer();
        backTap.Tapped += (_, _) => _ = GoBackStepAsync();
        _backButton.GestureRecognizers.Add(backTap);
        SemanticProperties.SetDescription(_backButton, "رجوع");

        _nextText = new Label
        {
            Text = "التالي",
            FontFamily = "TajawalExtraBold",
            FontSize = 15,
            VerticalOptions = LayoutOptions.Center,
        };
        _nextText.SetDynamicResource(Label.TextColorProperty, "OnBrand");

        _nextArrow = new FaIcon
        {
            Icon = FaGlyph.ArrowLeft,
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center,
        };
        _nextArrow.SetDynamicResource(Label.TextColorProperty, "OnBrand");

        _nextSpinner = new ActivityIndicator
        {
            WidthRequest = 18,
            HeightRequest = 18,
            IsRunning = false,
            IsVisible = false,
            VerticalOptions = LayoutOptions.Center,
        };
        _nextSpinner.SetDynamicResource(ActivityIndicator.ColorProperty, "OnBrand");

        _nextButton = new Border
        {
            HeightRequest = 50,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Center,
            Content = new HorizontalStackLayout
            {
                Spacing = 9,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Children = { _nextText, _nextArrow, _nextSpinner },
            },
        };
        _nextButton.SetDynamicResource(VisualElement.BackgroundColorProperty, "Brand");
        _nextButton.Behaviors.Add(new PressableEffect());
        var nextTap = new TapGestureRecognizer();
        nextTap.Tapped += (_, _) => _ = NextOrFinishAsync();
        _nextButton.GestureRecognizers.Add(nextTap);
        SemanticProperties.SetDescription(_nextButton, "التالي");

        var footGrid = new Grid
        {
            Padding = new Thickness(18, 12, 18, 14),
            ColumnSpacing = 10,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            Children = { _backButton, _nextButton },
        };
        footGrid.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
        Grid.SetColumn(_nextButton, 1);

        var footHairline = new BoxView { HeightRequest = 1 };
        footHairline.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        var footWrap = new VerticalStackLayout
        {
            Spacing = 0,
            Children = { footHairline, footGrid },
        };
        _footer = footWrap;

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto),
            },
            Children = { topBar, _scroll, footWrap },
        };
        Grid.SetRow(topBar, 0);
        Grid.SetRow(_scroll, 1);
        Grid.SetRow(footWrap, 2);

        // .ob-done completion screen (design/surfaces/mobile/pages/onboarding.html): shown after the
        // first-run latch fires, summarizing enabled platforms + picked interests with two CTAs.
        var doneIcon = new FaIcon
        {
            Icon = FaGlyph.Check,
            FontSize = 22,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        doneIcon.SetDynamicResource(Label.TextColorProperty, "BrandInk");
        var doneIconBadge = new Border
        {
            WidthRequest = 64,
            HeightRequest = 64,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 32 },
            HorizontalOptions = LayoutOptions.Center,
            Content = doneIcon,
        };
        doneIconBadge.SetDynamicResource(BackgroundColorProperty, "BrandSoft");

        var doneTitle = new Label
        {
            Text = "تم الإعداد بنجاح",
            FontFamily = "TajawalExtraBold",
            FontSize = 20,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        doneTitle.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        _doneLede = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 13,
            LineHeight = 1.9,
            HorizontalTextAlignment = TextAlignment.Center,
            MaximumWidthRequest = 300,
        };
        _doneLede.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

        var donePrimary = new AppActionButton
        {
            Text = "إكمال ملفك الشخصي",
            Variant = AppButtonVariant.Primary,
        };
        donePrimary.Clicked += async (_, _) => await CompleteToProfileEditAsync();

        var doneSecondary = new AppActionButton
        {
            Text = "الانتقال إلى التطبيق",
            Variant = AppButtonVariant.Ghost,
        };
        doneSecondary.Clicked += async (_, _) => await NavigateHomeAsync();

        _donePanel = new Border
        {
            IsVisible = false,
            StrokeThickness = 0,
            Padding = new Thickness(28, 40, 28, 28),
            Content = new VerticalStackLayout
            {
                Spacing = 12,
                HorizontalOptions = LayoutOptions.Center,
                Children =
                {
                    doneIconBadge,
                    doneTitle,
                    _doneLede,
                    _doneChips,
                    donePrimary,
                    doneSecondary,
                },
            },
        };
        _donePanel.SetDynamicResource(BackgroundColorProperty, "SurfacePage");
        Grid.SetRowSpan(_donePanel, 3);
        root.Children.Add(_donePanel);

        Content = root;

        SyncAccentHighlightColor();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Subscribe();

        if (_viewModel is null)
        {
            _scroll.Content = ScreenStates.Empty(
                "الإعداد الأولي غير متاح",
                "تعذّر تهيئة معالج الإعداد الآن.",
                "الانتقال للرئيسية",
                () => _ = NavigateHomeAsync());
            return;
        }

        ApplyInitialStepIfRequested();
        SyncAccentHighlightColor();
        RenderStep(animateChips: _viewModel.IsChoiceStep);
        _ = HydrateSelectionsAsync();
    }

    /// <summary>Restores saved interest checks + quick-profile values from the active source's
    /// <c>UserProfile</c> so re-entry shows stored state, not a blank first-run form.</summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OnboardingPage.HydrateSelectionsAsync")]
    private async Task HydrateSelectionsAsync()
    {
        if (_viewModel is null)
        {
            return;
        }

        try
        {
            await _viewModel.HydrateAsync();
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _nameField.Text = _viewModel.SavedDisplayName ?? _nameField.Text;
                _headlineField.Text = _viewModel.SavedHeadline ?? _headlineField.Text;
                if (_viewModel.IsChoiceStep)
                {
                    RenderInterests(animateChips: false);
                }
            });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("OnboardingPage.Hydrate"), ex);
        }
    }

    /// <summary>Android hardware back must not bypass mandatory first-run onboarding: step backward
    /// while steps remain, otherwise swallow the press. Once onboarding is complete the page is a
    /// normal detail route and the default pop applies.</summary>
    protected override bool OnBackButtonPressed()
    {
        if (_stateService?.IsCompleted.Value == false && _viewModel is not null)
        {
            if (_viewModel.CanGoBack && !_viewModel.IsTransitioning)
            {
                _ = GoBackStepAsync();
            }

            return true;
        }

        return base.OnBackButtonPressed();
    }

    protected override void OnDisappearing()
    {
        CancelAnimations();
        Unsubscribe();
        base.OnDisappearing();
    }

    private void Subscribe()
    {
        if (_subscribed || _viewModel is null)
        {
            return;
        }

        _subscribed = true;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.BeginExitAnimation = AnimateStepExitAsync;
        _viewModel.BeginEnterAnimation = AnimateStepEnterAsync;
        BrandPalette.PaletteChanged -= SyncAccentHighlightColor;
        BrandPalette.PaletteChanged += SyncAccentHighlightColor;
        ThemeTokens.TokensChanged -= SyncAccentHighlightColor;
        ThemeTokens.TokensChanged += SyncAccentHighlightColor;

        if (_stateService is not null)
        {
            _stateService.Completed += OnOnboardingCompleted;
        }
    }

    private void Unsubscribe()
    {
        if (!_subscribed)
        {
            return;
        }

        _subscribed = false;
        BrandPalette.PaletteChanged -= SyncAccentHighlightColor;
        ThemeTokens.TokensChanged -= SyncAccentHighlightColor;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.BeginExitAnimation = null;
            _viewModel.BeginEnterAnimation = null;
        }

        if (_stateService is not null)
        {
            _stateService.Completed -= OnOnboardingCompleted;
        }
    }

    private void SyncAccentHighlightColor()
    {
        _titleAccentHighlight.BackgroundColor = BrandPalette.Brand.WithAlpha(0.24f);
        if (_viewModel?.IsChoiceStep == true)
        {
            RefreshPlatformsSummary();
        }
    }

    private void ApplyInitialStepIfRequested()
    {
        if (_initialStepApplied || _viewModel is null)
        {
            return;
        }

        _initialStepApplied = true;
        var param = StepParam.Trim();
        if (param.StartsWith("step", StringComparison.OrdinalIgnoreCase))
        {
            param = param[4..];
        }

        if (int.TryParse(param, CultureInfo.InvariantCulture, out var stepNumber)
            && stepNumber is >= 1 and <= OnboardingViewModel.TotalSteps)
        {
            _viewModel.CurrentStep = stepNumber - 1;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_viewModel is null)
            {
                return;
            }

            if (e.PropertyName is nameof(OnboardingViewModel.CurrentStep))
            {
                RenderStep(animateChips: _viewModel.IsChoiceStep);
            }
            else if (e.PropertyName is nameof(OnboardingViewModel.InterestCountText))
            {
                UpdateInterestCountText();
            }
            else if (e.PropertyName is nameof(OnboardingViewModel.PlatformCountText))
            {
                RefreshPlatformsSummary();
            }
        });
    }

    private void OnOnboardingCompleted(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _completionHandled, 1) != 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() => _ = ShowDonePanelAsync());
    }

    /// <summary>Populates and reveals the .ob-done summary: enabled platform names as chips and a
    /// lede naming platforms + picked interests (or "كل المجالات" when none were chosen).</summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OnboardingPage_ShowDonePanelAsync")]
    private async Task ShowDonePanelAsync()
    {
        try
        {
            var platformNames = _registry is null
                ? []
                : _registry.All
                    .Where(d => _enablement?.IsEnabled(d.Id).Value ?? true)
                    .Select(static d => d.DisplayNameAr.Value)
                    .ToList();

            var interestNames = _viewModel?.Interests
                .Where(static i => i.IsSelected)
                .Select(static i => i.LabelAr)
                .ToList() ?? [];

            _doneLede.Text = "سيبدأ الرصد والتنبيهات على " + string.Join("، ", platformNames) +
                (interestNames.Count > 0
                    ? " في مجالات: " + string.Join("، ", interestNames)
                    : " في كل المجالات");

            _doneChips.Children.Clear();
            foreach (var name in platformNames)
            {
                var chipLabel = new Label
                {
                    Text = name,
                    FontFamily = "TajawalBold",
                    FontSize = 12,
                    VerticalOptions = LayoutOptions.Center,
                };
                chipLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");
                var chip = new Border
                {
                    Margin = new Thickness(0, 0, 6, 6),
                    Padding = new Thickness(12, 6),
                    StrokeThickness = 1,
                    StrokeShape = new RoundRectangle { CornerRadius = 999 },
                    Content = chipLabel,
                };
                chip.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
                chip.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
                _doneChips.Children.Add(chip);
            }

            _donePanel.IsVisible = true;
            _footer.IsVisible = false;
            _haptics?.NotifySuccess();
            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("OnboardingPage.ShowDone"), ex);
            await NavigateHomeAsync();
        }
    }

    /// <summary>Primary done CTA: land on Home, then push the profile editor so the user can
    /// complete the quick profile the wizard offered.</summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OnboardingPage_CompleteToProfileEditAsync")]
    private async Task CompleteToProfileEditAsync()
    {
        try
        {
            await AppRoutes.NavigateAsync(AppRoutePath.From(PlainString.From("//HomePage")));
            await Shell.Current.GoToAsync("ProfileEditPage");
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("OnboardingPage.CompleteToProfileEdit"), ex);
            await NavigateHomeAsync();
        }
    }

    private void RenderStep(bool animateChips)
    {
        if (_viewModel is null)
        {
            return;
        }

        // Step counter kicker with highlighted step number in BrandInk.
        var stepNumSpan = new Span
        {
            Text = (_viewModel.CurrentStep + 1).ToString(CultureInfo.InvariantCulture),
            FontFamily = "TajawalExtraBold",
        };
        stepNumSpan.SetDynamicResource(Span.TextColorProperty, "BrandInk");

        var mutedBefore = new Span { Text = "الخطوة " };
        mutedBefore.SetDynamicResource(Span.TextColorProperty, "TextMuted");
        var mutedAfter = new Span { Text = $" من {OnboardingViewModel.TotalSteps}" };
        mutedAfter.SetDynamicResource(Span.TextColorProperty, "TextMuted");

        _stepCountLabel.FormattedText = new FormattedString
        {
            Spans = { mutedBefore, stepNumSpan, mutedAfter },
        };

        var isFinal = _viewModel.IsFinalStep;
        _countRow.HorizontalOptions = isFinal ? LayoutOptions.Center : LayoutOptions.Start;

        _badgeBorder.IsVisible = _viewModel.IsBadgeVisible;
        _badgeLabel.Text = _viewModel.BadgeText;

        // Title with marker-highlighted accent word.
        var before = _viewModel.TitleBefore.TrimEnd();
        var accent = _viewModel.TitleAccent.Trim();
        var after = _viewModel.TitleAfter.TrimStart();

        _titleBeforeLabel.Text = before.Length > 0 ? before + " " : string.Empty;
        _titleBeforeLabel.IsVisible = before.Length > 0;
        _titleAccentLabel.Text = accent;
        _titleAfterLabel.Text = after.Length > 0 ? " " + after : string.Empty;
        _titleAfterLabel.IsVisible = after.Length > 0;
        _titleHost.JustifyContent = isFinal ? FlexJustify.Center : FlexJustify.Start;

        _descLabel.Text = _viewModel.CurrentDescription;
        _descLabel.HorizontalOptions = isFinal ? LayoutOptions.Center : LayoutOptions.Start;
        _descLabel.HorizontalTextAlignment = isFinal ? TextAlignment.Center : TextAlignment.Start;

        _artContainer.IsVisible = _viewModel.HasIllustration;
        if (_viewModel.HasIllustration)
        {
            _artImage.StepImageFileName = _viewModel.CurrentIllustration;
        }

        _choicePanel.IsVisible = _viewModel.IsChoiceStep;
        if (_viewModel.IsChoiceStep)
        {
            RefreshPlatformsSummary();
            RenderInterests(animateChips);
        }

        _quickProfileCard.IsVisible = isFinal;

        // Keep back-button footprint on step 1 to match HTML visibility:hidden layout balance.
        _backButton.Opacity = _viewModel.CanGoBack ? 1.0 : 0.0;
        _backButton.InputTransparent = !_viewModel.CanGoBack;

        var nextLabel = isFinal ? "ابدأ" : "التالي";
        _nextText.Text = nextLabel;
        SemanticProperties.SetDescription(_nextButton, nextLabel);

        UpdateDots(_viewModel.CurrentStep);
    }

    private void RefreshPlatformsSummary()
    {
        if (_registry is null)
        {
            return;
        }

        var all = _registry.All;
        var enabled = all
            .Where(d => _enablement?.IsEnabled(d.Id).Value ?? true)
            .ToList();

        _platformCountLabel.Text = $"{enabled.Count} من {all.Count} مفعّلة — اضغط للتغيير";

        _platformTileStack.Children.Clear();
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        for (var i = 0; i < Math.Min(enabled.Count, MaxStackedPlatformTiles); i++)
        {
            var descriptor = enabled[i];
            var fillHex = (isDark ? descriptor.Brands.BrandDark : descriptor.Brands.Brand).ToString();
            var onHex = (isDark ? descriptor.Brands.OnBrandDark : descriptor.Brands.OnBrand).ToString();
            var fill = Color.TryParse(fillHex, out var parsedFill) ? parsedFill : Colors.Transparent;
            var onColor = Color.TryParse(onHex, out var parsedOn) ? parsedOn : Colors.White;

            View tileContent = SourceGlyphImage.TryLoad(descriptor) is { } icon
                ? new Image { Source = icon, Aspect = Aspect.AspectFit }
                : new Label
                {
                    Text = descriptor.RailGlyph.Value,
                    FontFamily = "TajawalExtraBold",
                    FontSize = 12,
                    TextColor = onColor,
                    HorizontalTextAlignment = TextAlignment.Center,
                    VerticalTextAlignment = TextAlignment.Center,
                };

            var tile = new Border
            {
                WidthRequest = 30,
                HeightRequest = 30,
                StrokeThickness = 2,
                StrokeShape = new RoundRectangle { CornerRadius = 9 },
                BackgroundColor = fill,
                Padding = 0,
                Margin = i == 0 ? new Thickness(0) : new Thickness(-8, 0, 0, 0),
                Content = tileContent,
            };
            tile.SetDynamicResource(Border.StrokeProperty, "SurfaceCardBrush");
            _platformTileStack.Children.Add(tile);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OnboardingPage_OpenPlatformsSheetAsync")]
    private async Task OpenPlatformsSheetAsync()
    {
        if (_isOpeningPlatforms || _sheetService is null)
        {
            return;
        }

        _isOpeningPlatforms = true;
        try
        {
            _haptics?.Selection();
            await _sheetService.ShowPlatformsManagerAsync(() =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    RefreshPlatformsSummary();
                    _viewModel?.RefreshPlatformColors();
                });
            });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("OnboardingPage.OpenPlatformsSheet"), ex);
        }
        finally
        {
            _isOpeningPlatforms = false;
        }
    }

    private void RenderInterests(bool animateChips)
    {
        if (_viewModel is null)
        {
            return;
        }

        UpdateInterestCountText();
        _interestChips.Children.Clear();

        var reduceMotion = MotionPreferences.IsReducedMotionRequested;
        var index = 0;
        foreach (var interest in _viewModel.Interests)
        {
            var captured = interest;
            var displayLabel = ShortInterestLabels.TryGetValue(captured.Value, out var shortName)
                ? shortName
                : captured.LabelAr;

            var label = new Label
            {
                Text = displayLabel,
                FontFamily = "TajawalBold",
                FontSize = 12.5,
                VerticalOptions = LayoutOptions.Center,
            };
            label.SetDynamicResource(Label.TextColorProperty, captured.IsSelected ? "BrandInk" : "TextSecondary");

            var chip = new Border
            {
                Margin = new Thickness(0, 0, 8, 8),
                MinimumHeightRequest = 38,
                Padding = new Thickness(14, 8),
                StrokeThickness = 1.5,
                StrokeShape = new RoundRectangle { CornerRadius = 999 },
                Content = label,
            };
            chip.SetDynamicResource(BackgroundColorProperty, captured.IsSelected ? "BrandSoft" : "SurfaceCard");
            chip.SetDynamicResource(Border.StrokeProperty, captured.IsSelected ? "BrandBrush" : "HairlineBrush");
            chip.Behaviors.Add(new PressableEffect());

            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                _haptics?.Selection();
                _viewModel.ToggleInterestCommand.Execute(captured);
                label.SetDynamicResource(Label.TextColorProperty, captured.IsSelected ? "BrandInk" : "TextSecondary");
                chip.SetDynamicResource(BackgroundColorProperty, captured.IsSelected ? "BrandSoft" : "SurfaceCard");
                chip.SetDynamicResource(Border.StrokeProperty, captured.IsSelected ? "BrandBrush" : "HairlineBrush");
                UpdateInterestCountText();
            };
            chip.GestureRecognizers.Add(tap);
            SemanticProperties.SetDescription(chip, displayLabel);
            _interestChips.Children.Add(chip);

            if (animateChips && !reduceMotion)
            {
                chip.Opacity = 0;
                chip.Scale = 0.92;
                _ = AnimateChipEntranceAsync(chip, index * 30);
            }

            index++;
        }
    }

    private void UpdateInterestCountText()
    {
        if (_viewModel is null)
        {
            return;
        }

        var selected = _viewModel.Interests.Count(static i => i.IsSelected);
        _interestCountLabel.Text = selected switch
        {
            0 => "كل المجالات",
            1 => "مجال واحد",
            2 => "مجالان",
            _ => $"{selected.ToString(CultureInfo.InvariantCulture)} مجالات",
        };
    }

    private static async Task AnimateChipEntranceAsync(View chip, int delayMs)
    {
        if (delayMs > 0)
        {
            await Task.Delay(delayMs);
        }

        await Task.WhenAll(
            chip.FadeToAsync(1, 200, Easing.CubicOut),
            chip.ScaleToAsync(1, 200, Easing.CubicOut));
    }

    private void UpdateDots(int currentStep)
    {
        var reduceMotion = MotionPreferences.IsReducedMotionRequested;
        for (var i = 0; i < _dots.Count; i++)
        {
            var (halo, dot) = _dots[i];
            var isActive = i == currentStep;
            var isDone = i < currentStep;
            var targetWidth = isActive ? 26d : 6d;

            if (isActive)
            {
                dot.SetFillToken("Brand");
                dot.Opacity = 1.0;
                halo.SetDynamicResource(BackgroundColorProperty, "BrandSoft");
            }
            else if (isDone)
            {
                dot.SetFillToken("Brand");
                dot.Opacity = 0.45;
                halo.BackgroundColor = Colors.Transparent;
            }
            else
            {
                dot.SetFillToken("Hairline");
                dot.Opacity = 1.0;
                halo.BackgroundColor = Colors.Transparent;
            }

            dot.AbortAnimation(DotAnimName);
            if (reduceMotion)
            {
                dot.WidthRequest = targetWidth;
            }
            else
            {
                var startWidth = dot.WidthRequest;
                var ticker = NonEmptyString.From(PlainString.From(DotAnimName));
                var anim = new Animation(
                    v => TickerGuard.Run(null, ticker, () => dot.WidthRequest = startWidth + ((targetWidth - startWidth) * v)),
                    0,
                    1);
                anim.Commit(dot, DotAnimName, 16, 200, Easing.CubicOut);
            }
        }
    }

    private async Task JumpToStepAsync(int targetStep)
    {
        if (_viewModel is null || _viewModel.IsTransitioning || targetStep == _viewModel.CurrentStep)
        {
            return;
        }

        if (targetStep is < 0 or >= OnboardingViewModel.TotalSteps)
        {
            return;
        }

        _haptics?.Selection();
        var forward = targetStep > _viewModel.CurrentStep;
        _viewModel.IsTransitioning = true;
        try
        {
            await AnimateStepExitAsync(forward);
            _viewModel.CurrentStep = targetStep;
            await AnimateStepEnterAsync(forward);
        }
        finally
        {
            _viewModel.IsTransitioning = false;
        }
    }

    private void SetNextBusy(bool busy)
    {
        _isFinishing = busy;
        _nextButton.InputTransparent = busy;
        _nextButton.Opacity = busy ? 0.72 : 1.0;
        _nextArrow.IsVisible = !busy;
        _nextSpinner.IsVisible = busy;
        _nextSpinner.IsRunning = busy;
    }

    private async Task AnimateStepExitAsync(bool forward)
    {
        if (MotionPreferences.IsReducedMotionRequested)
        {
            return;
        }

        var offset = forward ? -24d : 24d;
        await Task.WhenAll(
            _stage.TranslateToAsync(offset, 0, StepExitDurationMs, Easing.CubicIn),
            _stage.FadeToAsync(0, StepExitDurationMs, Easing.CubicIn));
    }

    private async Task AnimateStepEnterAsync(bool forward)
    {
        if (MotionPreferences.IsReducedMotionRequested)
        {
            _stage.TranslationX = 0;
            _stage.Opacity = 1;
            return;
        }

        _stage.TranslationX = forward ? 28d : -28d;
        _stage.Opacity = 0;
        await Task.WhenAll(
            _stage.TranslateToAsync(0, 0, StepEnterDurationMs, Easing.CubicOut),
            _stage.FadeToAsync(1, StepEnterDurationMs, Easing.CubicOut));
    }

    private void CancelAnimations()
    {
        _stage.AbortAnimation("TranslateTo");
        _stage.AbortAnimation("FadeTo");
        foreach (var (_, dot) in _dots)
        {
            dot.AbortAnimation(DotAnimName);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OnboardingPage_OnScrollDismissKeyboard")]
    private void OnScrollDismissKeyboard(object? sender, ScrolledEventArgs e)
    {
        if (Math.Abs(e.ScrollY - _lastScrollY) <= 6)
        {
            return;
        }

        _lastScrollY = e.ScrollY;
        try
        {
            foreach (var input in this.GetVisualTreeDescendants().OfType<InputView>())
            {
                if (input.IsFocused)
                {
                    input.Unfocus();
                }
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("OnboardingPage.Unfocus"), ex);
        }
    }

    private async Task GoBackStepAsync()
    {
        if (_viewModel is null || _viewModel.IsTransitioning || !_viewModel.CanGoBack)
        {
            return;
        }

        _haptics?.Selection();
        await _viewModel.BackCommand.ExecuteAsync(null);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OnboardingPage_SkipAndFinishAsync")]
    private async Task SkipAndFinishAsync()
    {
        // Mark completion handled BEFORE calling SkipCommand so OnOnboardingCompleted skips the
        // .ob-done panel and Skip lands directly on Home.
        Interlocked.Exchange(ref _completionHandled, 1);
        if (_viewModel is null)
        {
            await NavigateHomeAsync();
            return;
        }

        _haptics?.Selection();
        SetNextBusy(true);
        try
        {
            await _viewModel.SkipCommand.ExecuteAsync(null);
            await NavigateHomeAsync();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("OnboardingPage.Skip"), ex);
        }
        finally
        {
            SetNextBusy(false);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OnboardingPage_NextOrFinishAsync")]
    private async Task NextOrFinishAsync()
    {
        if (_viewModel is null || _viewModel.IsTransitioning || _isFinishing)
        {
            return;
        }

        _haptics?.ImpactLight();
        var finishing = _viewModel.IsFinalStep;
        if (finishing)
        {
            CaptureQuickProfileFields();
            SetNextBusy(true);
        }

        try
        {
            await _viewModel.NextCommand.ExecuteAsync(null);
            if (finishing)
            {
                _haptics?.NotifySuccess();
                if (Interlocked.Exchange(ref _completionHandled, 1) == 0)
                {
                    await NavigateHomeAsync();
                }
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("OnboardingPage.Next"), ex);
        }
        finally
        {
            if (finishing)
            {
                SetNextBusy(false);
            }
        }
    }

    /// <summary>Hands the quick-profile inputs to the view-model; <c>OnboardingStateService</c>
    /// merges them into <c>UserProfile</c> for every enabled source on completion (replacing the old
    /// per-source <c>local_profile_*</c> Preferences keys that nothing ever read back).</summary>
    private void CaptureQuickProfileFields()
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.PendingDisplayName = (_nameField.Text ?? string.Empty).Trim();
        _viewModel.PendingHeadline = (_headlineField.Text ?? string.Empty).Trim();
    }

    private static Label SectionTitle(string text)
    {
        var label = new Label
        {
            Text = text,
            FontFamily = "TajawalExtraBold",
            FontSize = 13.5,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        return label;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OnboardingPage_NavigateHomeAsync")]
    private static async Task NavigateHomeAsync()
    {
        try
        {
            await AppRoutes.NavigateAsync(AppRoutePath.From(PlainString.From("//HomePage")));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("OnboardingPage.NavigateHome"), ex);
        }
    }
}
