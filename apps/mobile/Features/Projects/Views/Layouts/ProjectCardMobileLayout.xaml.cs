using System.ComponentModel;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.UI.PlatformComponents;

namespace MostaqlK.Features.Projects.Views.Layouts;

/// <summary>
/// Mobile project card. Ports the desktop row's unread→read cross-fade
/// (<see cref="ProjectCardWindowsLayout"/>) to the card surface: the brand wash and the
/// "غير مقروء" dot fade out together over 260ms when the view-model flips
/// <see cref="ProjectCardViewModel.IsUnread"/> to read, instead of cutting. The corner ribbon
/// (<c>ds:NewRibbonBadge</c>) runs its own matching fade from its <c>IsActive</c> binding.
/// </summary>
public partial class ProjectCardMobileLayout : ContentView
{
    /// <summary>Length of the unread→read cross-fade (wash + dot). Reduced motion collapses it to 0.</summary>
    private const uint ReadTransitionMs = 260;

    private ProjectCardViewModel? _boundViewModel;
    private bool _wasUnread;

    public ProjectCardMobileLayout()
    {
        InitializeComponent();
    }

    public ProjectCardMobileLayout(ProjectCardViewModel viewModel) : this()
    {
        BindingContext = viewModel;
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();

        if (_boundViewModel is not null)
        {
            _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _boundViewModel = BindingContext as ProjectCardViewModel;
        if (_boundViewModel is null)
        {
            return;
        }

        _boundViewModel.PropertyChanged += OnViewModelPropertyChanged;

        // Recycled containers land here with a fresh VM: snap to its state, never animate.
        _wasUnread = _boundViewModel.IsUnread;
        ApplyUnreadVisuals(_wasUnread);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!string.Equals(e.PropertyName, nameof(ProjectCardViewModel.IsUnread), StringComparison.Ordinal) || _boundViewModel is null)
        {
            return;
        }

        var unread = _boundViewModel.IsUnread;
        if (_wasUnread && !unread)
        {
            _ = FadeOutUnreadVisuals();
        }
        else
        {
            ApplyUnreadVisuals(unread);
        }

        _wasUnread = unread;
    }

    private void ApplyUnreadVisuals(bool unread)
    {
        // A still-running mark-read fade must not overwrite a recycled container's fresh state.
        UnreadWash.CancelAnimations();
        UnreadIndicator.CancelAnimations();

        UnreadWash.Opacity = 0.06;
        UnreadWash.IsVisible = unread;
        UnreadIndicator.Opacity = 1;
        UnreadIndicator.IsVisible = unread;
    }

    /// <summary>The professional mark-read flip: wash and unread dot fade out together (the ribbon
    /// runs its own matching fade), so "mark all as read" reads as a wave across the feed instead
    /// of a hard cut. Opacity-only — no transform objects (animation-safety.md rule 2).</summary>
    private async Task FadeOutUnreadVisuals()
    {
        var duration = MotionPreferences.IsReducedMotionRequested ? 0u : ReadTransitionMs;

        _ = UnreadWash.FadeToAsync(0, duration, Easing.CubicOut);
        await UnreadIndicator.FadeToAsync(0, duration, Easing.CubicOut);

        // A re-activation (unread again, or container rebind) during the fade owns the state now.
        if (_wasUnread)
        {
            return;
        }

        UnreadWash.IsVisible = false;
        UnreadIndicator.IsVisible = false;
    }
}
