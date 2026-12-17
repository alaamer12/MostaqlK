namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Central helper for Mechanism 1 ("same shape, per-OS tweaks") and for the rare runtime
/// (non-XAML-bindable) branch selection used by <c>UI/PlatformConcepts/</c>.
/// The build system picks the compiled branch via <c>#if</c> directives, so exactly one of the
/// supplied values is ever actually referenced at runtime for a given target framework.
/// </summary>
public static class PlatformSelect
{
    /// <summary>
    /// Resolves to the value supplied for the current compile-time target platform.
    /// Works both for plain value types and for <c>Func&lt;T&gt;</c> / view-returning lambdas —
    /// callers pass a factory delegate as <typeparamref name="T"/> when the resolved value is a
    /// MAUI <see cref="Microsoft.Maui.Controls.View"/> that should be constructed lazily.
    /// </summary>
    /// <typeparam name="T">The type of the value being selected (e.g. <c>Func&lt;View&gt;</c>).</typeparam>
    /// <param name="android">Value used when compiling for Android.</param>
    /// <param name="ios">Value used when compiling for iOS.</param>
    /// <param name="windows">Value used when compiling for Windows.</param>
    /// <param name="macCatalyst">Value used when compiling for Mac Catalyst.</param>
    /// <returns>The value matching the current target framework.</returns>
    public static T? For<T>(T? android = default, T? ios = default, T? windows = default, T? macCatalyst = default)
    {
#if ANDROID
        return android;
#elif IOS
        return ios;
#elif WINDOWS
        return windows;
#elif MACCATALYST
        return macCatalyst;
#else
        // No recognized platform target — fall back to whichever value was supplied first.
        // TODO: revisit once a headless/test target framework is introduced.
        return windows ?? android ?? ios ?? macCatalyst;
#endif
    }

    /// <summary>
    /// Resolves to the required value supplied for the current compile-time target platform.
    /// Unlike <see cref="For{T}"/>, every platform argument is mandatory and an unrecognized
    /// target throws <see cref="PlatformNotSupportedException"/> instead of falling back.
    /// </summary>
    /// <typeparam name="T">The type of the value being selected.</typeparam>
    /// <param name="android">Value used when compiling for Android.</param>
    /// <param name="ios">Value used when compiling for iOS.</param>
    /// <param name="windows">Value used when compiling for Windows.</param>
    /// <param name="macCatalyst">Value used when compiling for Mac Catalyst.</param>
    /// <returns>The value matching the current target framework.</returns>
    /// <exception cref="PlatformNotSupportedException">Thrown when compiled outside a recognized MAUI target framework.</exception>
    public static T Required<T>(T android, T ios, T windows, T macCatalyst)
    {
#if ANDROID
        return android;
#elif IOS
        return ios;
#elif WINDOWS
        return windows;
#elif MACCATALYST
        return macCatalyst;
#else
        throw new PlatformNotSupportedException("No recognized MAUI target platform is active.");
#endif
    }

    /// <summary>
    /// Resolves to the value supplied for the current compile-time target platform, or
    /// <paramref name="fallback"/> when that target's argument is <see langword="null"/> (or
    /// when compiled outside a recognized MAUI target framework).
    /// </summary>
    /// <typeparam name="T">The type of the value being selected.</typeparam>
    /// <param name="fallback">Default value returned when the active target's value is <see langword="null"/>.</param>
    /// <param name="android">Optional value used when compiling for Android.</param>
    /// <param name="ios">Optional value used when compiling for iOS.</param>
    /// <param name="windows">Optional value used when compiling for Windows.</param>
    /// <param name="macCatalyst">Optional value used when compiling for Mac Catalyst.</param>
    /// <returns>The active target's non-null value, or <paramref name="fallback"/>.</returns>
    public static T OrFallback<T>(
        T fallback,
        T? android = default,
        T? ios = default,
        T? windows = default,
        T? macCatalyst = default)
    {
#if ANDROID
        return android is not null ? android : fallback;
#elif IOS
        return ios is not null ? ios : fallback;
#elif WINDOWS
        return windows is not null ? windows : fallback;
#elif MACCATALYST
        return macCatalyst is not null ? macCatalyst : fallback;
#else
        return fallback;
#endif
    }

