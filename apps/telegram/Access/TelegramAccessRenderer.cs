using MostaqlK.Core.Access;
using MostaqlK.Telegram.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Access;

/// <summary>One rendered access-gate message: text plus optional inline keyboard rows.</summary>
/// <param name="Text">HTML-safe message body (caller escapes dynamic parts via the copy pack).</param>
/// <param name="Keyboard">Inline keyboard rows in <c>SendMessageAsync</c> shape; null = no buttons.</param>
public sealed record TelegramAccessRender(
    string Text,
    IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? Keyboard);

/// <summary>
/// ADR-0021 verdict → Telegram message renderer. Pure and exhaustive: callers
/// hand it the <see cref="AccessVerdict"/> from <c>IAccessVerdictFacade</c> and
/// get either <see langword="null"/> (proceed silently — Allowed/Degraded) or a
/// <see cref="TelegramAccessRender"/> to send.
/// <para>
/// Paywall discipline mirrors the MAUI gate: <c>Hidden</c> stays silent
/// (zero-leak), <c>Forbidden</c>/<c>UnsupportedOnHost</c> render neutral notices
/// with no CTA, and only <c>RequiresUpgrade</c>/<c>QuotaExceeded</c> carry the
/// upgrade button wired to <see cref="BotCallbackKind.Upgrade"/> callbacks that
/// the application layer turns into <c>POST /api/v1/access/upgrade-intents</c>.
/// <c>UnavailableBySource</c> offers the suggested sources as
/// <see cref="BotCallbackKind.SourceToggle"/> buttons.
/// </para>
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
        Func<SourceId, string>? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        ArgumentNullException.ThrowIfNull(copy);

        return verdict switch
        {
            AccessVerdict.AccessHidden => null,
            AccessVerdict.AccessAllowed => null,
            AccessVerdict.AccessDegraded => null,
            AccessVerdict.AccessRequiresUpgrade upgrade => new TelegramAccessRender(
                copy.AccessUpgradePrompt(languageTag, upgrade.RequiredPlan.ToString()),
                Keyboard(TelegramCallbackCodec.Upgrade(upgrade.UpgradeActionKey),
                    copy.AccessUpgradeLabel(languageTag))),
            AccessVerdict.AccessQuotaExceeded quota => new TelegramAccessRender(
                copy.AccessQuotaPrompt(languageTag, quota.Metric.ToString(), quota.Used.Value, quota.Limit.Value),
                Keyboard(TelegramCallbackCodec.Upgrade(quota.UpgradeActionKey),
                    copy.AccessQuotaLabel(languageTag))),
            AccessVerdict.AccessUnavailableBySource unavailable => RenderUnavailable(unavailable, copy, languageTag, sourceName),
            AccessVerdict.AccessUnsupportedOnHost unsupported => new TelegramAccessRender(
                copy.AccessUnsupportedHost(languageTag, unsupported.Requirement.ToString()), null),
            AccessVerdict.AccessForbidden => new TelegramAccessRender(
                copy.AccessForbidden(languageTag), null),
            _ => throw new InvalidOperationException($"Unhandled AccessVerdict variant: {verdict.GetType().Name}"),
        };
    }

    private static TelegramAccessRender RenderUnavailable(
        AccessVerdict.AccessUnavailableBySource verdict,
        ITelegramCopyPack copy,
        LanguageTag languageTag,
        Func<SourceId, string>? sourceName)
    {
        if (verdict.SuggestedSources.Count == 0)
        {
            return new TelegramAccessRender(
                copy.AccessUnavailableSource(languageTag, verdict.Reason.ToString()), null);
        }

        var rows = verdict.SuggestedSources
            .Select(source => (IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>)[
                (sourceName?.Invoke(source) ?? source.ToString(), TelegramCallbackCodec.Source(source))])
            .ToList();

        return new TelegramAccessRender(
            copy.AccessUnavailableSource(languageTag, verdict.Reason.ToString()), rows);
    }

    private static IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>> Keyboard(
        TelegramCallbackData callback, string label) =>
        [[(label, callback)]];
}
