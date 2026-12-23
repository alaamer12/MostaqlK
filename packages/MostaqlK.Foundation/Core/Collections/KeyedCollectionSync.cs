using System.Collections.ObjectModel;

namespace MostaqlK.Core.Collections;

/// <summary>
/// Reconciles an <see cref="ObservableCollection{T}"/> to a desired ordered membership using
/// ONLY <c>Add</c>/<c>Remove</c>/<c>Move</c> notifications — never <c>Clear()</c>+re-add — so a
/// bound virtualized list keeps its scroll anchor and realized containers while rows enter,
/// leave, or re-rank underneath it (reactive plan R2.1 / RX-09).
/// </summary>
public static class KeyedCollectionSync
{
    /// <summary>
    /// Mutates <paramref name="target"/> until it holds exactly the items of
    /// <paramref name="desiredOrder"/> in that order. Items are matched by the default
    /// <see cref="EqualityComparer{T}"/> (reference equality for card view-models); duplicate
    /// entries in <paramref name="desiredOrder"/> collapse to their first occurrence.
    /// </summary>
    /// <typeparam name="T">Item type; must be usable as an <see cref="ObservableCollection{T}"/> element.</typeparam>
    /// <param name="target">The live bound collection (mutated in place).</param>
    /// <param name="desiredOrder">The wanted membership, in wanted order.</param>
    public static void Sync<T>(ObservableCollection<T> target, IReadOnlyList<T> desiredOrder)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(desiredOrder);

        // Pass 1 — drop rows the desired set no longer wants (backwards so indexes stay valid).
        if (desiredOrder.Count == 0)
        {
            for (var i = target.Count - 1; i >= 0; i--)
            {
                target.RemoveAt(i);
            }

            return;
        }

        var unique = desiredOrder.Distinct().ToList();
        var wanted = new HashSet<T>(unique);

        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(target[i]))
            {
                target.RemoveAt(i);
            }
        }

        // Pass 2 — walk the wanted order; survivors keep their instances, newcomers Insert at
        // their slot, and rows out of rank Move. Every step raises a granular notification.
        for (var i = 0; i < unique.Count; i++)
        {
            var item = unique[i];
            var current = target.IndexOf(item);
            if (current < 0)
            {
                target.Insert(i, item);
            }
            else if (current != i)
            {
                target.Move(current, i);
            }
        }
    }
}
