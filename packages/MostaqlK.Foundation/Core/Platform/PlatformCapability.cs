using System;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Platform;

/// <summary>
/// Declares, once, what a Windows-only-shaped capability resolves to on every platform —
/// including the explicit "this platform has no answer for this at all" case.
/// <para>
/// This generalizes the notification/tray-icon problem: some capabilities need a genuinely
/// different implementation per platform (e.g. notifications), while others simply don't exist
/// on mobile at all (e.g. the system tray icon). Both cases are expressed the same way here,
/// so call sites never hand-roll their own <c>#if WINDOWS</c>/null-check.
/// </para>
/// <example>
/// <code>
/// ITrayIconCapability? tray = PlatformCapability&lt;ITrayIconCapability&gt;.Resolve(
///     windows: () => new TrayIconService(...));
/// // tray is null on Android/iOS/MacCatalyst — callers must null-check/no-op.
/// </code>
/// </example>
/// </summary>
/// <typeparam name="T">The capability's abstraction type (usually an interface).</typeparam>
public static class PlatformCapability<T>
    where T : class
{
    /// <summary>
    /// Resolves the capability for <see cref="CurrentPlatform.Current"/>. Any platform argument
    /// left <see langword="null"/> means "not available on this platform" and callers receive a
    /// typed <see langword="null"/> instead of the capability being constructed/called at all.
    /// </summary>
    /// <param name="windows">Factory used on Windows, or <see langword="null"/> if unavailable there.</param>
    /// <param name="android">Factory used on Android, or <see langword="null"/> if unavailable there.</param>
    /// <param name="ios">Factory used on iOS, or <see langword="null"/> if unavailable there.</param>
    /// <param name="macCatalyst">Factory used on Mac Catalyst, or <see langword="null"/> if unavailable there.</param>
    /// <param name="headless">Factory used without a MAUI platform host, or <see langword="null"/> if unavailable there.</param>
    public static T? Resolve(
        Func<T>? windows = null,
        Func<T>? android = null,
        Func<T>? ios = null,
        Func<T>? macCatalyst = null,
        Func<T>? headless = null)
    {
        var factory = CurrentPlatform.Current switch
        {
            AppPlatform.Windows => windows,
            AppPlatform.Android => android,
            AppPlatform.iOS => ios,
            AppPlatform.MacCatalyst => macCatalyst,
            AppPlatform.Headless => headless,
            _ => null,
        };

        return factory?.Invoke();
    }

    /// <summary>
    /// Convenience overload for capabilities that are only implemented on Windows and have no
    /// mobile equivalent whatsoever (e.g. the tray icon). Equivalent to
    /// <c>Resolve(windows: windows)</c> with every other platform explicitly resolving to <see langword="null"/>.
    /// </summary>
    public static T? WindowsOnly(Func<T> windows) => Resolve(windows: windows);

    /// <summary>
    /// Convenience overload for capabilities supported on desktop hosts
    /// (<see cref="AppPlatform.Windows"/> and <see cref="AppPlatform.MacCatalyst"/>).
    /// </summary>
    public static T? DesktopOnly(Func<T> desktop)
    {
        ArgumentNullException.ThrowIfNull(desktop);
        return Resolve(windows: desktop, macCatalyst: desktop);
    }

    /// <summary>
    /// Convenience overload for capabilities supported on mobile hosts
    /// (<see cref="AppPlatform.Android"/> and <see cref="AppPlatform.iOS"/>).
    /// </summary>
    public static T? MobileOnly(Func<T> mobile)
    {
        ArgumentNullException.ThrowIfNull(mobile);
        return Resolve(android: mobile, ios: mobile);
    }

    /// <summary>
    /// Convenience overload for capabilities shared across Apple targets
    /// (<see cref="AppPlatform.iOS"/> and <see cref="AppPlatform.MacCatalyst"/>).
    /// </summary>
    public static T? AppleOnly(Func<T> apple)
    {
        ArgumentNullException.ThrowIfNull(apple);
        return Resolve(ios: apple, macCatalyst: apple);
    }

    /// <summary>
    /// Convenience overload for capabilities supported on all interactive client hosts
    /// (<see cref="AppPlatform.Windows"/>, <see cref="AppPlatform.Android"/>,
    /// <see cref="AppPlatform.iOS"/>, and <see cref="AppPlatform.MacCatalyst"/>), excluding <see cref="AppPlatform.Headless"/>.
    /// </summary>
    public static T? ClientOnly(Func<T> client)
    {
        ArgumentNullException.ThrowIfNull(client);
        return Resolve(windows: client, android: client, ios: client, macCatalyst: client);
    }

    /// <summary>
    /// Resolves the capability for <see cref="CurrentPlatform.Current"/> as an explicit
    /// <see cref="CapabilityToken{T}"/>, carrying either the resolved instance or a non-blank
    /// <paramref name="unsupportedReason"/> (defaulting to a platform-specific diagnostic message).
    /// </summary>
    public static CapabilityToken<T> ResolveToken(
        Func<T>? windows = null,
        Func<T>? android = null,
        Func<T>? ios = null,
        Func<T>? macCatalyst = null,
        Func<T>? headless = null,
        NonEmptyString? unsupportedReason = null)
    {
        if (unsupportedReason is { } providedReason && string.IsNullOrWhiteSpace(providedReason.Value))
        {
            throw new ArgumentException("Unsupported reason must be non-blank.", nameof(unsupportedReason));
        }

        T? resolved = Resolve(
            windows: windows,
            android: android,
            ios: ios,
            macCatalyst: macCatalyst,
            headless: headless);

        if (resolved is not null)
        {
            return CapabilityToken<T>.Available(resolved);
        }

        NonEmptyString effectiveReason = unsupportedReason
            ?? NonEmptyString.From(PlainString.From($"{typeof(T).Name} is not supported on {CurrentPlatform.Current}."));

        return CapabilityToken<T>.Unavailable(effectiveReason);
    }
}
