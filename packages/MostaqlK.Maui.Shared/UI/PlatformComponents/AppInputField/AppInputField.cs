using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Types.Primitives;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Labelled form input wrapping <see cref="AppEntry"/> (single-line) or <see cref="AppEditor"/>
/// (multiline) with animated focus/error border, optional leading <c>FASolid</c> icon, optional
/// 44x44 clear button, helper text, and accessible inline error announcement.
/// </summary>
public class AppInputField : ContentView
{
    private const string BorderThicknessAnimName = "AppInputField_BorderThickness";

    public static readonly BindableProperty LabelProperty = BindableProperty.Create(
        nameof(Label),
        typeof(string),
        typeof(AppInputField),
        string.Empty,
        propertyChanged: (b, _, _) => ((AppInputField)b).UpdateHeader());

    public static readonly BindableProperty PlaceholderProperty = BindableProperty.Create(
        nameof(Placeholder),
        typeof(string),
        typeof(AppInputField),
        string.Empty,
        propertyChanged: (b, _, _) => ((AppInputField)b).SyncInputProperties());

    public static readonly BindableProperty TextProperty = BindableProperty.Create(
        nameof(Text),
        typeof(string),
        typeof(AppInputField),
        string.Empty,
        BindingMode.TwoWay,
        propertyChanged: OnTextPropertyChanged);

    public static readonly BindableProperty ErrorTextProperty = BindableProperty.Create(
        nameof(ErrorText),
        typeof(string),
        typeof(AppInputField),
        string.Empty,
        propertyChanged: (b, _, _) => ((AppInputField)b).UpdateFeedbackAndBorder());

    public static readonly BindableProperty HelperTextProperty = BindableProperty.Create(
        nameof(HelperText),
        typeof(string),
        typeof(AppInputField),
        string.Empty,
        propertyChanged: (b, _, _) => ((AppInputField)b).UpdateFeedbackAndBorder());

    public static readonly BindableProperty IsMultilineProperty = BindableProperty.Create(
        nameof(IsMultiline),
        typeof(bool),
        typeof(AppInputField),
        false,
        propertyChanged: (b, _, _) => ((AppInputField)b).RebuildInputControl());

    public static readonly BindableProperty KeyboardProperty = BindableProperty.Create(
        nameof(Keyboard),
        typeof(Keyboard),
        typeof(AppInputField),
        Keyboard.Default,
        propertyChanged: (b, _, _) => ((AppInputField)b).SyncInputProperties());

    public static readonly BindableProperty ReturnTypeProperty = BindableProperty.Create(
        nameof(ReturnType),
        typeof(ReturnType),
        typeof(AppInputField),
        ReturnType.Default,
        propertyChanged: (b, _, _) => ((AppInputField)b).SyncInputProperties());

    public static readonly BindableProperty NextFocusTargetProperty = BindableProperty.Create(
        nameof(NextFocusTarget),
        typeof(VisualElement),
        typeof(AppInputField),
        propertyChanged: (b, _, _) => ((AppInputField)b).SyncInputProperties());

    public static readonly BindableProperty IsClearableProperty = BindableProperty.Create(
        nameof(IsClearable),
        typeof(bool),
        typeof(AppInputField),
        false,
        propertyChanged: (b, _, _) => ((AppInputField)b).UpdateClearVisibility());

    public static readonly BindableProperty IsReadOnlyProperty = BindableProperty.Create(
        nameof(IsReadOnly),
        typeof(bool),
        typeof(AppInputField),
        false,
        propertyChanged: (b, _, _) =>
        {
            var self = (AppInputField)b;
            self.SyncInputProperties();
            self.UpdateClearVisibility();
        });

    public static readonly BindableProperty MaxLengthProperty = BindableProperty.Create(
        nameof(MaxLength),
        typeof(int),
        typeof(AppInputField),
        int.MaxValue,
        propertyChanged: (b, _, _) => ((AppInputField)b).SyncInputProperties());

    public static readonly BindableProperty LeadingIconTextProperty = BindableProperty.Create(
        nameof(LeadingIconText),
        typeof(string),
        typeof(AppInputField),
        string.Empty,
        propertyChanged: (b, _, _) => ((AppInputField)b).UpdateLeadingIcon());

