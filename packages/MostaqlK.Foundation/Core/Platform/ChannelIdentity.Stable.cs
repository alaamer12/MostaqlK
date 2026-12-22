namespace MostaqlK.Core.Platform;

/// <summary>Stable-channel fulfilment of the <see cref="ChannelIdentity"/> seams. Compiled only when the build's <c>Channel</c> is not <c>canary</c>.</summary>
public static partial class ChannelIdentity
{
    // readonly, never const — see the Suffix comment in ChannelIdentity.cs for why.
    public static readonly string BuildSuffix = "";

    /// <summary>Existing stable CLSID — must never change or toast clicks break for installed users.</summary>
    // readonly, never const — the PublicAPI analyzer records const values, which differ per channel.
    public static readonly string ToastActivatorClsid = "6A6D9142-4F91-4C6A-9C7B-6B6A6E5D9A11";
}
