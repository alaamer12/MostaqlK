using Microsoft.Maui.Controls.Shapes;

namespace MostaqlK.UI.PlatformComponents.SourceRail;

/// <summary>
/// The rail's head cell as the user's own identity (v4 D22/D23): a 40px circle showing the uploaded
/// photo, else the profile's initials, else a dot — and tapping it opens that source's profile page.
/// <para>
/// The three states are one control because the mockup treats them as one affordance, and the
/// fallback order is D23's, not a preference. The picture is a file the user chose, so nothing here
/// re-encodes it.
/// </para>
/// <para>
/// The AutomationId lives on a real Button because a Border + tap never surfaces to Windows UI
/// Automation (dotnet/maui#4715 — the reason every rail cell already works this way, and the same
/// pattern that keeps the cells keyboard-reachable).
/// </para>
/// </summary>
public sealed class RailAvatar : ContentView
{
    public const string DefaultAutomationId = "Sidebar_AvatarButton";

    private readonly Border _frame = new()
    {
        WidthRequest = 40,
        HeightRequest = 40,
        StrokeThickness = 1,
        Padding = 1,
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center,
        StrokeShape = new Ellipse(),
    };

    // The photo is clipped to a circle of the cell's own size: a Border's StrokeShape rounds its
    // frame, not the image inside it, so an unclipped square photo would poke past the ring.
    private readonly Image _photo = new()
    {
        Aspect = Aspect.AspectFill,
        Clip = new EllipseGeometry { Center = new Point(19, 19), RadiusX = 19, RadiusY = 19 },
    };

    private readonly Label _initials = new()
    {
        FontFamily = "TajawalBold",
        FontSize = 14,
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center,
        HorizontalTextAlignment = TextAlignment.Center,
    };

    private readonly Border _dot = new()
    {
        WidthRequest = 10,
        HeightRequest = 10,
        StrokeThickness = 0,
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center,
        StrokeShape = new Ellipse(),
    };

    private readonly Button _hit = new()
    {
        BackgroundColor = Colors.Transparent,
        BorderWidth = 0,
        Text = string.Empty,
        Padding = 0,
        Margin = 0,
        MinimumWidthRequest = 40,
        MinimumHeightRequest = 40,
    };

    private bool _hasPhoto;

    public RailAvatar()
    {
        // Role colours come from the palette exactly like every other rail cell, so a source morph or
        // a theme flip repaints this control with no code of its own.
        _frame.SetDynamicResource(Border.StrokeProperty, "Border");
        _initials.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        _dot.SetDynamicResource(BackgroundColorProperty, "TextMuted");

        Content = new Grid
        {
            Children =
            {
                new Grid
                {
                    Children = { _frame, _photo, _initials, _dot },
                },
                _hit,
            },
        };

        _hit.AutomationId = DefaultAutomationId;
        AutomationProperties.SetName(_hit, "ملفي");
        _hit.Clicked += (_, _) => AvatarClicked?.Invoke(this, EventArgs.Empty);
        ApplyState();
    }

    /// <summary>Raised when the head cell is tapped. The rail navigates; hosts need no wiring.</summary>
    public event EventHandler? AvatarClicked;

    /// <summary>Full path of the user's photo for the active source, or null when none was set.</summary>
    public string? PhotoPath
    {
        get => (string?)GetValue(PhotoPathProperty);
        set => SetValue(PhotoPathProperty, value);
    }

    public static readonly BindableProperty PhotoPathProperty = BindableProperty.Create(
        nameof(PhotoPath), typeof(string), typeof(RailAvatar), propertyChanged: OnPhotoChanged);

    /// <summary>Initials to paint when there is no photo. Empty or null falls back to the dot.</summary>
    public string? Initials
    {
        get => (string?)GetValue(InitialsProperty);
        set => SetValue(InitialsProperty, value);
    }

    public static readonly BindableProperty InitialsProperty = BindableProperty.Create(
        nameof(Initials), typeof(string), typeof(RailAvatar), propertyChanged: OnInitialsChanged);

    private static void OnPhotoChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((RailAvatar)bindable).ApplyPhoto(newValue as string);

    private static void OnInitialsChanged(BindableObject bindable, object oldValue, object newValue) =>
        ((RailAvatar)bindable).ApplyState();

    private void ApplyPhoto(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            _photo.Source = null;
            _hasPhoto = false;
            ApplyState();
            return;
        }

        // Resolved once per change, never per frame: the rail outlives every page beside it.
        _photo.Source = ImageSource.FromFile(path);
        _hasPhoto = true;
        ApplyState();
    }

    private void ApplyState()
    {
        var hasInitials = !string.IsNullOrWhiteSpace(Initials);
        _initials.Text = Initials ?? string.Empty;
        _photo.IsVisible = _hasPhoto;
        _frame.IsVisible = _hasPhoto || hasInitials;
        _initials.IsVisible = !_hasPhoto && hasInitials;
        _dot.IsVisible = !_hasPhoto && !hasInitials;
    }
}