    private readonly Label _label;
    private readonly Border _container;
    private readonly Grid _inputGrid;
    private readonly Label _leadingIcon;
    private readonly Border _clearButton;
    private readonly Label _helperLabel;
    private readonly Label _errorLabel;

    private AppEntry? _entry;
    private AppEditor? _editor;
    private bool _isFocused;
    private bool _syncingText;

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string ErrorText
    {
        get => (string)GetValue(ErrorTextProperty);
        set => SetValue(ErrorTextProperty, value);
    }

    public string HelperText
    {
        get => (string)GetValue(HelperTextProperty);
        set => SetValue(HelperTextProperty, value);
    }

    public bool IsMultiline
    {
        get => (bool)GetValue(IsMultilineProperty);
        set => SetValue(IsMultilineProperty, value);
    }

    public Keyboard Keyboard
    {
        get => (Keyboard)GetValue(KeyboardProperty);
        set => SetValue(KeyboardProperty, value);
    }

    public ReturnType ReturnType
    {
        get => (ReturnType)GetValue(ReturnTypeProperty);
        set => SetValue(ReturnTypeProperty, value);
    }

    public VisualElement? NextFocusTarget
    {
        get => (VisualElement?)GetValue(NextFocusTargetProperty);
        set => SetValue(NextFocusTargetProperty, value);
    }

    public bool IsClearable
    {
        get => (bool)GetValue(IsClearableProperty);
        set => SetValue(IsClearableProperty, value);
    }

    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public int MaxLength
    {
        get => (int)GetValue(MaxLengthProperty);
        set => SetValue(MaxLengthProperty, value);
    }

    public string LeadingIconText
    {
        get => (string)GetValue(LeadingIconTextProperty);
        set => SetValue(LeadingIconTextProperty, value);
    }

    /// <summary>Raised when the underlying entry/editor text changes.</summary>
    public event EventHandler<TextChangedEventArgs>? TextChanged;

    /// <summary>Raised when the underlying single-line entry submits via the keyboard action key.</summary>
    public event EventHandler? Completed;

    public AppInputField()
    {
        _label = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 13,
            IsVisible = false,
        };
        _label.SetDynamicResource(Microsoft.Maui.Controls.Label.TextColorProperty, "TextSecondary");

        _leadingIcon = new Label
        {
            FontFamily = "FASolid",
            FontSize = 14,
            WidthRequest = 20,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(4, 0),
            InputTransparent = true,
            IsVisible = false,
        };
        _leadingIcon.SetDynamicResource(Microsoft.Maui.Controls.Label.TextColorProperty, "TextMuted");
        AutomationProperties.SetIsInAccessibleTree(_leadingIcon, false);

        var clearGlyph = new Label
        {
            FontFamily = "FASolid",
            Text = "\uf00d",
            FontSize = 13,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true,
        };
        clearGlyph.SetDynamicResource(Microsoft.Maui.Controls.Label.TextColorProperty, "TextMuted");

        _clearButton = new Border
        {
            BackgroundColor = Colors.Transparent,
            StrokeThickness = 0,
            WidthRequest = 44,
            HeightRequest = 44,
            MinimumWidthRequest = 44,
            MinimumHeightRequest = 44,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
            IsVisible = false,
            Content = clearGlyph,
        };
        SemanticProperties.SetDescription(_clearButton, "مسح الحقل");
        AutomationProperties.SetIsInAccessibleTree(_clearButton, true);

        var clearTap = new TapGestureRecognizer();
        clearTap.Tapped += (_, _) =>
        {
            if (!IsEnabled || IsReadOnly)
            {
                return;
            }

            Text = string.Empty;
            FocusInput();
        };
        _clearButton.GestureRecognizers.Add(clearTap);

        _inputGrid = new Grid
        {
            Padding = new Thickness(12, 0),
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        _inputGrid.Add(_leadingIcon, 0, 0);
        _inputGrid.Add(_clearButton, 2, 0);

        _container = new Border
        {
            MinimumHeightRequest = 48,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Content = _inputGrid,
        };
        _container.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceElevated");
        _container.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");

        _helperLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 12,
            IsVisible = false,
        };
        _helperLabel.SetDynamicResource(Microsoft.Maui.Controls.Label.TextColorProperty, "TextMuted");

