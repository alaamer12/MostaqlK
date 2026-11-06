using Microsoft.Maui.Controls.Shapes;

namespace MostaqlK.UI.PlatformComponents.Portrait;

/// <summary>
/// The profile page's portrait: the user's own picture, the reference ring around it, and the tap that
/// changes it — one affordance, exactly the mockup's <c>.stage</c> (<c>profile.html</c> :82-101, :397-408).
/// <para>
/// It is not <see cref="MostaqlK.UI.PlatformComponents.SourceRail.RailAvatar"/>: that cell is 40px of the
/// app's identity column whose job is to say *who you are* and navigate, and it falls back to a dot
/// because a rail has no room for a word. The stage is the opposite surface — big enough to hold text,
/// editable rather than navigational, and it carries the completeness figure, which D52 ruled must never
/// move because of a photo. Two controls, two jobs; the ring is the part they share, and it is reused
/// rather than copied.
/// </para>
/// <para>
/// The three face states are the mockup's, in order: the photo you chose, else initials, else the word
/// the mockup itself prints («أنت»). An empty disc with nothing in it reads as a control that failed to
/// load, which is the difference between this stage and the one it replaces.
/// </para>
/// </summary>
public sealed class AvatarStage : ContentView
{
    /// <summary>The mockup's stage is 168 with the face inset 14 — that gutter IS the ring's band.</summary>
    private const double FaceInsetFraction = 14d / 168d;

    private const double FaceTextFraction = 38d / 168d;

    private readonly Border _disc = new()
    {
        StrokeThickness = 1,
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center,
        StrokeShape = new Ellipse(),
    };

    private readonly Image _photo = new() { Aspect = Aspect.AspectFill };

    private readonly Label _faceText = new()
    {
        FontFamily = "TajawalBold",
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center,
        HorizontalTextAlignment = TextAlignment.Center,
    };

    private readonly CompletenessRing _ring = new()
    {
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center,
    };

    // A real Button, for the same reason every rail cell uses one: a Border plus a tap gesture never
    // surfaces to Windows UI Automation (dotnet/maui#4715), and this control is the page's primary
    // photo affordance.
    private readonly Button _hit = new()
    {
        BackgroundColor = Colors.Transparent,
        BorderWidth = 0,
        Text = string.Empty,
        Padding = 0,
        Margin = 0,
    };

    private bool _hasPhoto;

    public AvatarStage()
    {
        _disc.SetDynamicResource(Border.StrokeProperty, "Border");
        _disc.SetDynamicResource(Border.BackgroundColorProperty, "BrandSoft");
        _faceText.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var face = new Grid { Children = { _photo, _faceText } };
        _disc.Content = face;

        Content = new Grid
        {
            Children = { _disc, _ring, _hit },
        };

        _hit.AutomationId = DefaultAutomationId;
        AutomationProperties.SetName(_hit, "تغيير الصورة");
        _hit.Clicked += (_, _) => PickRequested?.Invoke(this, EventArgs.Empty);

        // Every state is applied here, not only on change: a binding that pushes the value a property
        // already defaults to — a photo path of null, a diameter of 168 — never raises propertyChanged,
        // and the first capture of this control showed exactly that: an empty disc with no word in it
        // and a ring that had never been sized.
        _photo.IsVisible = false;
        ApplySize();
        ApplyFaceText();
        ApplyEdge();
    }

    public const string DefaultAutomationId = "Profile_StageButton";

    /// <summary>The word the mockup prints inside an empty face (<c>profile.html</c> :398).</summary>
    public const string DefaultPlaceholder = "أنت";

    /// <summary>Raised when the portrait is pressed. The page owns the picker; this control owns none.</summary>
    public event EventHandler? PickRequested;

    /// <summary>Side of the square stage in device-independent pixels — the mockup's 168.</summary>
    public double Diameter
    {
        get => (double)GetValue(DiameterProperty);
        set => SetValue(DiameterProperty, value);
    }

    public static readonly BindableProperty DiameterProperty = BindableProperty.Create(
        nameof(Diameter), typeof(double), typeof(AvatarStage), 168d,
        propertyChanged: (b, _, _) => ((AvatarStage)b).ApplySize());

    /// <summary>Full path of the user's photo for this source, or null. Resolved, never bound raw.</summary>
    public string? PhotoPath
    {
        get => (string?)GetValue(PhotoPathProperty);
        set => SetValue(PhotoPathProperty, value);
    }

    public static readonly BindableProperty PhotoPathProperty = BindableProperty.Create(
        nameof(PhotoPath), typeof(string), typeof(AvatarStage), null,
        propertyChanged: (b, _, n) => ((AvatarStage)b).ApplyPhoto(n as string));

