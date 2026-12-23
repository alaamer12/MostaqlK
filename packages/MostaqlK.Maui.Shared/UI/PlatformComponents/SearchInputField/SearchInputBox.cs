using System.Windows.Input;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Composite cross-platform search box wrapping <see cref="SearchInputField"/> in a themed rounded
/// <see cref="Border"/> with a leading search glyph (<c>FASolid</c>) and a trailing clear button
/// (&gt;= 44x44 hit target) visible only when <see cref="Text"/> is non-empty.
/// </summary>
public class SearchInputBox : ContentView
{
    public static readonly BindableProperty TextProperty = BindableProperty.Create(
        nameof(Text),
        typeof(string),
        typeof(SearchInputBox),
        string.Empty,
        BindingMode.TwoWay,
        propertyChanged: OnTextPropertyChanged);

    public static readonly BindableProperty PlaceholderProperty = BindableProperty.Create(
        nameof(Placeholder),
        typeof(string),
        typeof(SearchInputBox),
        "بحث في المشاريع...",
        propertyChanged: (b, _, n) => ((SearchInputBox)b)._entry.Placeholder = (string?)n ?? string.Empty);

    public static readonly BindableProperty DebounceMillisecondsProperty = BindableProperty.Create(
        nameof(DebounceMilliseconds),
        typeof(int),
        typeof(SearchInputBox),
        300,
        propertyChanged: (b, _, n) => ((SearchInputBox)b)._entry.DebounceMilliseconds = (int)n);

    public static readonly BindableProperty DebouncedCommandProperty = BindableProperty.Create(
        nameof(DebouncedCommand),
        typeof(ICommand),
        typeof(SearchInputBox),
        propertyChanged: (b, _, n) => ((SearchInputBox)b)._entry.DebouncedCommand = (ICommand?)n);

    public static readonly BindableProperty ClearCommandProperty = BindableProperty.Create(
        nameof(ClearCommand),
        typeof(ICommand),
        typeof(SearchInputBox),
        propertyChanged: (b, _, n) => ((SearchInputBox)b)._entry.ClearCommand = (ICommand?)n);

    public static readonly BindableProperty EntryAutomationIdProperty = BindableProperty.Create(
        nameof(EntryAutomationId),
        typeof(string),
        typeof(SearchInputBox),
        propertyChanged: (b, _, n) => ((SearchInputBox)b)._entry.AutomationId = (string?)n);

    public static readonly BindableProperty SearchDescriptionProperty = BindableProperty.Create(
        nameof(SearchDescription),
        typeof(string),
        typeof(SearchInputBox),
        "حقل البحث",
        propertyChanged: (b, _, n) => ((SearchInputBox)b).ApplyAccessibility((string?)n));

    private readonly Border _border;
    private readonly SearchInputField _entry;
    private readonly Border _clearButton;
    private bool _syncingText;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public int DebounceMilliseconds
    {
        get => (int)GetValue(DebounceMillisecondsProperty);
        set => SetValue(DebounceMillisecondsProperty, value);
    }

    public ICommand? DebouncedCommand
    {
        get => (ICommand?)GetValue(DebouncedCommandProperty);
        set => SetValue(DebouncedCommandProperty, value);
    }

    public ICommand? ClearCommand
    {
        get => (ICommand?)GetValue(ClearCommandProperty);
        set => SetValue(ClearCommandProperty, value);
    }

    public string? EntryAutomationId
    {
        get => (string?)GetValue(EntryAutomationIdProperty);
        set => SetValue(EntryAutomationIdProperty, value);
    }

    public string SearchDescription
    {
        get => (string)GetValue(SearchDescriptionProperty);
        set => SetValue(SearchDescriptionProperty, value);
    }

    /// <summary>Forwarded from the inner <see cref="DebouncedEntry.DebouncedTextChanged"/> event.</summary>
    public event EventHandler<TextChangedEventArgs>? DebouncedTextChanged;

    /// <summary>Forwarded from the inner <see cref="InputView.TextChanged"/> event.</summary>
    public event EventHandler<TextChangedEventArgs>? TextChanged;

