namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// The one place a Mostaql profile URL is composed (v4 R1.4 / R2.8). Separate from the reader because
/// the interesting property — a username is <b>data</b>, never a path — is worth testing on its own,
/// and a file that only builds a string links into the offline harness while a reader that needs the
/// HTTP stack and a repository does not.
/// </summary>
public static class MostaqlProfileRoute
{
    private const string Root = "https://mostaql.com/u/";

    /// <summary>
    /// The canonical profile slug for a username, or null when there is nothing to read. The site keys
    /// <c>/u/</c> on the username itself (D37: Mostaql's numeric id is session-only), so this is the
    /// identity every profile read is addressed by.
    /// </summary>
    public static string? SlugFor(string? username)
    {
        var trimmed = username?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>
    /// <c>https://mostaql.com/u/{escaped}</c>. Escaping is not decoration: the username arrives from a
    /// user's own edit of their profile, so an unescaped <c>../</c>, an embedded query, or a second path
    /// segment would turn «read my profile» into «fetch an arbitrary page on this host» — a
    /// same-origin redirect the rest of the pipeline would then parse as if it were a profile.
    /// </summary>
    public static string? For(string? username)
    {
        var slug = SlugFor(username);
        return slug is null ? null : Root + Uri.EscapeDataString(slug);
    }
}
