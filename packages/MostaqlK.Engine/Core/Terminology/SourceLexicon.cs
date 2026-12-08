using MostaqlK.Core.Languages;
using MostaqlK.Core.Types.Brands;

namespace MostaqlK.Core.Terminology;

/// <summary>
/// Per-source dictionary mapping <see cref="SemanticTerm"/> values to bilingual
/// <see cref="TermForm"/> overrides, falling back to <see cref="Neutral"/> for omitted terms.
/// </summary>
public sealed class SourceLexicon
{
    private readonly IReadOnlyDictionary<SemanticTerm, TermForm> _terms;

    /// <summary>
    /// Shared cross-source neutral terminology used when multiple sources are active or a source
    /// omits an override for a given <see cref="SemanticTerm"/>.
    /// </summary>
    public static SourceLexicon Neutral { get; } = new(
        new Dictionary<SemanticTerm, TermForm>
        {
            [SemanticTerm.Performer] = new("المنفّذ / المستقل", "المنفّذون / المستقلون", "Performer", "Performers"),
            [SemanticTerm.WorkItem] = new("فرصة", "فرص / أعمال", "Work Item", "Opportunities"),
            [SemanticTerm.ServiceItem] = new("خدمة", "خدمات", "Service", "Services"),
            [SemanticTerm.Offer] = new("عرض", "عروض", "Offer", "Offers"),
            [SemanticTerm.Client] = new("عميل", "عملاء", "Client", "Clients"),
            [SemanticTerm.Budget] = new("الميزانية", "الميزانيات", "Budget", "Budgets"),
            [SemanticTerm.Duration] = new("المدة", "المدد", "Duration", "Durations"),
            [SemanticTerm.AwardedStatus] = new("مكتمل / تم التوظيف", "مكتمل / تم التوظيف", "Awarded", "Awarded"),
        });

    /// <summary>
    /// Initializes a <see cref="SourceLexicon"/> from the provided term overrides.
    /// </summary>
    public SourceLexicon(IReadOnlyDictionary<SemanticTerm, TermForm> terms)
    {
        ArgumentNullException.ThrowIfNull(terms);

        var copy = new Dictionary<SemanticTerm, TermForm>(terms.Count);
        foreach ((SemanticTerm key, TermForm value) in terms)
        {
            if (!Enum.IsDefined(key))
            {
                throw new ArgumentOutOfRangeException(nameof(terms), key, "Unknown semantic term.");
            }

            ArgumentNullException.ThrowIfNull(value);
            copy[key] = value;
        }

        _terms = copy.AsReadOnly();
    }

    /// <summary>Explicitly declared term overrides on this lexicon.</summary>
    public IReadOnlyDictionary<SemanticTerm, TermForm> Terms => _terms;

    /// <summary>
    /// Resolves <paramref name="term"/> using this lexicon's override when present, or
    /// <see cref="Neutral"/> otherwise.
    /// </summary>
    public TermForm Resolve(SemanticTerm term)
    {
        if (!Enum.IsDefined(term))
        {
            throw new ArgumentOutOfRangeException(nameof(term), term, "Unknown semantic term.");
        }

        return _terms.TryGetValue(term, out TermForm? form)
            ? form
            : Neutral._terms[term];
    }

    /// <summary>
    /// Resolves <paramref name="term"/> for <paramref name="requestedLanguage"/> via
    /// <paramref name="dictionary"/> (defaulting to <see cref="LanguageDictionaryService.Default"/>).
    /// </summary>
    public LocalizedTerm Resolve(
        SemanticTerm term,
        LanguageTag requestedLanguage,
        LanguageDictionaryService? dictionary = null) =>
        Resolve(term).ResolveFor(requestedLanguage, dictionary);

    /// <summary>
    /// Attempts to retrieve a native override declared directly by this lexicon without falling
    /// back to <see cref="Neutral"/>.
    /// </summary>
    public bool TryGetNative(SemanticTerm term, out TermForm form)
    {
        if (!Enum.IsDefined(term))
        {
            throw new ArgumentOutOfRangeException(nameof(term), term, "Unknown semantic term.");
        }

        if (_terms.TryGetValue(term, out TermForm? found))
        {
            form = found;
            return true;
        }

        form = null!;
        return false;
    }
}
