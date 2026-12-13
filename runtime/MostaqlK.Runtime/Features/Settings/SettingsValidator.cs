using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Settings;

/// <summary>
/// The one place a settings value is checked before it is persisted. Every rule is read off the
/// <see cref="SettingsDescriptor"/> — bounds, validation kind and the Arabic message template —
/// so a row's constraints live in exactly one file and a source that overrides `Min` also changes
/// what is accepted, without a code path knowing about it.
/// <para>
/// This replaces the per-property range checks the settings view-model used to hand-write (four
/// copies of "if (value &lt; min || value &gt; max)" with four different literals and four
/// different messages, which is how the screen ended up advertising bounds the services never
/// enforced).
/// </para>
/// </summary>
public static class SettingsValidator
{
    /// <summary>
    /// <c>null</c> when <paramref name="value"/> satisfies the descriptor's rule; the Arabic
    /// message to show otherwise. <c>{0}</c>=min, <c>{1}</c>=max, <c>{2}</c>=offending value.
    /// </summary>
    public static DiagnosticMessage? Validate(SettingsDescriptor descriptor, PlainString? value) => descriptor.Validation switch
    {
        SettingsValidationKind.None => null,
        SettingsValidationKind.IntRange => IntRange(descriptor, value, descriptor.Min?.Value ?? int.MinValue, descriptor.Max?.Value ?? int.MaxValue),
        SettingsValidationKind.IntMin => IntRange(descriptor, value, descriptor.Min?.Value ?? 1, int.MaxValue),
        SettingsValidationKind.EnumIndex => EnumIndex(descriptor, value),
        SettingsValidationKind.CookieParse => CookieShape(descriptor, value),
        _ => throw new ArgumentOutOfRangeException(nameof(descriptor), descriptor.Validation,
            $"Unhandled {nameof(SettingsValidationKind)} — every kind the catalog can declare must be checked here."),
    };

    private static DiagnosticMessage? IntRange(SettingsDescriptor d, PlainString? value, int min, int max)
    {
        int? parsed = value is { } text && int.TryParse(text.Value, System.Globalization.CultureInfo.InvariantCulture, out int fromText)
            ? fromText
            // An empty or non-numeric field is not "no change": the row must say why it refused it.
            : null;

        if (parsed is null || parsed < min || parsed > max)
        {
            return Message(d, parsed, min, max);
        }

        return null;
    }

    private static DiagnosticMessage? EnumIndex(SettingsDescriptor d, PlainString? value)
    {
        var text = value?.Value;
        var options = d.Options ?? [];
        return options.Any(o => string.Equals(o.Value.ToString(), text, StringComparison.Ordinal)) ? null : Message(d, null, 0, options.Count - 1);
    }

    private static DiagnosticMessage? CookieShape(SettingsDescriptor d, PlainString? value)
    {
        var raw = value?.Value;
        return string.IsNullOrWhiteSpace(raw)
            || (value is { } cookieText && CookieParser.ParseFile(cookieText) is not null)
            ? null
            : Message(d, null, 0, 0);
    }

    private static DiagnosticMessage Message(SettingsDescriptor d, int? value, int min, int max) =>
        DiagnosticMessage.From(PlainString.From(
            (d.ErrorAr?.Value ?? "قيمة غير صالحة.")
                .Replace("{0}", min.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Replace("{1}", max.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Replace("{2}", value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "")));
}
