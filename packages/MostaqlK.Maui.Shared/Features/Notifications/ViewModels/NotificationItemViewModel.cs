using CommunityToolkit.Mvvm.ComponentModel;
using MostaqlK.Core.Formatting;
using MostaqlK.Models;
using MostaqlK.Types.Brands;

namespace MostaqlK.Features.Notifications.ViewModels;

/// <summary>
/// View-model wrapping a single <see cref="ProjectSummary"/> for the notification center flyout,
/// exposing dynamic relative time computation and bindable unread state.
/// </summary>
public sealed partial class NotificationItemViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProjectId))]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(IsUnread))]
    [NotifyPropertyChangedFor(nameof(PostedRelative))]
    [NotifyPropertyChangedFor(nameof(Url))]
    public partial ProjectSummary Project { get; set; }

    public NotificationItemViewModel(ProjectSummary project)
    {
        Project = project;
    }

    public long ProjectId => Project.ProjectId.Primitive.Value;

    public SourceId Source => Project.Source;

    public string Title => Project.Title.ToString();

    public bool IsUnread => Project.IsUnread.Value;

    /// <summary>Dynamic relative time calculated from the project's discovered timestamp.</summary>
    public string PostedRelative => ArabicRelativeTime.Since(Project.DiscoveredAt).Value;

    public string? Url => Project.Url.ToString();
}