    /// <summary>Initials to print when there is no photo. Blank falls back to <see cref="PlaceholderText"/>.</summary>
    public string? Initials
    {
        get => (string?)GetValue(InitialsProperty);
        set => SetValue(InitialsProperty, value);
    }

    public static readonly BindableProperty InitialsProperty = BindableProperty.Create(
        nameof(Initials), typeof(string), typeof(AvatarStage), null,
        propertyChanged: (b, _, _) => ((AvatarStage)b).ApplyFaceText());

    /// <summary>What the disc says with neither a photo nor initials — the mockup's own «أنت».</summary>
    public string PlaceholderText
    {
        get => (string?)GetValue(PlaceholderTextProperty) ?? DefaultPlaceholder;
        set => SetValue(PlaceholderTextProperty, value);
    }

    public static readonly BindableProperty PlaceholderTextProperty = BindableProperty.Create(
        nameof(PlaceholderText), typeof(string), typeof(AvatarStage), DefaultPlaceholder,
        propertyChanged: (b, _, _) => ((AvatarStage)b).ApplyFaceText());

    /// <summary>Filled share of the reference file, handed straight to the ring.</summary>
    public double Ratio
    {
        get => (double)GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    public static readonly BindableProperty RatioProperty = BindableProperty.Create(
        nameof(Ratio), typeof(double), typeof(AvatarStage), 0d,
        propertyChanged: (b, _, n) => ((AvatarStage)b)._ring.Ratio = (double)n);

    /// <summary>The figure as text; blank hides the badge, which is how a source with no canon looks.</summary>
    public string? BadgeText
    {
        get => (string?)GetValue(BadgeTextProperty);
        set => SetValue(BadgeTextProperty, value);
    }

    public static readonly BindableProperty BadgeTextProperty = BindableProperty.Create(
        nameof(BadgeText), typeof(string), typeof(AvatarStage), null,
        propertyChanged: (b, _, n) => ((AvatarStage)b)._ring.BadgeText = n as string);

    /// <summary>
    /// False draws the disc's edge in the live brand colour instead of the hairline: the mockup's
    /// <c>.stage.manual</c>, whose meaning is «the photo is yours to supply, because the site cannot be
    /// read». A state the page already knows from the session probe (D10), not a new opinion.
    /// </summary>
    public bool HasSession
    {
        get => (bool)GetValue(HasSessionProperty);
        set => SetValue(HasSessionProperty, value);
    }

    public static readonly BindableProperty HasSessionProperty = BindableProperty.Create(
        nameof(HasSession), typeof(bool), typeof(AvatarStage), true,
        propertyChanged: (b, _, _) => ((AvatarStage)b).ApplyEdge());

    private double FaceSize => Math.Max(1d, Diameter - (2d * Diameter * FaceInsetFraction));

    private void ApplySize()
    {
        var face = FaceSize;

        WidthRequest = Diameter;
        HeightRequest = Diameter;

        _disc.WidthRequest = face;
        _disc.HeightRequest = face;
        _hit.WidthRequest = face;
        _hit.HeightRequest = face;
        _hit.MinimumWidthRequest = face;
        _hit.MinimumHeightRequest = face;

        // The photo is clipped to the disc because a Border's StrokeShape rounds its own frame, not the
        // image inside it — the same reason RailAvatar clips.
        _photo.Clip = new EllipseGeometry
        {
            Center = new Point(face / 2d, face / 2d),
            RadiusX = face / 2d,
            RadiusY = face / 2d,
        };

        _faceText.FontSize = Math.Max(12d, Diameter * FaceTextFraction);

        _ring.Diameter = Diameter;
    }

    private void ApplyPhoto(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            _photo.Source = null;
            _hasPhoto = false;
        }
        else
        {
            // Resolved by absolute path: a bare string on this unpackaged build goes through the
            // resource-name lookup and paints nothing.
            _photo.Source = ImageSource.FromFile(path);
            _hasPhoto = true;
        }

        _photo.IsVisible = _hasPhoto;
        ApplyFaceText();
    }

    private void ApplyFaceText()
    {
        var initials = Initials;
        var hasInitials = !string.IsNullOrWhiteSpace(initials);

        _faceText.Text = hasInitials ? initials! : (PlaceholderText ?? string.Empty);
        _faceText.IsVisible = !_hasPhoto;
    }

    private void ApplyEdge()
    {
        if (HasSession)
        {
            _disc.SetDynamicResource(Border.StrokeProperty, "Border");
            _disc.StrokeThickness = 1;
            return;
        }

        _disc.SetDynamicResource(Border.StrokeProperty, "Brand");
        _disc.StrokeThickness = 2;
    }
}
