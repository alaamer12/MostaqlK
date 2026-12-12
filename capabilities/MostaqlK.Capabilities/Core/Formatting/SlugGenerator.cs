using System.Text;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Formatting;

/// <summary>
/// Generates the URL-path slug both monitored sites derive from a project title
/// («توزيع انارة مكتبي» → <c>%D8%AA%D9%88%D8%B2%D9%8A%D8%B9-%D8%A7%D9%86%D8%A7%D8%B1%D8%A9-%D9%85%D9%83%D8%AA%D8%A8%D9%8A</c>).
/// Language-agnostic: Unicode letters and numbers in any script are kept, every other
/// character collapses into a single <c>-</c> separator, and non-ASCII output is
/// percent-encoded UTF-8 — matching the form the sites themselves emit in hrefs.
/// </summary>
public static class SlugGenerator
{
    /// <summary>
    /// Attempts to derive a <see cref="UrlSlug"/> from a project title. Returns false
    /// only when the title carries no letter or digit at all (a title of pure
    /// punctuation cannot name a slug); callers pick their own fallback.
    /// </summary>
    public static bool TryFromTitle(ProjectTitle title, out UrlSlug slug)
    {
        slug = default;
        var raw = title.Primitive.Value;
        var builder = new StringBuilder(raw.Length);
        var pendingSeparator = false;
        foreach (var c in raw)
        {
            if (char.IsLetterOrDigit(c))
            {
                if (pendingSeparator && builder.Length > 0)
                {
                    builder.Append('-');
                }

                pendingSeparator = false;
                builder.Append(c);
            }
            else
            {
                pendingSeparator = true;
            }
        }

        if (builder.Length == 0)
        {
            return false;
        }

        // Uri.EscapeDataString leaves ASCII letters/digits and '-' untouched and encodes
        // every non-ASCII letter as uppercase %XX UTF-8 — exactly the site's slug form.
        return UrlSlug.TryFrom(PlainString.From(Uri.EscapeDataString(builder.ToString())), out slug);
    }
}