        _errorLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 12,
            IsVisible = false,
        };
        _errorLabel.SetDynamicResource(Microsoft.Maui.Controls.Label.TextColorProperty, "Danger");

        Content = new VerticalStackLayout
        {
            Spacing = 6,
            Children = { _label, _container, _helperLabel, _errorLabel },
        };

        RebuildInputControl();
        UpdateHeader();
        UpdateLeadingIcon();
        UpdateFeedbackAndBorder(animate: false);
        UpdateClearVisibility();
    }

    /// <summary>Moves input focus to the active inner <see cref="AppEntry"/> or <see cref="AppEditor"/>.</summary>
    public void FocusInput()
    {
        if (IsMultiline)
        {
            _editor?.Focus();
        }
        else
        {
            _entry?.Focus();
        }
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (string.Equals(propertyName, IsEnabledProperty.PropertyName, StringComparison.Ordinal))
        {
            if (_entry is not null)
            {
                _entry.IsEnabled = IsEnabled;
            }

            if (_editor is not null)
            {
                _editor.IsEnabled = IsEnabled;
            }

            Opacity = IsEnabled ? 1.0 : 0.55;
        }
    }

    private void RebuildInputControl()
    {
        if (_entry is not null)
        {
            _entry.TextChanged -= OnInnerTextChanged;
            _entry.Focused -= OnInnerFocused;
            _entry.Unfocused -= OnInnerUnfocused;
            _entry.Completed -= OnInnerCompleted;
            _inputGrid.Remove(_entry);
            _entry = null;
        }

        if (_editor is not null)
        {
            _editor.TextChanged -= OnInnerTextChanged;
            _editor.Focused -= OnInnerFocused;
            _editor.Unfocused -= OnInnerUnfocused;
            _inputGrid.Remove(_editor);
            _editor = null;
        }

        if (IsMultiline)
        {
            _container.MinimumHeightRequest = 104;
            _inputGrid.Padding = new Thickness(12, 10);
            _leadingIcon.VerticalOptions = LayoutOptions.Start;
            _clearButton.VerticalOptions = LayoutOptions.Start;

            _editor = new AppEditor
            {
                BackgroundColor = Colors.Transparent,
                FontFamily = "Tajawal",
                FontSize = 14,
                AutoSize = EditorAutoSizeOption.TextChanges,
                VerticalOptions = LayoutOptions.Fill,
                HorizontalOptions = LayoutOptions.Fill,
                IsEnabled = IsEnabled,
            };
            _editor.TextChanged += OnInnerTextChanged;
            _editor.Focused += OnInnerFocused;
            _editor.Unfocused += OnInnerUnfocused;
            _inputGrid.Add(_editor, 1, 0);
        }
        else
        {
            _container.MinimumHeightRequest = 48;
            _inputGrid.Padding = new Thickness(12, 0);
            _leadingIcon.VerticalOptions = LayoutOptions.Center;
            _clearButton.VerticalOptions = LayoutOptions.Center;

            _entry = new AppEntry
            {
                BackgroundColor = Colors.Transparent,
                FontFamily = "Tajawal",
                FontSize = 14,
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Fill,
                IsEnabled = IsEnabled,
            };
            _entry.TextChanged += OnInnerTextChanged;
            _entry.Focused += OnInnerFocused;
            _entry.Unfocused += OnInnerUnfocused;
            _entry.Completed += OnInnerCompleted;
            _inputGrid.Add(_entry, 1, 0);
        }

        SyncInputProperties();
        ApplyAccessibility();
    }

    private void SyncInputProperties()
    {
        _syncingText = true;
        try
        {
            if (_entry is not null)
            {
                _entry.Placeholder = Placeholder;
                _entry.Keyboard = Keyboard;
                _entry.ReturnType = ReturnType;
                _entry.NextFocusTarget = NextFocusTarget;
                _entry.IsReadOnly = IsReadOnly;
                _entry.MaxLength = MaxLength;
                if (!string.Equals(_entry.Text, Text, StringComparison.Ordinal))
                {
                    _entry.Text = Text;
                }
            }

            if (_editor is not null)
            {
                _editor.Placeholder = Placeholder;
                _editor.Keyboard = Keyboard;
                _editor.IsReadOnly = IsReadOnly;
                _editor.MaxLength = MaxLength;
                if (!string.Equals(_editor.Text, Text, StringComparison.Ordinal))
                {
                    _editor.Text = Text;
                }
            }
        }
        finally
        {
            _syncingText = false;
        }
    }

    private static void OnTextPropertyChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var field = (AppInputField)bindable;
        if (!field._syncingText)
        {
            field.SyncInputProperties();
        }

        field.UpdateClearVisibility();
    }

    private void OnInnerTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_syncingText)
        {
            _syncingText = true;
            try
            {
                Text = e.NewTextValue ?? string.Empty;
            }
            finally
            {
                _syncingText = false;
            }
        }

        UpdateClearVisibility();
        TextChanged?.Invoke(this, e);
    }

    private void OnInnerFocused(object? sender, FocusEventArgs e)
    {
        _isFocused = true;
        UpdateFeedbackAndBorder(animate: true);
    }

    private void OnInnerUnfocused(object? sender, FocusEventArgs e)
    {
        _isFocused = false;
        UpdateFeedbackAndBorder(animate: true);
    }

    private void OnInnerCompleted(object? sender, EventArgs e) => Completed?.Invoke(this, e);

    private void UpdateHeader()
    {
        _label.Text = Label;
        _label.IsVisible = !string.IsNullOrEmpty(Label);
        ApplyAccessibility();
    }

    private void UpdateLeadingIcon()
    {
        _leadingIcon.Text = LeadingIconText;
        _leadingIcon.IsVisible = !string.IsNullOrEmpty(LeadingIconText);
    }

    private void UpdateClearVisibility() =>
        _clearButton.IsVisible = IsClearable && !IsReadOnly && !string.IsNullOrEmpty(Text);

    private void UpdateFeedbackAndBorder(bool animate = false)
    {
        var hasError = !string.IsNullOrEmpty(ErrorText);
        var hasHelper = !string.IsNullOrEmpty(HelperText);

        _errorLabel.Text = ErrorText;
        _errorLabel.IsVisible = hasError;
        SemanticProperties.SetDescription(_errorLabel, hasError ? ErrorText : null);

        _helperLabel.Text = HelperText;
        _helperLabel.IsVisible = !hasError && hasHelper;

        var strokeKey = hasError
            ? "BorderDangerBrush"
            : _isFocused
                ? "BrandBrush"
                : "HairlineBrush";
        var targetThickness = (hasError || _isFocused) ? 1.5 : 1.0;

        _container.SetDynamicResource(Border.StrokeProperty, strokeKey);
        _container.AbortAnimation(BorderThicknessAnimName);

        if (!animate || MotionPreferences.IsReducedMotionRequested || Math.Abs(_container.StrokeThickness - targetThickness) < 0.01)
        {
            _container.StrokeThickness = targetThickness;
        }
        else
        {
            var start = _container.StrokeThickness;
            var ticker = NonEmptyString.From(PlainString.From(BorderThicknessAnimName));
            var anim = new Animation(
                v => TickerGuard.Run(null, ticker, () => _container.StrokeThickness = v),
                start,
                targetThickness);
            anim.Commit(_container, BorderThicknessAnimName, 16, 120, Easing.CubicOut);
        }

        ApplyAccessibility();
    }

    private void ApplyAccessibility()
    {
        var input = (View?)_entry ?? _editor;
        if (input is null)
        {
            return;
        }

        var description = !string.IsNullOrEmpty(Label) ? Label : Placeholder;
        SemanticProperties.SetDescription(input, string.IsNullOrEmpty(description) ? null : description);

        var hint = !string.IsNullOrEmpty(ErrorText) ? ErrorText : HelperText;
        SemanticProperties.SetHint(input, string.IsNullOrEmpty(hint) ? null : hint);
    }
}
