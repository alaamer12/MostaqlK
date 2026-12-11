using System.Text.Json;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Models;

/// <summary>
/// Everything a completeness measurement can look at for one source: the stored profile row plus the
/// field set of the last usable crawl (<see cref="ProfileSnapshot.FieldsJson"/>, R2.8). It exists so the
/// canon can be ONE list over both kinds of slot — R2.5's «every empty canon slot becomes a row to
/// fill» and the locked read slots are the same object, measured the same way.
/// <para>
/// <see cref="Scraped"/> is empty until a profile read exists, which is what makes a read slot show up
/// as missing rather than as a zero. Keys are the canon's own snake_case vocabulary (R2.4), so a value
/// written by tomorrow's extractor is found by today's measurement without a rename.
/// </para>
/// </summary>
public sealed record ProfileFacts(UserProfile Profile, IReadOnlyDictionary<ProfileCanonKey, PlainString?> Scraped)
{
    /// <summary>No crawl has been usable: every read slot is unanswered, which is a fact, not a number.</summary>
    public static readonly IReadOnlyDictionary<ProfileCanonKey, PlainString?> NoScrape =
        new Dictionary<ProfileCanonKey, PlainString?>();

    public static ProfileFacts ManualOnly(UserProfile? profile) =>
        new(profile ?? new UserProfile { Source = SourceId.LegacyDefaultSource }, NoScrape);

    /// <summary>True when the crawl actually produced a value for this canon key (blank is not a value).</summary>
    public PlainBool HasScraped(ProfileCanonKey key) =>
        PlainBool.From(Scraped.TryGetValue(key, out PlainString? value) && value is { } plain && !plain.IsNullOrWhiteSpace);

    /// <summary>The value as the site printed it, or null. Read-only: nothing here re-formats a fact.</summary>
    public NonEmptyString? ScrapedValue(ProfileCanonKey key) =>
        Scraped.TryGetValue(key, out PlainString? value)
        && value is { } plain
        && NonEmptyString.TryFrom(plain, out NonEmptyString nonEmpty)
            ? nonEmpty
            : null;

    /// <summary>
    /// The <c>fields_json</c> of one snapshot as a flat canon-key map. Non-strings are kept as the text
    /// the site printed (a percentage and a date are both facts, not numbers to compare); anything that
    /// is not a JSON object of scalars yields no facts rather than throwing, because a malformed read is
    /// the extractor's problem to fix and not this page's to crash over.
    /// </summary>
    public static IReadOnlyDictionary<ProfileCanonKey, PlainString?> ParseScrapedFields(PlainString? fieldsJson)
    {
        if (fieldsJson is not { } json || json.IsNullOrWhiteSpace)
        {
            return NoScrape;
        }

        try
        {
            using var doc = JsonDocument.Parse(json.Value);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return NoScrape;
            }

            var fields = new Dictionary<ProfileCanonKey, PlainString?>();
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (!ProfileCanonKey.TryFrom(PlainString.From(property.Name), out ProfileCanonKey canonKey))
                {
                    continue;
                }

                string? rawValue = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.Null => null,
                    // An empty list is the extractor saying "none", which is not a filled slot.
                    JsonValueKind.Array => property.Value.GetArrayLength() > 0
                        ? property.Value.GetRawText()
                        : null,
                    _ => property.Value.GetRawText(),
                };
                fields[canonKey] = rawValue is null ? null : PlainString.From(rawValue);
            }

            return fields;
        }
        catch (JsonException)
        {
            return NoScrape;
        }
    }
}
