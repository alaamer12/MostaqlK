using MostaqlK.Core.Access;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Localization;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Access;

/// <summary>One rendered access-gate message: text plus optional inline keyboard rows.</summary>
/// <param name="Text">HTML-safe message body (copy pack escapes interpolated dynamic parts).</param>
/// <param name="Keyboard">Inline keyboard rows in <c>SendMessageAsync</c> shape; null = no buttons.</param>
public sealed record TelegramAccessRender(
    NonEmptyString Text,
    IReadOnlyList<IReadOnlyList<(NonEmptyString Label, TelegramCallbackData CallbackData)>>? Keyboard);

/// <summary>
/// ADR-0021 verdict → Telegram message renderer. Pure and exhaustive via Dunet
/// <c>.Match(...)</c>: callers hand it the <see cref="AccessVerdict"/> from
/// <c>IAccessVerdictFacade</c> and get either <see langword="null"/> (proceed silently —
/// Allowed/Degraded/Hidden) or a <see cref="TelegramAccessRender"/> to send.
/// </summary>
public static class TelegramAccessRenderer
{
    /// <summary>
    /// Renders <paramref name="verdict"/> for <paramref name="languageTag"/>.
    /// <paramref name="sourceName"/> optionally maps a <see cref="SourceId"/> to a
    /// display label for suggestion buttons; defaults to the wire id.
    /// </summary>
    /// <returns><see langword="null"/> when the verdict requires no message.</returns>
    public static TelegramAccessRender? Render(
        AccessVerdict verdict,
        ITelegramCopyPack copy,
        LanguageTag languageTag,
        Func<SourceId, NonEmptyString>? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        ArgumentNullException.ThrowIfNull(copy);

        return verdict.Match<TelegramAccessRender?>(
            accessHidden: _ => null,
            accessAllowed: _ => null,
            accessDegraded: _ => null,
            accessRequiresUpgrade: upgrade => new TelegramAccessRender(
                Text(copy.AccessUpgradePrompt(languageTag, upgrade.RequiredPlan.ToString())),
                Keyboard(
                    TelegramCallbackCodec.Upgrade(upgrade.UpgradeActionKey),
                    Text(copy.AccessUpgradeLabel(languageTag)))),
            accessQuotaExceeded: quota => new TelegramAccessRender(
                Text(copy.AccessQuotaPrompt(languageTag, quota.Metric.ToString(), quota.Used.Value, quota.Limit.Value)),
                Keyboard(
                    TelegramCallbackCodec.Upgrade(quota.UpgradeActionKey),
                    Text(copy.AccessQuotaLabel(languageTag)))),
            accessUnavailableBySource: unavailable => RenderUnavailable(unavailable, copy, languageTag, sourceName),
            accessUnsupportedOnHost: unsupported => new TelegramAccessRender(
                Text(copy.AccessUnsupportedHost(languageTag, unsupported.Requirement.ToString())),
                Keyboard: null),
            accessForbidden: _ => new TelegramAccessRender(
                Text(copy.AccessForbidden(languageTag)),
                Keyboard: null));
    }

    private static TelegramAccessRender RenderUnavailable(
        AccessVerdict.AccessUnavailableBySource verdict,
        ITelegramCopyPack copy,
        LanguageTag languageTag,
        Func<SourceId, NonEmptyString>? sourceName)
    {
        if (verdict.SuggestedSources.Count == 0)
        {
            return new TelegramAccessRender(
                Text(copy.AccessUnavailableSource(languageTag, verdict.Reason.ToString())),
                Keyboard: null);
        }

        var rows = verdict.SuggestedSources
            .Select(source => (IReadOnlyList<(NonEmptyString Label, TelegramCallbackData CallbackData)>)[
                (sourceName?.Invoke(source) ?? Text(source.ToString()), TelegramCallbackCodec.Source(source))])
            .ToList();

        return new TelegramAccessRender(
            Text(copy.AccessUnavailableSource(languageTag, verdict.Reason.ToString())), rows);
    }

    private static NonEmptyString Text(string value) =>
        NonEmptyString.From(PlainString.From(value));

    private static IReadOnlyList<IReadOnlyList<(NonEmptyString Label, TelegramCallbackData CallbackData)>> Keyboard(
        TelegramCallbackData callback, NonEmptyString label) =>
        [[(label, callback)]];
}
