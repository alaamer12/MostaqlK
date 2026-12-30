using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Navigation;
using MostaqlK.Features.Home.ViewModels;
using MostaqlK.Features.Profile.ViewModels;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Chrome;
using MostaqlK.UI.Controls;
using MostaqlK.UI.Design;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.Feedback;
using MostaqlK.UI.PlatformComponents;
using MostaqlK.UI.PlatformComponents.Portrait;
using MostaqlK.UI.Sheets;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Profile.Views;

/// <summary>
/// Full-screen profile editor backed by shared <see cref="ProfileEntryViewModel"/>. Uses
/// chrome-less <see cref="AppInputField"/> inputs (no Android underlines), sequential keyboard
/// focus chaining, scroll-drag keyboard dismissal, and a dirty-form discard guard on both
/// <see cref="OnBackButtonPressed"/> and <see cref="MobileBackBar.OnBackOverride"/>.
/// </summary>
public sealed class ProfileEditPage : ContentPage
{
    private const int BioMaxLength = 280;

    private readonly ProfileEntryViewModel? _viewModel;
    private readonly IMobileSheetService? _sheets;
    private readonly IToastService? _toasts;
    private readonly IHapticService? _haptics;
    private readonly MobileChromeViewModel? _chrome;

    private readonly MobileBackBar _backBar;
    private readonly ScrollView _scroll;
    private readonly ContentView _stateHost = new() { IsVisible = false };
    private readonly AvatarStage _avatarStage;
    private readonly AppActionButton _removePhotoButton;
    private readonly AppInputField _usernameField;
    private readonly AppInputField _nameField;
    private readonly AppInputField _headlineField;
    private readonly AppInputField _bioField;
    private readonly AppInputField _speedDaysField;
    private readonly FlexLayout _budgetChips = new() { Wrap = FlexWrap.Wrap };
    private readonly Label _budgetHint = new() { FontFamily = "Tajawal", FontSize = 11.5 };
    private readonly FlexLayout _availabilityChips = new() { Wrap = FlexWrap.Wrap };
    private readonly Label _availabilityHint = new() { FontFamily = "Tajawal", FontSize = 11.5 };
    private readonly FlexLayout _interestsWrap = new() { Wrap = FlexWrap.Wrap };
    private readonly FlexLayout _skillsWrap = new() { Wrap = FlexWrap.Wrap };
    private readonly AppInputField _skillInputField;
    private readonly AppActionButton _saveButton;
    private readonly AppActionButton _cancelButton;

    private double _lastScrollY;
    private bool _isLoadingUi;
    private bool _isDirty;
    private bool _isPromptingDiscard;
    private bool _subscribed;

