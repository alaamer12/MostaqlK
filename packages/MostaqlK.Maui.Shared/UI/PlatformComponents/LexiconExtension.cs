using MostaqlK.Core.Sources;
using MostaqlK.Core.Terminology;
using MostaqlK.Services;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// XAML markup extension resolving a <see cref="SemanticTerm"/> for the active source via
/// <see cref="LexiconShortcuts"/>, degrading cleanly to neutral terminology during design-time
/// or pre-initialization XAML inflation.
/// </summary>
[ContentProperty(nameof(Term))]
[AcceptEmptyServiceProvider]
public sealed class LexiconExtension : IMarkupExtension<string>
{
    /// <summary>Semantic domain concept to resolve.</summary>
    public SemanticTerm Term { get; set; }

    /// <summary>Requested BCP-47 language tag (defaults to <c>"ar"</c>).</summary>
    public string Language { get; set; } = "ar";

    /// <inheritdoc />
    public string ProvideValue(IServiceProvider serviceProvider)
    {
        if (!Enum.IsDefined(Term))
        {
            return string.Empty;
        }

        LanguageTag languageTag = LanguageTag.TryFrom(PlainString.From(Language), out LanguageTag parsedLanguage)
            ? parsedLanguage
            : LanguageTag.Arabic;

        IServiceProvider? services = Application.Current?.Handler?.MauiContext?.Services;
        GlobalAppStatusService? status = services?.GetService<GlobalAppStatusService>();
        SourceRegistry? registry = services?.GetService<SourceRegistry>();

        if (status is not null
            && registry is not null
            && status.ActiveSource != default
            && registry.TryGet(status.ActiveSource, out ISourceDescriptor descriptor).Value)
        {
            return LexiconShortcuts.LocalizedTerm(Term, descriptor, languageTag).Singular.Value;
        }

        return LexiconShortcuts.LocalizedTerm(Term, [], languageTag).Singular.Value;
    }

    /// <inheritdoc />
    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}