    /// <summary>Forwarded from the inner <see cref="Entry.Completed"/> event.</summary>
    public event EventHandler? Completed;

    public SearchInputBox()
    {
        var searchIcon = new Label
        {
            FontFamily = "FASolid",
            Text = "\uf002",
            FontSize = 14,
            WidthRequest = 20,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(4, 0),
            InputTransparent = true,
        };
        searchIcon.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        AutomationProperties.SetIsInAccessibleTree(searchIcon, false);

        _entry = new SearchInputField
        {
            BackgroundColor = Colors.Transparent,
            FontFamily = "Tajawal",
            FontSize = 14,
            ReturnType = ReturnType.Search,
            Placeholder = Placeholder,
            DebounceMilliseconds = DebounceMilliseconds,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Fill,
        };
        _entry.TextChanged += OnEntryTextChanged;
        _entry.DebouncedTextChanged += (_, e) => DebouncedTextChanged?.Invoke(this, e);
        _entry.Completed += (_, e) => Completed?.Invoke(this, e);
        _entry.Focused += (_, _) => SetFocusedVisual(true);
        _entry.Unfocused += (_, _) => SetFocusedVisual(false);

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
        clearGlyph.SetDynamicResource(Label.TextColorProperty, "TextMuted");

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
        SemanticProperties.SetDescription(_clearButton, "مسح البحث");
        AutomationProperties.SetIsInAccessibleTree(_clearButton, true);

        var clearTap = new TapGestureRecognizer();
        clearTap.Tapped += (_, _) =>
        {
            if (!IsEnabled)
            {
                return;
            }

            Clear();
            _entry.Focus();
        };
        _clearButton.GestureRecognizers.Add(clearTap);

        var grid = new Grid
        {
            Padding = new Thickness(8, 0),
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        grid.Add(searchIcon, 0, 0);
        grid.Add(_entry, 1, 0);
        grid.Add(_clearButton, 2, 0);

        _border = new Border
        {
            MinimumHeightRequest = 44,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Content = grid,
        };
        _border.SetDynamicResource(Border.BackgroundColorProperty, "SurfaceElevated");
        _border.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");

        Content = _border;
        ApplyAccessibility(SearchDescription);
        UpdateClearVisibility();
    }

    /// <summary>Moves input focus to the inner <see cref="SearchInputField"/>.</summary>
    public void FocusEntry() => _entry.Focus();

    /// <summary>Cancels pending debounce and invokes search callbacks immediately.</summary>
    public void FlushImmediate() => _entry.FlushImmediate();

    /// <summary>
    /// Clears the text without re-firing the debounced search 250ms later, then invokes
    /// <see cref="ClearCommand"/>, if set.
    /// </summary>
    public void Clear() => _entry.ClearWithoutDebounce();

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (string.Equals(propertyName, IsEnabledProperty.PropertyName, StringComparison.Ordinal))
        {
            _entry.IsEnabled = IsEnabled;
            Opacity = IsEnabled ? 1.0 : 0.55;
        }
    }

    private static void OnTextPropertyChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var box = (SearchInputBox)bindable;
        if (box._syncingText)
        {
            return;
        }

        var next = (string?)newValue ?? string.Empty;
        box._syncingText = true;
        try
        {
            if (!string.Equals(box._entry.Text, next, StringComparison.Ordinal))
            {
                box._entry.Text = next;
            }
        }
        finally
        {
            box._syncingText = false;
        }

        box.UpdateClearVisibility();
    }

    private void OnEntryTextChanged(object? sender, TextChangedEventArgs e)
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

    private void UpdateClearVisibility() =>
        _clearButton.IsVisible = !string.IsNullOrEmpty(_entry.Text);

    private void SetFocusedVisual(bool focused)
    {
        _border.SetDynamicResource(Border.StrokeProperty, focused ? "BrandBrush" : "HairlineBrush");
        _border.StrokeThickness = focused ? 1.5 : 1.0;
    }

    private void ApplyAccessibility(string? description)
    {
        var value = string.IsNullOrWhiteSpace(description) ? "حقل البحث" : description;
        SemanticProperties.SetDescription(_entry, value);
    }
}
