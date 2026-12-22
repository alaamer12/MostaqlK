using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Microsoft.Maui.Storage;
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
    private const string LocalNameKeyPrefix = "local_profile_display_name:";
    private const string LocalHeadlineKeyPrefix = "local_profile_headline:";
    private const string LocalBioKeyPrefix = "local_profile_bio:";
    private const int BioMaxLength = 280;

    private readonly ProfileEntryViewModel? _viewModel;
    private readonly GlobalAppStatusService? _globalStatus;
    private readonly IMobileSheetService? _sheets;
    private readonly IToastService? _toasts;
    private readonly IHapticService? _haptics;

    private readonly MobileBackBar _backBar;
    private readonly ScrollView _scroll;
    private readonly ContentView _stateHost = new() { IsVisible = false };
    private readonly AvatarStage _avatarStage;
    private readonly AppActionButton _removePhotoButton;
    private readonly AppInputField _nameField;
    private readonly AppInputField _headlineField;
    private readonly AppInputField _bioField;
    private readonly AppInputField _speedDaysField;
    private readonly FlexLayout _budgetChips = new() { Wrap = FlexWrap.Wrap };
    private readonly FlexLayout _availabilityChips = new() { Wrap = FlexWrap.Wrap };
    private readonly SmoothToggleSwitch _availabilitySwitch;
    private readonly FlexLayout _skillsWrap = new() { Wrap = FlexWrap.Wrap };
    private readonly AppInputField _skillInputField;
    private readonly AppActionButton _saveButton;
    private readonly AppActionButton _cancelButton;

    private string _activeSourceKey = string.Empty;
    private double _lastScrollY;
    private bool _isLoadingUi;
    private bool _isDirty;
    private bool _isPromptingDiscard;
    private bool _syncingAvailability;
    private bool _subscribed;

    public ProfileEditPage()
    {
        var services = IPlatformApplication.Current?.Services;
        _viewModel = services?.GetService<ProfileEntryViewModel>();
        _globalStatus = services?.GetService<GlobalAppStatusService>();
        _sheets = services?.GetService<IMobileSheetService>();
        _toasts = services?.GetService<IToastService>();
        _haptics = services?.GetService<IHapticService>();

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

        // Focus chain: Name -> Headline -> Bio -> SpeedDays -> Save.
        _nameField.NextFocusTarget = _headlineField;
        _headlineField.NextFocusTarget = _bioField;
        _nameField.Completed += (_, _) => _headlineField.FocusInput();
        _headlineField.Completed += (_, _) => _bioField.FocusInput();
        _speedDaysField.Completed += async (_, _) => await SaveAndCloseAsync();

        _nameField.TextChanged += OnIdentityFieldChanged;
        _headlineField.TextChanged += OnIdentityFieldChanged;
        _bioField.TextChanged += OnBioChanged;
        _speedDaysField.TextChanged += OnSpeedDaysChanged;

        var identityCard = CreateCard(new VerticalStackLayout
        {
            Spacing = 12,
            Children = { SectionTitle("الهوية والنبذة"), _nameField, _headlineField, _bioField, _speedDaysField },
        });

        // Target budget band + Availability (driven directly by ProfileEntryViewModel cells).
        var budgetCard = CreateCard(new VerticalStackLayout
        {
            Spacing = 10,
            Children = { SectionTitle("نطاقك السعري المعتاد"), _budgetChips },
        });

        _availabilitySwitch = new SmoothToggleSwitch();
        _availabilitySwitch.Toggled += OnAvailabilitySwitchToggled;

        var availSwitchLabel = new Label
        {
            Text = "متاح لاستقبال مشاريع جديدة",
            FontFamily = "TajawalBold",
            FontSize = 13.5,
            VerticalOptions = LayoutOptions.Center,
        };
        availSwitchLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var availHeader = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 12,
            MinimumHeightRequest = 44,
            Children = { availSwitchLabel, _availabilitySwitch },
        };
        Grid.SetColumn(_availabilitySwitch, 1);

        var availCard = CreateCard(new VerticalStackLayout
        {
            Spacing = 10,
            Children = { SectionTitle("حالة التوفر"), availHeader, _availabilityChips },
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
            Children = { avatarCard, identityCard, budgetCard, availCard, skillsCard },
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
            _activeSourceKey = _globalStatus?.ActiveSource.ToString() ?? string.Empty;
            await _viewModel.LoadAsync();

            var savedName = ReadLocalField(LocalNameKeyPrefix);
            var savedHeadline = ReadLocalField(LocalHeadlineKeyPrefix);
            var savedBio = ReadLocalField(LocalBioKeyPrefix);
            var deliveryCell = GetCell(ProfileEntryViewModel.DeliveryKey);

            _nameField.Text = savedName;
            _headlineField.Text = savedHeadline;
            _bioField.Text = savedBio;
            _bioField.HelperText = $"{savedBio.Length}/{BioMaxLength}";
            _speedDaysField.Text = deliveryCell?.Value ?? string.Empty;
            _speedDaysField.ErrorText = string.Empty;

            RenderOptionChips(_budgetChips, ProfileEntryViewModel.TargetBandKey);
            RenderOptionChips(_availabilityChips, ProfileEntryViewModel.AvailabilityKey);
            SyncAvailabilitySwitch();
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

    private void OnAvailabilitySwitchToggled(object? sender, bool isOn)
    {
        if (_isLoadingUi || _syncingAvailability)
        {
            return;
        }

        var cell = GetCell(ProfileEntryViewModel.AvailabilityKey);
        if (cell is null || cell.Options.Count == 0)
        {
            return;
        }

        var target = isOn ? cell.Options[0] : (cell.Options.Count > 1 ? cell.Options[1] : cell.Options[0]);
        cell.SelectedOption = target;
        cell.CommitCommand.Execute(null);
        _isDirty = true;
        RenderOptionChips(_availabilityChips, ProfileEntryViewModel.AvailabilityKey);
    }

    private void SyncAvailabilitySwitch()
    {
        var cell = GetCell(ProfileEntryViewModel.AvailabilityKey);
        _syncingAvailability = true;
        try
        {
            _availabilitySwitch.IsOn = cell is { HasValue: true }
                && cell.Options.Count > 0
                && string.Equals(cell.Value, cell.Options[0], StringComparison.Ordinal);
        }
        finally
        {
            _syncingAvailability = false;
        }
    }

    private void RenderOptionChips(FlexLayout host, string cellKey)
    {
        host.Children.Clear();
        var cell = GetCell(cellKey);
        if (cell is null)
        {
            return;
        }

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
                RenderOptionChips(host, cellKey);
                if (string.Equals(cellKey, ProfileEntryViewModel.AvailabilityKey, StringComparison.Ordinal))
                {
                    SyncAvailabilitySwitch();
                }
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
            ? ExtractInitials(currentName)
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

        _saveButton.IsLoading = true;
        try
        {
            WriteLocalField(LocalNameKeyPrefix, _nameField.Text ?? string.Empty);
            WriteLocalField(LocalHeadlineKeyPrefix, _headlineField.Text ?? string.Empty);
            WriteLocalField(LocalBioKeyPrefix, _bioField.Text ?? string.Empty);

            await _viewModel.SaveAsync();
            if (_viewModel.IsDirty)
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

    private string ReadLocalField(string prefix) =>
        string.IsNullOrWhiteSpace(_activeSourceKey)
            ? string.Empty
            : Preferences.Default.Get(prefix + _activeSourceKey, string.Empty).Trim();

    private void WriteLocalField(string prefix, string value)
    {
        if (string.IsNullOrWhiteSpace(_activeSourceKey))
        {
            return;
        }

        Preferences.Default.Set(prefix + _activeSourceKey, value.Trim());
    }

    private static string? ExtractInitials(string fullName)
    {
        var words = fullName.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return null;
        }

        return words.Length == 1
            ? words[0].Length <= 2 ? words[0] : words[0][..2]
            : new string([words[0][0], words[1][0]]);
    }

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
                await fallbackShell.GoToAsync("//MainWindowPage");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfileEditPage.Pop"), ex);
        }
    }
}
