namespace MostaqlK.Core.Environment;

/// <summary>
/// Business identity constants — the single origin for product naming used
/// across surfaces. Contact addresses that differ per environment come from
/// the registry-backed variables, never literals at call sites.
/// </summary>
public static class EnvironmentBusiness
{
    /// <summary>Product display name — derived from the single brand origin, never re-literalized.</summary>
    public const string ProductName = Platform.ChannelIdentity.BaseAppName;

    /// <summary>Canonical root domain once the marketing surface ships; empty until then.</summary>
    public const string RootDomain = "";

    /// <summary>Default From display name for transactional mail (mailbox comes from env).</summary>
    public const string MailFromDisplayName = Platform.ChannelIdentity.BaseAppName;
}
