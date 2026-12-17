namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// XAML markup extension that selects a platform-appropriate value without <c>#if</c>,
/// <c>OnPlatform</c>, or <c>OnIdiom</c> conditionals, delegating to <see cref="PlatformSelect"/>.
/// </summary>
[ContentProperty(nameof(Desktop))]
[AcceptEmptyServiceProvider]
public sealed class PlatformValueExtension : IMarkupExtension
{
    /// <summary>Value used when running on a Desktop host (Windows or Mac Catalyst).</summary>
    public object? Desktop { get; set; }

    /// <summary>Value used when running on a Mobile host (Android or iOS).</summary>
    public object? Mobile { get; set; }

    /// <summary>OS-specific override when running on Windows.</summary>
    public object? Windows { get; set; }

    /// <summary>OS-specific override when running on Mac Catalyst.</summary>
    public object? MacCatalyst { get; set; }

    /// <summary>OS-specific override when running on Android.</summary>
    public object? Android { get; set; }

    /// <summary>OS-specific override when running on iOS.</summary>
    public object? iOS { get; set; }

    /// <summary>Fallback value returned when neither an OS-specific nor a family value applies.</summary>
    public object? Default { get; set; }

    /// <inheritdoc />
    public object? ProvideValue(IServiceProvider serviceProvider)
    {
        if (Windows is not null || MacCatalyst is not null || Android is not null || iOS is not null)
        {
            object? osSpecific = PlatformSelect.For<object>(
                android: Android,
                ios: iOS,
                windows: Windows,
                macCatalyst: MacCatalyst);

            if (osSpecific is not null)
            {
                return osSpecific;
            }
        }

        if (Desktop is not null || Mobile is not null)
        {
            object? familyValue = PlatformSelect.ForFamily(Desktop, Mobile);
            if (familyValue is not null)
            {
                return familyValue;
            }
        }

        return Default;
    }
}
