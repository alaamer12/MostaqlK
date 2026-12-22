namespace MostaqlK.Infrastructure.Notifications;

/// <summary>
/// Canary-channel half of <see cref="ToastActivator"/>: the toast-activation COM CLSID must be a
/// compile-time constant for the <c>[Guid]</c> attribute, so it cannot reuse
/// <c>ChannelIdentity.ToastActivatorClsid</c> (deliberately <c>static readonly</c> — the PublicAPI
/// analyzer cannot record per-channel const values). Keep in sync with
/// <c>packages/MostaqlK.Foundation/Core/Platform/ChannelIdentity.Canary.cs</c>.
/// </summary>
public static partial class ToastActivator
{
    /// <summary>Fixed CLSID for this app's toast activation COM server. Must match the value
    /// written to the registry and stamped on the Start Menu shortcut by <c>ToastAumidRegistrar</c>.</summary>
    public const string ClsidString = "A1C0D5E2-7B34-4C8F-9E6A-2D7B4F1C8E30";
}
