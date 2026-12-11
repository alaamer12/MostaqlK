using MostaqlK.Core;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Notifications;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace MostaqlK.Infrastructure.Notifications;

/// <summary>
/// Robust WinRT-based toast notification variation.
/// Works reliably for unpackaged apps via Start Menu shortcut + AUMID.
/// </summary>
public sealed class WinRtVariation : IToastVariation
{
    private bool _registered;

    public void EnsureRegistered()
    {
        if (_registered) return;

        // Unpackaged apps MUST have a Start Menu shortcut with a matching AUMID for 
        // ToastNotificationManager to accept the notification.
        ToastAumidRegistrar.EnsureRegistered();

        // Classic WinRT toasts have no built-in click event for Win32 apps; without this COM
        // activator registered, clicking the toast body silently does nothing (see ToastActivator).
        ToastActivator.Register();
        _registered = true;

        InteractionLogger.Mark(PlainString.From("WinRtVariation.EnsureRegistered"), PlainString.From("A"), new { Aumid = ToastAumidRegistrar.Aumid });
    }

    public Task<Result<PlainBool>> SendAsync(IReadOnlyList<ProjectSummary> projects)
    {
        try
        {
            var toastXml = projects.Count == 1
                ? BuildIndividualToastXml(projects[0])
                : BuildGroupedToastXml(projects);

            var toast = new ToastNotification(toastXml);
            ToastNotificationManager.CreateToastNotifier(ToastAumidRegistrar.Aumid).Show(toast);

            InteractionLogger.Mark(PlainString.From("WinRtVariation.SendAsync"), PlainString.From("A"), new { Count = projects.Count });
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("WinRtVariation.SendAsync"), ex, new { Count = projects.Count });
            return Task.FromResult(Result<PlainBool>.Err(NotificationErrors.ToastDeliveryFailed(ex)));
        }
    }

    private static XmlDocument BuildIndividualToastXml(ProjectSummary project)
    {
        var originalDescription = project.Description;
        var description = TextTruncator.Truncate(originalDescription, PositiveInt.From(PlainInt.From(200))).Value;
        var title = project.Title.ToString();
        var projectUrl = project.Url.ToString();

        InteractionLogger.Mark(PlainString.From("WinRtVariation.BuildIndividualToastXml"), PlainString.From("A"), new
        {
            TitleLength = title.Length,
            DescriptionLength = originalDescription.Length,
            TruncatedLength = description.Length
        });

        var actionsXml = string.IsNullOrWhiteSpace(projectUrl)
            ? string.Empty
            : $@"<actions>
        <action content='{NotificationCopy.ViewOnSource(project.Source).Value}' 
                arguments='openUrl={Uri.EscapeDataString(projectUrl)}' />
    </actions>";

        // §6 (B5): every individual toast now stamps its source id (including the default source) so
        // activation resolves the project's OWN source and a stale/garbled payload is ignored rather
        // than silently routed to the default source's same-numbered project. Only the raw launch
        // ARGUMENT grows; AppRoutes still omits `&sourceId=` on the mostaql ROUTE, so deep-link/route
        // behavior is unchanged.
        var sourceParam = $"&amp;sourceId={Uri.EscapeDataString(project.Source.ToString())}";

        var toastXmlString = $@"
<toast lang='ar-SA' launch='projectId={project.ProjectId.Primitive.Value}{sourceParam}'>
    <visual lang='ar-SA'>
        <binding template='ToastGeneric'>
            <text>{System.Security.SecurityElement.Escape(title)}</text>
            <text>{System.Security.SecurityElement.Escape(description)}</text>
        </binding>
    </visual>
    {actionsXml}
</toast>";

        var xml = new XmlDocument();
        xml.LoadXml(ToastBranding.ApplyToBindingXml(PlainString.From(toastXmlString), ToastBrandingResolver.For(project.Source)).Value);
        return xml;
    }


    private static XmlDocument BuildGroupedToastXml(IReadOnlyList<ProjectSummary> projects)
    {
        // A grouped batch has exactly one producing source (NotificationGrouper buckets per source),
        // so the header can — and does — name it, and the launch argument can carry it.
        var source = projects[0].Source;
        var header = NotificationCopy.GroupedHeader(source, PositiveInt.From(PlainInt.From(projects.Count))).Value;

        var firstUrlProject = projects.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.Url.ToString()));
        var firstUrl = firstUrlProject?.Url.ToString();
        var actionsXml = firstUrlProject is null || string.IsNullOrWhiteSpace(firstUrl)
            ? string.Empty
            : $@"<actions>
        <action content='{NotificationCopy.ViewOnSource(firstUrlProject.Source).Value}' 
                arguments='openUrl={Uri.EscapeDataString(firstUrl)}' />
    </actions>";

        // `sourceId` on a GROUPED toast is new: it is what makes the existing morph-first activation in
        // ToastActivator.OnActivated fire for a grouped click too, so a Nafezly notification opens the
        // app on Nafezly rather than on whichever source happened to be active.
        var toastXmlString = $@"
<toast lang='ar-SA' launch='filter=unread&amp;sourceId={Uri.EscapeDataString(source.ToString())}'>
    <visual lang='ar-SA'>
        <binding template='ToastGeneric'>
            <text>{System.Security.SecurityElement.Escape(header)}</text>
        </binding>
    </visual>
    {actionsXml}
</toast>";

        var xml = new XmlDocument();
        xml.LoadXml(ToastBranding.ApplyToBindingXml(PlainString.From(toastXmlString), ToastBrandingResolver.For(source)).Value);
        return xml;
    }
}
