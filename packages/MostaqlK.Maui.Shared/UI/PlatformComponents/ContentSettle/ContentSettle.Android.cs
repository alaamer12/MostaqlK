using Android.Views;
using Android.Views.Animations;
using AndroidX.RecyclerView.Widget;
using AView = Android.Views.View;

namespace MostaqlK.UI.PlatformComponents.ContentSettle;

/// <summary>
/// Android half of <see cref="ContentSettle"/>: performs a smooth 300 ms translateY + fade
/// settle over realized <see cref="RecyclerView"/> children using native
/// <see cref="ViewPropertyAnimator"/>, with a bounded per-card stagger. Honors
/// <see cref="MotionPreferences.IsReducedMotionRequested"/> and cancels cleanly on re-entrancy.
/// </summary>
public static partial class ContentSettle
{
    private const long MobileSettleDurationMs = 300;
    private const long MobileStaggerMs = 35;
    private const float MobileDipOffsetDp = 12f;
    private const float MobileStartAlpha = 0.65f;

    private static readonly List<WeakReference<AView>> ActiveViews = [];

    static partial void PerformSettle(CollectionView feed)
    {
        AbortInFlightCore();

        if (MotionPreferences.IsReducedMotionRequested)
        {
            return;
        }

        if (feed.Handler?.PlatformView is not AView platformRoot)
        {
            return;
        }

        var recycler = FindRecyclerView(platformRoot);
        if (recycler is null)
        {
            return;
        }

        float density = recycler.Resources?.DisplayMetrics?.Density ?? 1f;
        float offsetPx = MobileDipOffsetDp * density;
        int count = Math.Min(recycler.ChildCount, SettleMaxItems);
        long maxDelay = Math.Max(0, (long)SettleMaxTotalMs - MobileSettleDurationMs);

        for (int i = 0; i < count; i++)
        {
            if (recycler.GetChildAt(i) is not AView child)
            {
                continue;
            }

            long delay = Math.Min(i * MobileStaggerMs, maxDelay);
            child.TranslationY = offsetPx;
            child.Alpha = MobileStartAlpha;

            ActiveViews.Add(new WeakReference<AView>(child));
            child.Animate()
                ?.TranslationY(0f)
                .Alpha(1f)
                .SetStartDelay(delay)
                .SetDuration(MobileSettleDurationMs)
                .SetInterpolator(new DecelerateInterpolator(1.5f))
                .Start();
        }
    }

    static partial void AbortInFlightCore()
    {
        if (ActiveViews.Count == 0)
        {
            return;
        }

        foreach (var weak in ActiveViews)
        {
            if (weak.TryGetTarget(out var view))
            {
                try
                {
                    view.Animate()?.Cancel();
                    view.TranslationY = 0f;
                    view.Alpha = 1f;
                }
                catch (Exception ex)
                {
                    _ = ex; // View may already be recycled or detached.
                }
            }
        }

        ActiveViews.Clear();
    }

    private static RecyclerView? FindRecyclerView(AView root, int depth = 0)
    {
        if (root is RecyclerView direct)
        {
            return direct;
        }

        if (depth > 8 || root is not ViewGroup group)
        {
            return null;
        }

        for (int i = 0; i < group.ChildCount; i++)
        {
            if (group.GetChildAt(i) is AView child && FindRecyclerView(child, depth + 1) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    // FEED BUG HUNT diagnostics are Windows-only (WinUI realization probe); mobile feeds settle
    // through the compositor pass above, so these seams are deliberate no-ops here.
    static partial void ProbeFeed(CollectionView feed, string tag)
    {
        // No-op off Windows: no native items-virtualizer diagnostics to probe.
    }

    static partial void WatchContainersFeed(CollectionView feed)
    {
        // No-op off Windows: no native item containers to watch.
    }
}
