using MostaqlK.Core.Languages;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Terminology;

/// <summary>
/// Result of resolving a <see cref="SemanticTerm"/> for the currently selected sources.
/// </summary>
/// <param name="Form">Primary bilingual term form to render (native on single-source scope, neutral on multi-source/empty scope).</param>
/// <param name="IsNative"><see cref="PlainBool.True"/> when a single source is selected and supplies a native override.</param>
/// <param name="NativeSourceId">The single source supplying the native form, or <see langword="null"/> when neutral.</param>
/// <param name="PerSourceForms">Resolved term form for every distinct source in the selection.</param>
public sealed record ResolvedTerm(
    TermForm Form,
    PlainBool IsNative,
    SourceId? NativeSourceId,
    IReadOnlyDictionary<SourceId, TermForm> PerSourceForms);

/// <summary>
/// Language-resolved result for a <see cref="SemanticTerm"/> across selected <see cref="ISourceDescriptor"/>s.
/// </summary>
/// <param name="Form">Resolved singular/plural form for the matched language.</param>
/// <param name="ResolvedLanguage">The actual <see cref="LanguageTag"/> that satisfied the fallback lookup.</param>
/// <param name="IsNative"><see cref="PlainBool.True"/> when a single source is selected and supplies a native override.</param>
/// <param name="NativeSourceId">The single source supplying the native form, or <see langword="null"/> when neutral.</param>
/// <param name="PerSourceForms">Language-resolved term form for every distinct source in the selection.</param>
public sealed record ResolvedLocalizedTerm(
    LocalizedTerm Form,
    LanguageTag ResolvedLanguage,
    PlainBool IsNative,
    SourceId? NativeSourceId,
    IReadOnlyDictionary<SourceId, LocalizedTerm> PerSourceForms);

/// <summary>
/// Resolves platform-adaptive or neutral terminology across one or more selected <see cref="ISourceDescriptor"/>s.
/// </summary>
public static class LexiconResolver
{
    /// <summary>
    /// Resolves <paramref name="term"/> across <paramref name="selectedSources"/>.
    /// Single-source scopes return the source's native form when declared; empty or multi-source
    /// scopes return <see cref="SourceLexicon.Neutral"/> while preserving each source's form in
    /// <see cref="ResolvedTerm.PerSourceForms"/>.
    /// </summary>
    public static ResolvedTerm Resolve(
        SemanticTerm term,
        IReadOnlyList<ISourceDescriptor> selectedSources)
    {
        ArgumentNullException.ThrowIfNull(selectedSources);
        if (!Enum.IsDefined(term))
        {
            throw new ArgumentOutOfRangeException(nameof(term), term, "Unknown semantic term.");
        }

        var distinctSources = new List<ISourceDescriptor>();
        var perSourceForms = new Dictionary<SourceId, TermForm>();

        foreach (ISourceDescriptor source in selectedSources)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (perSourceForms.TryAdd(source.Id, source.Lexicon.Resolve(term)))
            {
                distinctSources.Add(source);
            }
        }

        if (distinctSources.Count == 1)
        {
            ISourceDescriptor single = distinctSources[0];
            if (single.Lexicon.TryGetNative(term, out TermForm nativeForm).Value)
            {
                return new ResolvedTerm(
                    nativeForm,
                    IsNative: PlainBool.True,
                    NativeSourceId: single.Id,
                    perSourceForms.AsReadOnly());
            }
        }

        return new ResolvedTerm(
            SourceLexicon.Neutral.Resolve(term),
            IsNative: PlainBool.False,
            NativeSourceId: null,
            perSourceForms.AsReadOnly());
    }

    /// <summary>
    /// Resolves <paramref name="term"/> across <paramref name="selectedSources"/> for
    /// <paramref name="requestedLanguage"/> using <paramref name="dictionary"/> (defaulting to
    /// <see cref="LanguageDictionaryService.Default"/>).
    /// </summary>
    public static ResolvedLocalizedTerm Resolve(
        SemanticTerm term,
        IReadOnlyList<ISourceDescriptor> selectedSources,
        LanguageTag requestedLanguage,
        LanguageDictionaryService? dictionary = null)
    {
        ResolvedTerm bilingual = Resolve(term, selectedSources);
        (LocalizedTerm primaryForm, LanguageTag resolvedLanguage) =
            bilingual.Form.ResolveWithLanguage(requestedLanguage, dictionary);

        var perSourceLocalized = new Dictionary<SourceId, LocalizedTerm>(bilingual.PerSourceForms.Count);
        foreach ((SourceId sourceId, TermForm sourceForm) in bilingual.PerSourceForms)
        {
            perSourceLocalized[sourceId] = sourceForm.ResolveFor(requestedLanguage, dictionary);
        }

        return new ResolvedLocalizedTerm(
            primaryForm,
            resolvedLanguage,
            bilingual.IsNative,
            bilingual.NativeSourceId,
            perSourceLocalized.AsReadOnly());
    }
}