    public ProfileEditPage()
    {
        var services = IPlatformApplication.Current?.Services;
        _viewModel = services?.GetService<ProfileEntryViewModel>();
        _sheets = services?.GetService<IMobileSheetService>();
        _toasts = services?.GetService<IToastService>();
        _haptics = services?.GetService<IHapticService>();
        _chrome = services?.GetService<MobileChromeViewModel>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        _backBar = new MobileBackBar
        {
            Title = "تعديل الملف الشخصي",
            OnBackOverride = HandleBackOverrideAsync,
        };

        // Portrait stage + pick/remove actions.
        _avatarStage = new AvatarStage
        {
            Diameter = 116,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        _avatarStage.PickRequested += OnPickPhotoRequested;

        var pickPhotoButton = new AppActionButton
        {
            Text = "اختيار صورة",
            Variant = AppButtonVariant.Secondary,
        };
        pickPhotoButton.Clicked += OnPickPhotoRequested;

        _removePhotoButton = new AppActionButton
        {
            Text = "إزالة",
            Variant = AppButtonVariant.Ghost,
            IsVisible = false,
        };
        _removePhotoButton.Clicked += (_, _) =>
        {
            if (_viewModel is null || !_viewModel.ClearPhotoCommand.CanExecute(null))
            {
                return;
            }

            _haptics?.Selection();
            _viewModel.ClearPhotoCommand.Execute(null);
            SyncAvatar();
        };

        var avatarHint = new Label
        {
            Text = "اضغط الصورة لتغييرها — تُحفظ على جهازك فقط.",
            FontFamily = "Tajawal",
            FontSize = 12,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        avatarHint.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var avatarCard = CreateCard(new VerticalStackLayout
        {
            Spacing = 10,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                _avatarStage,
                avatarHint,
                new HorizontalStackLayout
                {
                    Spacing = 8,
                    HorizontalOptions = LayoutOptions.Center,
                    Children = { pickPhotoButton, _removePhotoButton },
                },
            },
        });

        // Chrome-less AppInputField controls with sequential keyboard focus chaining.
        _usernameField = new AppInputField
        {
            Label = "اسم المستخدم على المنصة",
            Placeholder = "مطلوب لقراءة ملفك من الموقع — مثال: amr",
            ReturnType = ReturnType.Next,
            IsClearable = true,
            MaxLength = 80,
            LeadingIconText = "\uf007",
            HelperText = "يُستخدم لقراءة ملفك على المنصة (يُقبل الرابط الكامل أيضًا).",
        };
        _nameField = new AppInputField
        {
            Label = "الاسم المعروض",
            Placeholder = "اكتب اسمك الكامل",
            ReturnType = ReturnType.Next,
            IsClearable = true,
            MaxLength = 80,
            LeadingIconText = "\uf007",
        };
        _headlineField = new AppInputField
        {
            Label = "المسمى أو التخصص",
            Placeholder = "مثال: مطوّر تطبيقات موبايل",
            ReturnType = ReturnType.Next,
            IsClearable = true,
            MaxLength = 100,
            LeadingIconText = "\uf0b1",
        };
        _bioField = new AppInputField
        {
            Label = "نبذة مختصرة",
            Placeholder = "عرّف بنفسك وخبراتك في سطور قليلة",
            IsMultiline = true,
            MaxLength = BioMaxLength,
            HelperText = $"0/{BioMaxLength}",
        };
        _speedDaysField = new AppInputField
        {
            Label = "تسليمك المعتاد (أيام)",
            Placeholder = "مثال: 7",
            Keyboard = Keyboard.Numeric,
            ReturnType = ReturnType.Done,
            IsClearable = true,
            MaxLength = 4,
            LeadingIconText = "\uf017",
            HelperText = "يُقارن بمدة المشاريع في الترشيح.",
        };

        // Focus chain: Username -> Name -> Headline -> Bio -> SpeedDays -> Done (dismiss only).
        _usernameField.NextFocusTarget = _nameField;
        _nameField.NextFocusTarget = _headlineField;
        _headlineField.NextFocusTarget = _bioField;
        _bioField.NextFocusTarget = _speedDaysField;
        _usernameField.Completed += (_, _) => _nameField.FocusInput();
        _nameField.Completed += (_, _) => _headlineField.FocusInput();
        _headlineField.Completed += (_, _) => _bioField.FocusInput();
        // ReturnType.Done on the last field only dismisses the keyboard — it must NOT submit the
        // form mid-edit (the old Completed->SaveAndCloseAsync fired a save on every Done press).

        _usernameField.TextChanged += OnIdentityFieldChanged;
        _nameField.TextChanged += OnIdentityFieldChanged;
        _headlineField.TextChanged += OnIdentityFieldChanged;
        _bioField.TextChanged += OnBioChanged;
        _speedDaysField.TextChanged += OnSpeedDaysChanged;

        var identityCard = CreateCard(new VerticalStackLayout
        {
            Spacing = 12,
            Children = { SectionTitle("الهوية والنبذة"), _usernameField, _nameField, _headlineField, _bioField, _speedDaysField },
        });

        // Target budget band (driven directly by ProfileEntryViewModel cells).
        _budgetHint.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        var budgetCard = CreateCard(new VerticalStackLayout
        {
            Spacing = 10,
            Children = { SectionTitle("نطاقك السعري المعتاد"), _budgetChips, _budgetHint },
        });

        // Availability — the 3-option chips ARE the control; a parallel binary switch used to
        // contradict them (e.g. «بعد أسبوع» rendered as off while stored as a real value).
        _availabilityHint.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        var availCard = CreateCard(new VerticalStackLayout
        {
            Spacing = 10,
            Children = { SectionTitle("حالة التوفر"), _availabilityChips, _availabilityHint },
        });

        // Interests — the shared category vocabulary, persisted as structured tags (R2.1).
        var interestsHint = new Label
        {
            Text = "تُشتق منها تصفية المشاريع تلقائيًا.",
            FontFamily = "Tajawal",
            FontSize = 11.5,
        };
        interestsHint.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var interestsCard = CreateCard(new VerticalStackLayout
        {
            Spacing = 10,
            Children = { SectionTitle("الاهتمامات"), _interestsWrap, interestsHint },
        });

        // Skills editor.
        _skillInputField = new AppInputField
        {
            Placeholder = "أضف مهارة جديدة...",
            ReturnType = ReturnType.Done,
            IsClearable = true,
            MaxLength = 50,
            LeadingIconText = "\uf067",
        };
        _skillInputField.Completed += (_, _) => AddSkill();

        var addSkillButton = new AppActionButton
        {
            Text = "إضافة",
            Variant = AppButtonVariant.Secondary,
            VerticalOptions = LayoutOptions.End,
        };
        addSkillButton.Clicked += (_, _) => AddSkill();

        var addSkillRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
            Children = { _skillInputField, addSkillButton },
        };
        Grid.SetColumn(addSkillButton, 1);

        var skillsHint = new Label
        {
            Text = "اضغط على علامة الإغلاق لحذف أي مهارة.",
            FontFamily = "Tajawal",
            FontSize = 11.5,
        };
        skillsHint.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var skillsCard = CreateCard(new VerticalStackLayout
        {
            Spacing = 10,
            Children = { SectionTitle("المهارات"), _skillsWrap, addSkillRow, skillsHint },
        });

        var formStack = new VerticalStackLayout
        {
            Padding = new Thickness(14, 12, 14, 24),
            Spacing = 12,
            Children = { avatarCard, identityCard, budgetCard, availCard, interestsCard, skillsCard },
        };

        var dismissTap = new TapGestureRecognizer();
        dismissTap.Tapped += (_, _) => UnfocusActiveInputs();
        formStack.GestureRecognizers.Add(dismissTap);

        _scroll = new ScrollView { Content = formStack };
        _scroll.Scrolled += OnScrollDismissKeyboard;

        // Sticky bottom action bar.
        _cancelButton = new AppActionButton
        {
            Text = "إلغاء",
            Variant = AppButtonVariant.Ghost,
        };
        _cancelButton.Clicked += async (_, _) => await HandleCancelTappedAsync();

        _saveButton = new AppActionButton
        {
            Text = "حفظ الملف",
            Variant = AppButtonVariant.Primary,
            HorizontalOptions = LayoutOptions.Fill,
        };
        _saveButton.Clicked += async (_, _) => await SaveAndCloseAsync();

        var bottomGrid = new Grid
        {
            Padding = new Thickness(14, 10, 14, 12),
            ColumnSpacing = 10,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            Children = { _cancelButton, _saveButton },
        };
        bottomGrid.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
        Grid.SetColumn(_saveButton, 1);

        var bottomHairline = new BoxView { HeightRequest = 1 };
        bottomHairline.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        var bottomBar = new VerticalStackLayout
        {
            Spacing = 0,
            Children = { bottomHairline, bottomGrid },
        };

        var bodyOverlay = new Grid
        {
            Children = { _scroll, _stateHost },
        };

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto),
            },
            Children = { _backBar, bodyOverlay, bottomBar },
        };
        Grid.SetRow(_backBar, 0);
        Grid.SetRow(bodyOverlay, 1);
        Grid.SetRow(bottomBar, 2);
        Content = root;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Subscribe();
        _ = LoadAsync();
    }

    protected override void OnDisappearing()
    {
        Unsubscribe();
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed()
    {
        if (HasUnsavedChanges)
        {
            _ = PromptDiscardAndPopAsync();
            return true;
        }

        return base.OnBackButtonPressed();
    }

    private bool HasUnsavedChanges => _isDirty || (_viewModel?.IsDirty ?? false);

    private void Subscribe()
    {
        if (_subscribed || _viewModel is null)
        {
            return;
        }

        _subscribed = true;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.Skills.CollectionChanged += OnSkillsCollectionChanged;
        _viewModel.Interests.CollectionChanged += OnInterestsCollectionChanged;
    }

    private void Unsubscribe()
    {
        if (!_subscribed || _viewModel is null)
        {
            return;
        }

        _subscribed = false;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.Skills.CollectionChanged -= OnSkillsCollectionChanged;
        _viewModel.Interests.CollectionChanged -= OnInterestsCollectionChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_viewModel is null)
            {
                return;
            }

            if (e.PropertyName is nameof(ProfileEntryViewModel.IsSaving))
            {
                _saveButton.IsLoading = _viewModel.IsSaving;
                _cancelButton.IsEnabled = !_viewModel.IsSaving;
            }
            else if (e.PropertyName is nameof(ProfileEntryViewModel.AvatarPhotoPath)
                or nameof(ProfileEntryViewModel.CompletenessRatio)
                or nameof(ProfileEntryViewModel.CompletenessBadgeText)
                or nameof(ProfileEntryViewModel.HasLiveSession)
                or nameof(ProfileEntryViewModel.InitialsText))
            {
                SyncAvatar();
            }
        });
    }

    private void OnSkillsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(RenderSkills);
    }

    private void OnInterestsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(RenderInterestChips);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProfileEditPage_LoadAsync")]
    private async Task LoadAsync()
    {
        if (_viewModel is null)
        {
            _scroll.IsVisible = false;
            _stateHost.IsVisible = true;
            _stateHost.Content = ScreenStates.Empty("تعذّر فتح المحرر", "خدمات الملف الشخصي غير مهيأة حاليًا.");
            return;
        }

        _isLoadingUi = true;
        _scroll.IsVisible = false;
        _stateHost.IsVisible = true;
        _stateHost.Content = ScreenStates.SkeletonBlock(5);

        try
        {
            // LoadAsync returns as soon as the LOCAL profile + snapshot are on disk — the session
            // probe runs detached inside the view-model, so the form unhides immediately instead of
            // sitting on the skeleton for the probe's whole network budget.
            await _viewModel.LoadAsync();

            var deliveryCell = GetCell(ProfileEntryViewModel.DeliveryKey);

            _usernameField.Text = _viewModel.Username ?? string.Empty;
            _nameField.Text = _viewModel.DisplayName ?? string.Empty;
            _headlineField.Text = _viewModel.Headline ?? string.Empty;
            _bioField.Text = _viewModel.Bio ?? string.Empty;
            _bioField.HelperText = $"{(_viewModel.Bio ?? string.Empty).Length}/{BioMaxLength}";
            _speedDaysField.Text = deliveryCell?.Value ?? string.Empty;
            _speedDaysField.ErrorText = string.Empty;

            RenderOptionChips(_budgetChips, _budgetHint, ProfileEntryViewModel.TargetBandKey);
            RenderOptionChips(_availabilityChips, _availabilityHint, ProfileEntryViewModel.AvailabilityKey);
            RenderInterestChips();
            RenderSkills();
            SyncAvatar();

            _isDirty = false;
            _stateHost.IsVisible = false;
            _scroll.IsVisible = true;
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfileEditPage.LoadAsync"), ex);
            _scroll.IsVisible = false;
            _stateHost.IsVisible = true;
            _stateHost.Content = ScreenStates.Error(
                "تعذّر تحميل بيانات الملف",
                "حاول إعادة فتح الصفحة.",
                "إعادة المحاولة",
                () => _ = LoadAsync());
        }
        finally
        {
            _isLoadingUi = false;
        }
    }

    private void OnIdentityFieldChanged(object? sender, TextChangedEventArgs e)
    {
        if (_isLoadingUi)
        {
            return;
        }

        _isDirty = true;
        SyncAvatar();
    }

    private void OnBioChanged(object? sender, TextChangedEventArgs e)
    {
        var len = e.NewTextValue?.Length ?? 0;
        _bioField.HelperText = $"{len}/{BioMaxLength}";
        if (!_isLoadingUi)
        {
            _isDirty = true;
        }
    }

    private void OnSpeedDaysChanged(object? sender, TextChangedEventArgs e)
    {
        if (_isLoadingUi || _viewModel is null)
        {
            return;
        }

        _isDirty = true;
        var raw = (e.NewTextValue ?? string.Empty).Trim();
        var cell = GetCell(ProfileEntryViewModel.DeliveryKey);
        if (string.IsNullOrEmpty(raw))
        {
            _speedDaysField.ErrorText = string.Empty;
            cell?.ClearCommand.Execute(null);
            return;
        }

        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
        {
            _speedDaysField.ErrorText = string.Empty;
            if (cell is not null)
            {
                cell.TypedNumber = parsed.ToString(CultureInfo.InvariantCulture);
                cell.CommitCommand.Execute(null);
            }
        }
        else
        {
            _speedDaysField.ErrorText = "أدخل عدد أيام صحيحًا أكبر من صفر.";
        }
    }

    private void RenderOptionChips(FlexLayout host, Label hint, string cellKey)
    {
        host.Children.Clear();
        var cell = GetCell(cellKey);
        if (cell is null)
        {
            return;
        }

        var hintText = string.Join(" · ", new[] { cell.SubAr, cell.SourceHintAr }
            .Where(static s => !string.IsNullOrWhiteSpace(s)));
        hint.Text = hintText;
        hint.IsVisible = hintText.Length > 0;

        foreach (var option in cell.Options)
        {
            var isSelected = string.Equals(cell.Value, option, StringComparison.Ordinal);
            var label = new Label
            {
                Text = option,
                FontFamily = "TajawalBold",
                FontSize = 12.5,
                VerticalOptions = LayoutOptions.Center,
            };
            label.SetDynamicResource(Label.TextColorProperty, isSelected ? "BrandInk" : "TextSecondary");

            var chip = new Border
            {
                Margin = new Thickness(0, 0, 8, 8),
                MinimumHeightRequest = 44,
                Padding = new Thickness(14, 8),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 11 },
                Content = label,
            };
            chip.SetDynamicResource(BackgroundColorProperty, isSelected ? "BrandSoft" : "SurfaceElevated");
            chip.SetDynamicResource(Border.StrokeProperty, isSelected ? "BrandBrush" : "HairlineBrush");
            chip.Behaviors.Add(new PressableEffect());

            var selectedOption = option;
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                _haptics?.Selection();
                if (string.Equals(cell.Value, selectedOption, StringComparison.Ordinal))
                {
                    cell.ClearCommand.Execute(null);
                }
                else
                {
                    cell.SelectedOption = selectedOption;
                    cell.CommitCommand.Execute(null);
                }

                _isDirty = true;
                RenderOptionChips(host, hint, cellKey);
            };
            chip.GestureRecognizers.Add(tap);
            SemanticProperties.SetDescription(chip, option);
            host.Children.Add(chip);
        }
    }

    private void RenderSkills()
    {
        _skillsWrap.Children.Clear();
        if (_viewModel is null)
        {
            return;
        }

        foreach (var skill in _viewModel.Skills)
        {
            var text = new Label
            {
                Text = skill.Name,
                FontFamily = "TajawalBold",
                FontSize = 12,
                VerticalOptions = LayoutOptions.Center,
            };
            text.SetDynamicResource(Label.TextColorProperty, "BrandInk");

            var removeIcon = new FaIcon
            {
                Icon = FaGlyph.Xmark,
                FontSize = 11,
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Center,
            };
            removeIcon.SetDynamicResource(Label.TextColorProperty, "BrandInk");

            var itemToRemove = skill;
            var removeTap = new TapGestureRecognizer();
            removeTap.Tapped += (_, _) =>
            {
                _haptics?.Selection();
                _viewModel.RemoveSkillCommand.Execute(itemToRemove);
                _isDirty = true;
            };

            var removeHit = new Border
            {
                WidthRequest = 44,
                HeightRequest = 44,
                MinimumWidthRequest = 44,
                MinimumHeightRequest = 44,
                BackgroundColor = Colors.Transparent,
                StrokeThickness = 0,
                Content = removeIcon,
            };
            removeHit.GestureRecognizers.Add(removeTap);
            SemanticProperties.SetDescription(removeHit, $"حذف {skill.Name}");

            var chip = new Border
            {
                Margin = new Thickness(0, 0, 7, 7),
                MinimumHeightRequest = 44,
                Padding = new Thickness(12, 0, 0, 0),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 10 },
                Content = new HorizontalStackLayout
                {
                    Spacing = 2,
                    VerticalOptions = LayoutOptions.Center,
                    Children = { text, removeHit },
                },
            };
            chip.SetDynamicResource(BackgroundColorProperty, "BrandSoft");
            chip.SetDynamicResource(Border.StrokeProperty, "BrandBrush");
            _skillsWrap.Children.Add(chip);
        }
    }

    /// <summary>Interest chips mirror <see cref="ProfileEntryViewModel.AvailableInterests"/>; a tap
    /// toggles the underlying tag through the view-model so slug+Arabic-label stay paired (R2.1).</summary>
    private void RenderInterestChips()
    {
        _interestsWrap.Children.Clear();
        if (_viewModel is null)
        {
            return;
        }

        foreach (var option in _viewModel.AvailableInterests)
        {
            var isSelected = option.IsSelected;
            var label = new Label
            {
                Text = (isSelected ? "✓ " : string.Empty) + option.LabelAr,
                FontFamily = "TajawalBold",
                FontSize = 12.5,
                VerticalOptions = LayoutOptions.Center,
            };
            label.SetDynamicResource(Label.TextColorProperty, isSelected ? "BrandInk" : "TextSecondary");

            var chip = new Border
            {
                Margin = new Thickness(0, 0, 8, 8),
                MinimumHeightRequest = 44,
                Padding = new Thickness(14, 8),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 11 },
                Content = label,
            };
            chip.SetDynamicResource(BackgroundColorProperty, isSelected ? "BrandSoft" : "SurfaceElevated");
            chip.SetDynamicResource(Border.StrokeProperty, isSelected ? "BrandBrush" : "HairlineBrush");
            chip.Behaviors.Add(new PressableEffect());

            var tapped = option;
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                _haptics?.Selection();
                _viewModel.ToggleInterestCommand.Execute(tapped);
                _isDirty = true;
                RenderInterestChips();
            };
            chip.GestureRecognizers.Add(tap);
            SemanticProperties.SetDescription(chip, option.LabelAr);
            _interestsWrap.Children.Add(chip);
        }
    }

    private void AddSkill()
    {
        if (_viewModel is null)
        {
            return;
        }

        var value = (_skillInputField.Text ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return;
        }

        _haptics?.Selection();
        _viewModel.NewSkillText = value;
        _viewModel.AddSkillCommand.Execute(null);
        _skillInputField.Text = string.Empty;
        _isDirty = true;
    }

    private void SyncAvatar()
    {
        if (_viewModel is null)
        {
            return;
        }

        _avatarStage.PhotoPath = _viewModel.AvatarPhotoPath;
        var currentName = (_nameField.Text ?? string.Empty).Trim();
        _avatarStage.Initials = !string.IsNullOrEmpty(currentName)
            ? ArabicNameFormatter.GetInitials(PlainString.From(currentName)).Value
            : _viewModel.InitialsText;
        _avatarStage.Ratio = _viewModel.HasCompleteness ? _viewModel.CompletenessRatio : 0d;
        _avatarStage.BadgeText = _viewModel.HasCompleteness ? _viewModel.CompletenessBadgeText : null;
        _avatarStage.HasSession = _viewModel.HasLiveSession;
        _removePhotoButton.IsVisible = _viewModel.HasAvatarPhoto;
    }

    private void OnPickPhotoRequested(object? sender, EventArgs e)
    {
        if (_viewModel is null || !_viewModel.ChoosePhotoCommand.CanExecute(null))
        {
            return;
        }

        _haptics?.Selection();
        _ = ExecutePhotoPickAsync();
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProfileEditPage_ExecutePhotoPickAsync")]
    private async Task ExecutePhotoPickAsync()
    {
        if (_viewModel is null)
        {
            return;
        }

        try
        {
            await _viewModel.ChoosePhotoCommand.ExecuteAsync(null);
            SyncAvatar();
            if (_viewModel.HasStatusMessage && _toasts is not null)
            {
                await _toasts.ShowAsync(_viewModel.StatusMessage);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfileEditPage.ChoosePhoto"), ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProfileEditPage_SaveAndCloseAsync")]
    private async Task SaveAndCloseAsync()
    {
        if (_viewModel is null || _viewModel.IsSaving)
        {
            return;
        }

        UnfocusActiveInputs();

        var rawDays = (_speedDaysField.Text ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(rawDays)
            && (!int.TryParse(rawDays, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0))
        {
            _speedDaysField.ErrorText = "أدخل عدد أيام صحيحًا أكبر من صفر.";
            _haptics?.NotifyWarning();
            _speedDaysField.FocusInput();
            return;
        }

        // Push field values into the shared view-model — identity fields + interests persist via
        // UserProfile.UpsertAsync, the speed-days cell via its CommitCommand (single write path).
        _viewModel.Username = (_usernameField.Text ?? string.Empty).Trim();
        _viewModel.DisplayName = (_nameField.Text ?? string.Empty).Trim();
        _viewModel.Headline = (_headlineField.Text ?? string.Empty).Trim();
        _viewModel.Bio = (_bioField.Text ?? string.Empty).Trim();
        var deliveryCell = GetCell(ProfileEntryViewModel.DeliveryKey);
        if (deliveryCell is not null)
        {
            deliveryCell.Value = rawDays;
            deliveryCell.CommitCommand.Execute(null);
        }

        _saveButton.IsLoading = true;
        try
        {
            var saved = await _viewModel.SaveAsync();
            if (!saved.Value || _viewModel.IsDirty)
            {
                _haptics?.NotifyWarning();
                if (_toasts is not null && _viewModel.HasStatusMessage)
                {
                    await _toasts.ShowAsync(_viewModel.StatusMessage);
                }

                return;
            }

            _isDirty = false;
            _haptics?.NotifySuccess();
            _chrome?.NotifyAvatarChanged();
            if (_toasts is not null)
            {
                await _toasts.ShowAsync("تم حفظ الملف الشخصي");
            }

            await PopPageAsync();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfileEditPage.Save"), ex);
            _haptics?.NotifyWarning();
            if (_toasts is not null)
            {
                await _toasts.ShowAsync("تعذّر حفظ الملف الشخصي");
            }
        }
        finally
        {
            _saveButton.IsLoading = false;
        }
    }

    private async Task<bool> HandleBackOverrideAsync()
    {
        if (!HasUnsavedChanges)
        {
            return false;
        }

        await PromptDiscardAndPopAsync();
        return true;
    }

    private async Task HandleCancelTappedAsync()
    {
        _haptics?.Selection();
        if (HasUnsavedChanges)
        {
            await PromptDiscardAndPopAsync();
            return;
        }

        await PopPageAsync();
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProfileEditPage_PromptDiscardAndPopAsync")]
    private async Task PromptDiscardAndPopAsync()
    {
        if (_isPromptingDiscard)
        {
            return;
        }

        _isPromptingDiscard = true;
        try
        {
            UnfocusActiveInputs();
            bool discard;
            if (_sheets is not null)
            {
                discard = await _sheets.ShowConfirmAsync(
                    "تجاهل التغييرات؟",
                    "لديك تعديلات غير محفوظة. هل تريد المغادرة دون حفظ؟",
                    "تجاهل",
                    "متابعة التعديل",
                    isDestructive: true);
            }
            else
            {
                discard = await DisplayAlertAsync(
                    "تجاهل التغييرات؟",
                    "لديك تعديلات غير محفوظة. هل تريد المغادرة دون حفظ؟",
                    "تجاهل",
                    "متابعة التعديل");
            }

            if (discard)
            {
                _isDirty = false;
                await PopPageAsync();
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfileEditPage.ConfirmDiscard"), ex);
        }
        finally
        {
            _isPromptingDiscard = false;
        }
    }

    private void OnScrollDismissKeyboard(object? sender, ScrolledEventArgs e)
    {
        if (Math.Abs(e.ScrollY - _lastScrollY) > 6)
        {
            _lastScrollY = e.ScrollY;
            UnfocusActiveInputs();
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProfileEditPage_UnfocusActiveInputs")]
    private void UnfocusActiveInputs()
    {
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
            InteractionLogger.Fault(PlainString.From("ProfileEditPage.Unfocus"), ex);
        }
    }

    private ProfileEditCell? GetCell(string key) =>
        _viewModel?.Cells.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.Ordinal));

    private static Border CreateCard(View content)
    {
        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(14),
            Content = content,
        };
        card.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
        card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        return card;
    }

    private static Label SectionTitle(string text)
    {
        var label = new Label
        {
            Text = text,
            FontFamily = "TajawalExtraBold",
            FontSize = 13.5,
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        return label;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ProfileEditPage_PopPageAsync")]
    private static async Task PopPageAsync()
    {
        try
        {
            if (Shell.Current is { } shell && shell.Navigation.NavigationStack.Count > 1)
            {
                await shell.GoToAsync("..");
            }
            else if (Shell.Current is { } fallbackShell)
            {
                await fallbackShell.GoToAsync("//HomePage");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfileEditPage.Pop"), ex);
        }
    }
}
