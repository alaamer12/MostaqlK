using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Pure project↔subscriber matching (Ring 1). Empty source set = all sources; empty category
/// set = all categories. A project matches a category when its slug equals the project's
/// category or appears in its skill list (case-insensitive ordinal).
/// </summary>
public static class ProjectMatchPolicy
{
    /// <summary>Whether <paramref name="project"/> should alert <paramref name="subscriber"/>.</summary>
    public static PlainBool Matches(SubscriberSnapshot subscriber, CachedProject project)
    {
        ArgumentNullException.ThrowIfNull(subscriber);
        ArgumentNullException.ThrowIfNull(project);

        if (subscriber.State != SubscriberState.Active)
        {
            return PlainBool.False;
        }

        if (subscriber.Sources.Count > 0
            && !subscriber.Sources.Contains(project.SourceId))
        {
            return PlainBool.False;
        }

        if (subscriber.Categories.Count == 0)
        {
            return PlainBool.True;
        }

        var categorySlug = project.CategorySlug?.Value;
        foreach (var wanted in subscriber.Categories)
        {
            if (string.Equals(categorySlug, wanted.Value, StringComparison.OrdinalIgnoreCase))
            {
                return PlainBool.True;
            }

            if (project.Skills.Any(skill =>
                string.Equals(skill.Primitive.Value, wanted.Value, StringComparison.OrdinalIgnoreCase)))
            {
                return PlainBool.True;
            }
        }

        return PlainBool.False;
    }
}
