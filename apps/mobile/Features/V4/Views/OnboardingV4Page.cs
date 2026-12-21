using System.ComponentModel;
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
using MostaqlK.UI.Feedback;
using MostaqlK.UI.PlatformComponents;
using MostaqlK.UI.PlatformComponents.SourceRail;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.V4Screens;

/// <summary>
/// Multi-step onboarding flow backed by shared <see cref="OnboardingViewModel"/> (live platforms
/// from <see cref="SourceRegistry"/>, shared interest vocabulary, and <see cref="PlatformEnablement"/>).
/// Uses dynamic tokens only, <see cref="AppActionButton"/>, <see cref="CircleDot"/> step indicators,
/// <see cref="SmoothToggleSwitch"/>, <see cref="AppInputField"/>, and reduced-motion-aware
/// <c>ob-in</c> / <c>chip-in</c> transitions.
/// </summary>
[QueryProperty(nameof(StepParam), "step")]
public sealed class OnboardingV4Page : ContentPage
{
    private const string LocalNameKeyPrefix = "local_profile_display_name:";
    private const string LocalHeadlineKeyPrefix = "local_profile_headline:";
    private const string DotAnimName = "OnboardingV4_Dot";
    private const int StepEnterDurationMs = 260;
    private const int StepExitDurationMs = 160;

    private readonly OnboardingViewModel? _viewModel;
    private readonly OnboardingStateService? _stateService;
    private readonly SourceRegistry? _registry;
    private readonly GlobalAppStatusService? _globalStatus;
    private readonly IToastService? _toasts;
    private readonly IHapticService? _haptics;

    private readonly List<CircleDot> _dots = [];
    private readonly VerticalStackLayout _stage = new() { Spacing = 14, Padding = new Thickness(20, 10, 20, 24) };
    private readonly AppActionButton _skipButton;
    private readonly AppActionButton _backButton;
    private readonly AppActionButton _nextButton;
    private readonly Label _stepCountLabel;
    private readonly Border _badgeBorder;
    private readonly Label _badgeLabel;
    private readonly Label _titleLabel;
    private readonly Label _descLabel;
    private readonly Border _artContainer;
    private readonly OnboardingStepImage _artImage;
    private readonly VerticalStackLayout _choicePanel = new() { Spacing = 14, IsVisible = false };
    private readonly VerticalStackLayout _platformCards = new() { Spacing = 10 };
    private readonly Label _platformCountLabel;
    private readonly Label _interestCountLabel;
    private readonly FlexLayout _interestChips = new() { Wrap = FlexWrap.Wrap };
    private readonly Label _interestHintLabel;
    private readonly Label _lockNoticeLabel;
    private readonly VerticalStackLayout _quickProfileCard;
    private readonly AppInputField _nameField;
    private readonly AppInputField _headlineField;
    private readonly ScrollView _scroll;

    private double _lastScrollY;
    private bool _syncingSwitch;
    private bool _subscribed;
    private bool _initialStepApplied;
    private int _completionHandled;

    public string StepParam { get; set; } = string.Empty;

    public OnboardingV4Page()
    {
        var services = IPlatformApplication.Current?.Services;
        _viewModel = services?.GetService<OnboardingViewModel>();
        _stateService = services?.GetService<OnboardingStateService>();
        _registry = services?.GetService<SourceRegistry>();
        _globalStatus = services?.GetService<GlobalAppStatusService>();
        _toasts = services?.GetService<IToastService>();
        _haptics = services?.GetService<IHapticService>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        // Top strip: Skip button + CircleDot step progress indicators.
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
            var dot = CircleDot.Create(8, "Hairline");
            _dots.Add(dot);
            dotsHost.Children.Add(dot);
        }

        var topBar = new Grid
        {
            Padding = new Thickness(12, 10, 16, 6),
            MinimumHeightRequest = 52,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            Children = { _skipButton, dotsHost },
        };
        Grid.SetColumn(dotsHost, 1);

        // Stage header elements.
        _stepCountLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        _stepCountLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var leftRule = new BoxView { WidthRequest = 22, HeightRequest = 1, VerticalOptions = LayoutOptions.Center };
        leftRule.SetDynamicResource(BoxView.ColorProperty, "Hairline");
        var rightRule = new BoxView { WidthRequest = 22, HeightRequest = 1, VerticalOptions = LayoutOptions.Center };
        rightRule.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        var countRow = new HorizontalStackLayout
        {
            Spacing = 8,
            Children = { leftRule, _stepCountLabel, rightRule },
        };

