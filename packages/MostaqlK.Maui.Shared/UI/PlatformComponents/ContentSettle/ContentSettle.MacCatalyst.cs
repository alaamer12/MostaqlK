using CoreGraphics;
using UIKit;

namespace MostaqlK.UI.PlatformComponents.ContentSettle;

/// <summary>
/// MacCatalyst half of <see cref="ContentSettle"/>: performs a smooth 300 ms translateY + fade settle
/// over visible <see cref="UICollectionViewCell"/> rows ordered top-to-bottom, with a bounded
/// per-cell stagger. Honors <see cref="MotionPreferences.IsReducedMotionRequested"/> and cancels
/// cleanly on re-entrancy.
/// </summary>
public static partial class ContentSettle
{
    private const double MobileSettleDurationSeconds = 0.30;
    private const double MobileStaggerSeconds = 0.035;
    private static readonly nfloat MobileDipOffsetPt = 12f;
    private static readonly nfloat MobileStartAlpha = 0.65f;

    private static readonly List<WeakReference<UIView>> ActiveCells = [];

    static partial void PerformSettle(CollectionView feed)
    {
        AbortInFlightCore();

        if (MotionPreferences.IsReducedMotionRequested)
        {
            return;
        }

        if (feed.Handler?.PlatformView is not UIView platformRoot)
        {
            return;
        }

        var collectionView = FindCollectionView(platformRoot);
        if (collectionView is null)
        {
            return;
        }

        var cells = collectionView.VisibleCells
            .OrderBy(static c => c.Frame.Y)
            .Take(SettleMaxItems)
            .ToArray();

        double maxDelay = Math.Max(0, (SettleMaxTotalMs / 1000.0) - MobileSettleDurationSeconds);

        for (int i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            double delay = Math.Min(i * MobileStaggerSeconds, maxDelay);

            cell.Transform = CGAffineTransform.MakeTranslation(0, MobileDipOffsetPt);
            cell.Alpha = MobileStartAlpha;
            ActiveCells.Add(new WeakReference<UIView>(cell));

            UIView.Animate(
                MobileSettleDurationSeconds,
                delay,
                UIViewAnimationOptions.CurveEaseOut
                    | UIViewAnimationOptions.AllowUserInteraction
                    | UIViewAnimationOptions.BeginFromCurrentState,
                () =>
                {
                    cell.Transform = CGAffineTransform.MakeIdentity();
                    cell.Alpha = 1f;
                },
                static () => { });
        }
    }

    static partial void AbortInFlightCore()
    {
        if (ActiveCells.Count == 0)
        {
            return;
        }

        foreach (var weak in ActiveCells)
        {
            if (weak.TryGetTarget(out var view))
            {
                try
                {
                    view.Layer.RemoveAllAnimations();
                    view.Transform = CGAffineTransform.MakeIdentity();
                    view.Alpha = 1f;
                }
                catch (Exception ex)
                {
                    _ = ex; // Cell may already be recycled or released.
                }
            }
        }

        ActiveCells.Clear();
    }

    private static UICollectionView? FindCollectionView(UIView root, int depth = 0)
    {
        if (root is UICollectionView direct)
        {
            return direct;
        }

        if (depth > 8)
        {
            return null;
        }

        foreach (var subview in root.Subviews)
        {
            if (FindCollectionView(subview, depth + 1) is { } found)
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