    /// <summary>
    /// Resolves to the value supplied for the current compile-time host family:
    /// <paramref name="desktop"/> on Windows or Mac Catalyst, and <paramref name="mobile"/> on
    /// Android or iOS.
    /// </summary>
    /// <typeparam name="T">The type of the value being selected.</typeparam>
    /// <param name="desktop">Value used on Windows and Mac Catalyst.</param>
    /// <param name="mobile">Value used on Android and iOS.</param>
    /// <returns>The value matching the current host family.</returns>
    /// <exception cref="PlatformNotSupportedException">Thrown when compiled outside a recognized MAUI target framework.</exception>
    public static T ForFamily<T>(T desktop, T mobile)
    {
#if WINDOWS || MACCATALYST
        return desktop;
#elif ANDROID || IOS
        return mobile;
#else
        throw new PlatformNotSupportedException("No recognized MAUI target platform family is active.");
#endif
    }

    /// <summary>
    /// Resolves across the three OS-ecosystem groupings: Apple (<c>IOS || MACCATALYST</c>),
    /// Android (<c>ANDROID</c>), and Windows (<c>WINDOWS</c>).
    /// </summary>
    /// <typeparam name="T">The type of the value being selected.</typeparam>
    /// <param name="apple">Value used on iOS and Mac Catalyst.</param>
    /// <param name="android">Value used on Android.</param>
    /// <param name="windows">Value used on Windows.</param>
    /// <returns>The value matching the current OS grouping.</returns>
    /// <exception cref="PlatformNotSupportedException">Thrown when compiled outside a recognized MAUI target framework.</exception>
    public static T ForAppleOrOther<T>(T apple, T android, T windows)
    {
#if IOS || MACCATALYST
        return apple;
#elif ANDROID
        return android;
#elif WINDOWS
        return windows;
#else
        throw new PlatformNotSupportedException("No recognized MAUI target platform is active.");
#endif
    }

    /// <summary>
    /// Invokes the optional callback matching the current compile-time target platform.
    /// </summary>
    /// <param name="android">Callback invoked on Android.</param>
    /// <param name="ios">Callback invoked on iOS.</param>
    /// <param name="windows">Callback invoked on Windows.</param>
    /// <param name="macCatalyst">Callback invoked on Mac Catalyst.</param>
    public static void Run(
        Action? android = null,
        Action? ios = null,
        Action? windows = null,
        Action? macCatalyst = null)
    {
#if ANDROID
        android?.Invoke();
#elif IOS
        ios?.Invoke();
#elif WINDOWS
        windows?.Invoke();
#elif MACCATALYST
        macCatalyst?.Invoke();
#endif
    }

    /// <summary>
    /// Invokes the optional callback matching the current compile-time host family
    /// (<c>WINDOWS || MACCATALYST</c> vs. <c>ANDROID || IOS</c>).
    /// </summary>
    /// <param name="desktop">Callback invoked on Windows and Mac Catalyst.</param>
    /// <param name="mobile">Callback invoked on Android and iOS.</param>
    public static void RunFamily(Action? desktop = null, Action? mobile = null)
    {
#if WINDOWS || MACCATALYST
        desktop?.Invoke();
#elif ANDROID || IOS
        mobile?.Invoke();
#endif
    }

    /// <summary>Invokes <paramref name="action"/> only when compiled for Windows.</summary>
    /// <param name="action">Callback to execute on Windows.</param>
    public static void WhenWindows(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Run(windows: action);
    }

    /// <summary>Invokes <paramref name="action"/> only when compiled for Mac Catalyst.</summary>
    /// <param name="action">Callback to execute on Mac Catalyst.</param>
    public static void WhenMacCatalyst(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Run(macCatalyst: action);
    }

    /// <summary>Invokes <paramref name="action"/> only when compiled for Android.</summary>
    /// <param name="action">Callback to execute on Android.</param>
    public static void WhenAndroid(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Run(android: action);
    }

    /// <summary>Invokes <paramref name="action"/> only when compiled for iOS.</summary>
    /// <param name="action">Callback to execute on iOS.</param>
    public static void WhenIos(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Run(ios: action);
    }

    /// <summary>Invokes <paramref name="action"/> only when compiled for Desktop (<c>WINDOWS || MACCATALYST</c>).</summary>
    /// <param name="action">Callback to execute on Desktop.</param>
    public static void WhenDesktop(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        RunFamily(desktop: action);
    }

    /// <summary>Invokes <paramref name="action"/> only when compiled for Mobile (<c>ANDROID || IOS</c>).</summary>
    /// <param name="action">Callback to execute on Mobile.</param>
    public static void WhenMobile(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        RunFamily(mobile: action);
    }
}