        _badgeLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        _badgeLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        _badgeBorder = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(12, 5),
            HorizontalOptions = LayoutOptions.Start,
            Content = new HorizontalStackLayout
            {
                Spacing = 7,
                Children = { CircleDot.Create(7, "Brand"), _badgeLabel },
            },
        };
        _badgeBorder.SetDynamicResource(BackgroundColorProperty, "BrandSoft");
        _badgeBorder.SetDynamicResource(Border.StrokeProperty, "BrandBrush");

        _titleLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 25,
            LineHeight = 1.45,
        };
        _titleLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        _descLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 14,
            LineHeight = 1.85,
        };
        _descLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

        _artImage = new OnboardingStepImage
        {
            Aspect = Aspect.AspectFill,
            HeightRequest = 250,
            HorizontalOptions = LayoutOptions.Fill,
        };
        _artContainer = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 20 },
            Padding = new Thickness(0),
            Margin = new Thickness(0, 6, 0, 0),
            Content = _artImage,
        };
        _artContainer.SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");
        _artContainer.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");

        // Choice step (platforms from SourceRegistry + shared interests).
        _platformCountLabel = new Label { FontFamily = "TajawalMedium", FontSize = 11.5, VerticalOptions = LayoutOptions.Center };
        _platformCountLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var platformsHeader = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            Children =
            {
                SectionTitle("المنصات"),
                _platformCountLabel,
            },
        };
        Grid.SetColumn(_platformCountLabel, 1);

        _lockNoticeLabel = new Label
        {
            Text = "يجب إبقاء منصة واحدة مفعّلة على الأقل.",
            FontFamily = "TajawalBold",
            FontSize = 12,
            IsVisible = false,
        };
        _lockNoticeLabel.SetDynamicResource(Label.TextColorProperty, "Warning");

        _interestCountLabel = new Label { FontFamily = "TajawalMedium", FontSize = 11.5, VerticalOptions = LayoutOptions.Center };
        _interestCountLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var interestsHeader = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            Margin = new Thickness(0, 6, 0, 0),
            Children =
            {
                SectionTitle("مجالات الاهتمام"),
                _interestCountLabel,
            },
        };
        Grid.SetColumn(_interestCountLabel, 1);

        _interestHintLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 12,
            LineHeight = 1.6,
        };
        _interestHintLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        _choicePanel.Children.Add(platformsHeader);
        _choicePanel.Children.Add(_platformCards);
        _choicePanel.Children.Add(_lockNoticeLabel);
        _choicePanel.Children.Add(interestsHeader);
        _choicePanel.Children.Add(_interestChips);
        _choicePanel.Children.Add(_interestHintLabel);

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

        _stage.Children.Add(countRow);
        _stage.Children.Add(_badgeBorder);
        _stage.Children.Add(_titleLabel);
        _stage.Children.Add(_descLabel);
        _stage.Children.Add(_artContainer);
        _stage.Children.Add(_choicePanel);
        _stage.Children.Add(_quickProfileCard);

        _scroll = new ScrollView { Content = _stage };
        _scroll.Scrolled += OnScrollDismissKeyboard;

        // Bottom bar: Back Ghost + Next/Finish Primary AppActionButton.
        _backButton = new AppActionButton
        {
            Text = "السابق",
            Variant = AppButtonVariant.Ghost,
            IsVisible = false,
        };
        _backButton.Clicked += async (_, _) => await GoBackStepAsync();

        _nextButton = new AppActionButton
        {
            Text = "التالي",
            Variant = AppButtonVariant.Primary,
            HorizontalOptions = LayoutOptions.Fill,
        };
        _nextButton.Clicked += async (_, _) => await NextOrFinishAsync();

        var footGrid = new Grid
        {
            Padding = new Thickness(16, 12, 16, 14),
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
        Content = root;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Subscribe();

        if (_viewModel is null)
        {
            _scroll.Content = V4States.Empty(
                "الإعداد الأولي غير متاح",
                "تعذّر تهيئة معالج الإعداد الآن.",
                "الانتقال للرئيسية",
                () => _ = NavigateHomeAsync());
            return;
        }

        ApplyInitialStepIfRequested();
        RenderStep(animateChips: _viewModel.IsChoiceStep);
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

        if (int.TryParse(param, out var stepNumber)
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
            else if (e.PropertyName is nameof(OnboardingViewModel.PlatformCountText))
            {
                _platformCountLabel.Text = _viewModel.PlatformCountText;
            }
            else if (e.PropertyName is nameof(OnboardingViewModel.InterestCountText))
            {
                _interestCountLabel.Text = _viewModel.InterestCountText;
            }
            else if (e.PropertyName is nameof(OnboardingViewModel.InterestHintText))
            {
                _interestHintLabel.Text = _viewModel.InterestHintText;
            }
            else if (e.PropertyName is nameof(OnboardingViewModel.LockNoticeVisible))
            {
                _lockNoticeLabel.IsVisible = _viewModel.LockNoticeVisible;
            }
        });
    }

    private void OnOnboardingCompleted(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _completionHandled, 1) != 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() => _ = NavigateHomeAsync());
    }

    private void RenderStep(bool animateChips)
    {
        if (_viewModel is null)
        {
            return;
        }

        _stepCountLabel.Text = $"الخطوة {_viewModel.CurrentStep + 1} من {OnboardingViewModel.TotalSteps}";
        _badgeBorder.IsVisible = _viewModel.IsBadgeVisible;
        _badgeLabel.Text = _viewModel.BadgeText;

        var titleFormatted = new FormattedString();
        titleFormatted.Spans.Add(new Span { Text = _viewModel.TitleBefore });
        var accentSpan = new Span { Text = _viewModel.TitleAccent };
        accentSpan.SetDynamicResource(Span.TextColorProperty, "BrandInk");
        titleFormatted.Spans.Add(accentSpan);
        titleFormatted.Spans.Add(new Span { Text = _viewModel.TitleAfter });
        _titleLabel.FormattedText = titleFormatted;

        _descLabel.Text = _viewModel.CurrentDescription;

        _artContainer.IsVisible = _viewModel.HasIllustration;
        if (_viewModel.HasIllustration)
        {
            _artImage.StepImageFileName = _viewModel.CurrentIllustration;
        }

        _choicePanel.IsVisible = _viewModel.IsChoiceStep;
        if (_viewModel.IsChoiceStep)
        {
            RenderPlatforms();
            RenderInterests(animateChips);
        }

        _quickProfileCard.IsVisible = _viewModel.IsFinalStep;
        _backButton.IsVisible = _viewModel.CanGoBack;
        _nextButton.Text = _viewModel.NextLabel;

        UpdateDots(_viewModel.CurrentStep);
    }

    private void RenderPlatforms()
    {
        if (_viewModel is null)
        {
            return;
        }

        _platformCountLabel.Text = _viewModel.PlatformCountText;
        _lockNoticeLabel.IsVisible = _viewModel.LockNoticeVisible;
        _platformCards.Children.Clear();

        foreach (var item in _viewModel.Platforms)
        {
            var descriptor = _registry?.Get(item.Id);
            var tile = BuildPlatformTile(item, descriptor);

            var nameLabel = new Label
            {
                Text = item.NameAr,
                FontFamily = "TajawalExtraBold",
                FontSize = 14,
            };
            nameLabel.SetDynamicResource(Label.TextColorProperty, item.IsEnabled ? "BrandInk" : "TextPrimary");

            var subLabel = new Label
            {
                Text = $"{item.StateText} · {item.CadenceText}",
                FontFamily = "TajawalMedium",
                FontSize = 11.5,
            };
            subLabel.SetDynamicResource(Label.TextColorProperty, item.IsEnabled ? "Positive" : "TextMuted");

            var info = new VerticalStackLayout
            {
                Spacing = 2,
                VerticalOptions = LayoutOptions.Center,
                Children = { nameLabel, subLabel },
            };

            var toggle = new SmoothToggleSwitch
            {
                IsOn = item.IsEnabled,
                VerticalOptions = LayoutOptions.Center,
            };
            var captured = item;
            toggle.Toggled += (_, value) =>
            {
                if (_syncingSwitch)
                {
                    return;
                }

                _viewModel.SetPlatformEnabled(captured, PlainBool.From(value));
                if (toggle.IsOn != captured.IsEnabled)
                {
                    _syncingSwitch = true;
                    toggle.IsOn = captured.IsEnabled;
                    _syncingSwitch = false;
                    _haptics?.NotifyWarning();
                    if (_toasts is not null)
                    {
                        _ = _toasts.ShowAsync("يجب إبقاء منصة واحدة مفعّلة على الأقل");
                    }
                }
                else
                {
                    nameLabel.SetDynamicResource(Label.TextColorProperty, captured.IsEnabled ? "BrandInk" : "TextPrimary");
                    subLabel.Text = $"{captured.StateText} · {captured.CadenceText}";
                    subLabel.SetDynamicResource(Label.TextColorProperty, captured.IsEnabled ? "Positive" : "TextMuted");
                }
            };

            var grid = new Grid
            {
                ColumnSpacing = 12,
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                },
                Children = { tile, info, toggle },
            };
            Grid.SetColumn(info, 1);
            Grid.SetColumn(toggle, 2);

            var card = new Border
            {
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 15 },
                Padding = new Thickness(12, 11),
                Content = grid,
            };
            card.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
            card.SetDynamicResource(Border.StrokeProperty, item.IsEnabled ? "BrandBrush" : "HairlineBrush");
            _platformCards.Children.Add(card);
        }
    }

    private static Border BuildPlatformTile(PlatformChoiceItem item, ISourceDescriptor? descriptor)
    {
        View content = descriptor is not null && SourceGlyphImage.TryLoad(descriptor) is { } icon
            ? new Image { Source = icon, Aspect = Aspect.AspectFit }
            : new Label
            {
                Text = item.Glyph,
                FontFamily = "TajawalBlack",
                FontSize = 16,
                TextColor = item.GlyphOnText,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            };

        return new Border
        {
            WidthRequest = 42,
            HeightRequest = 42,
            StrokeThickness = 0,
            BackgroundColor = item.GlyphFill,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            VerticalOptions = LayoutOptions.Center,
            Content = content,
        };
    }

    private void RenderInterests(bool animateChips)
    {
        if (_viewModel is null)
        {
            return;
        }

        _interestCountLabel.Text = _viewModel.InterestCountText;
        _interestHintLabel.Text = _viewModel.InterestHintText;
        _interestChips.Children.Clear();

        var reduceMotion = MotionPreferences.IsReducedMotionRequested;
        var index = 0;
        foreach (var interest in _viewModel.Interests)
        {
            var captured = interest;
            var label = new Label
            {
                Text = captured.LabelAr,
                FontFamily = "TajawalBold",
                FontSize = 12.5,
                VerticalOptions = LayoutOptions.Center,
            };
            label.SetDynamicResource(Label.TextColorProperty, captured.IsSelected ? "BrandInk" : "TextSecondary");

            var chip = new Border
            {
                Margin = new Thickness(0, 0, 8, 8),
                MinimumHeightRequest = 40,
                Padding = new Thickness(14, 8),
                StrokeThickness = 1,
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
                _interestCountLabel.Text = _viewModel.InterestCountText;
                _interestHintLabel.Text = _viewModel.InterestHintText;
            };
            chip.GestureRecognizers.Add(tap);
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
            var dot = _dots[i];
            var isActive = i == currentStep;
            var targetWidth = isActive ? 24d : 8d;

            dot.SetFillToken(isActive ? "Brand" : i < currentStep ? "BrandSoft" : "Hairline");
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
        foreach (var dot in _dots)
        {
            dot.AbortAnimation(DotAnimName);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OnboardingV4Page_OnScrollDismissKeyboard")]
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
            InteractionLogger.Fault(PlainString.From("OnboardingV4Page.Unfocus"), ex);
        }
    }

    private async Task GoBackStepAsync()
    {
        if (_viewModel is null || _viewModel.IsTransitioning)
        {
            return;
        }

        _haptics?.Selection();
        await _viewModel.BackCommand.ExecuteAsync(null);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OnboardingV4Page_SkipAndFinishAsync")]
    private async Task SkipAndFinishAsync()
    {
        if (_viewModel is null)
        {
            await NavigateHomeAsync();
            return;
        }

        _haptics?.Selection();
        _nextButton.IsLoading = true;
        try
        {
            await _viewModel.SkipCommand.ExecuteAsync(null);
            if (Interlocked.Exchange(ref _completionHandled, 1) == 0)
            {
                await NavigateHomeAsync();
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("OnboardingV4Page.Skip"), ex);
        }
        finally
        {
            _nextButton.IsLoading = false;
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OnboardingV4Page_NextOrFinishAsync")]
    private async Task NextOrFinishAsync()
    {
        if (_viewModel is null || _viewModel.IsTransitioning)
        {
            return;
        }

        _haptics?.ImpactLight();
        var finishing = _viewModel.IsFinalStep;
        if (finishing)
        {
            SaveQuickProfileFields();
            _nextButton.IsLoading = true;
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
            InteractionLogger.Fault(PlainString.From("OnboardingV4Page.Next"), ex);
        }
        finally
        {
            if (finishing)
            {
                _nextButton.IsLoading = false;
            }
        }
    }

    private void SaveQuickProfileFields()
    {
        var sourceKey = _globalStatus?.ActiveSource.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(sourceKey))
        {
            return;
        }

        var name = (_nameField.Text ?? string.Empty).Trim();
        var headline = (_headlineField.Text ?? string.Empty).Trim();
        if (name.Length > 0)
        {
            Preferences.Default.Set(LocalNameKeyPrefix + sourceKey, name);
        }

        if (headline.Length > 0)
        {
            Preferences.Default.Set(LocalHeadlineKeyPrefix + sourceKey, headline);
        }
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

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "OnboardingV4Page_NavigateHomeAsync")]
    private static async Task NavigateHomeAsync()
    {
        try
        {
            await AppRoutes.NavigateAsync(AppRoutePath.From(PlainString.From("//HomePage")));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("OnboardingV4Page.NavigateHome"), ex);
        }
    }
}
