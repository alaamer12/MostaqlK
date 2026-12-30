using MostaqlK.Core.Access;
using MostaqlK.Telegram.Access;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.Localization;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Tests;

/// <summary>
/// ADR-0021 verdict → Telegram renderer contract: exhaustive over every
/// <see cref="AccessVerdict"/> variant, zero-leak on Hidden/Allowed/Degraded,
/// neutral notices (no CTA) for Forbidden/UnsupportedOnHost, upgrade buttons
/// only for RequiresUpgrade/QuotaExceeded, and source-suggestion buttons for
/// UnavailableBySource — all through the codec-owned <c>tg:*</c> wire format
/// and the bilingual copy packs.
/// </summary>
public sealed class TelegramAccessRendererTests
{
    private static readonly AccessAuditTrail Trail = AccessAuditTrail.Empty;

    private static readonly LanguageTag Arabic = LanguageTag.Arabic;
    private static readonly LanguageTag English = LanguageTag.English;

    private static ITelegramCopyPack Copy(LanguageTag tag) => BuiltInTelegramCopyPacks.Resolve(tag);

    private static AccessVerdict.AccessRequiresUpgrade RequiresUpgrade() => new(
        PlanTierId.From(PlainString.From("pro")),
        UpgradePresentationMode.LockedBadge,
        UpgradeActionKey.From(PlainString.From("upgrade_pro")),
        null,
        Trail);

    private static AccessVerdict.AccessQuotaExceeded QuotaExceeded() => new(
        QuotaMetricId.From(PlainString.From("metric.fetches")),
        NonNegativeInt.From(PlainInt.From(10)),
        NonNegativeInt.From(PlainInt.From(10)),
        UtcTimestamp.Now(),
        UpgradeActionKey.From(PlainString.From("upgrade_quota")),
        Trail);

    [Fact]
    public void SilentVerdicts_RenderNull()
    {
        var copy = Copy(Arabic);

        Assert.Null(TelegramAccessRenderer.Render(new AccessVerdict.AccessHidden(), copy, Arabic));
        Assert.Null(TelegramAccessRenderer.Render(
            new AccessVerdict.AccessAllowed(Trail), copy, Arabic));
        Assert.Null(TelegramAccessRenderer.Render(
            new AccessVerdict.AccessDegraded(
                [new AccessCaveat(
                    AccessSoulId.From(PlainString.From("cap.fc")),
                    NonEmptyString.From(PlainString.From("partial")))],
                Trail),
            copy, Arabic));
    }

    [Fact]
    public void RequiresUpgrade_RendersPrompt_WithUpgradeCallback()
    {
        var render = TelegramAccessRenderer.Render(RequiresUpgrade(), Copy(Arabic), Arabic);

        Assert.NotNull(render);
        Assert.False(string.IsNullOrWhiteSpace(render.Text.Value));
        var button = Assert.Single(render.Keyboard!);
        var (_, callback) = Assert.Single(button);
        var decoded = TelegramCallbackCodec.Parse(callback);
        Assert.Equal(BotCallbackKind.Upgrade, decoded.Kind);
        Assert.Equal("upgrade_pro", decoded.Argument.Value);
    }

    [Fact]
    public void QuotaExceeded_RendersPrompt_WithUpgradeCallback()
    {
        var render = TelegramAccessRenderer.Render(QuotaExceeded(), Copy(English), English);

        Assert.NotNull(render);
        Assert.Contains("10", render.Text.Value);
        var (_, callback) = Assert.Single(Assert.Single(render.Keyboard!));
        Assert.Equal(BotCallbackKind.Upgrade, TelegramCallbackCodec.Parse(callback).Kind);
    }

    [Fact]
    public void Forbidden_And_UnsupportedOnHost_RenderNeutral_Notices_WithoutKeyboard()
    {
        var copy = Copy(Arabic);

        var forbidden = TelegramAccessRenderer.Render(new AccessVerdict.AccessForbidden(
            PolicyCode.From(PlainString.From("rbac.deny")),
            RemediationAction.ContactAdmin, Trail), copy, Arabic);
        Assert.NotNull(forbidden);
        Assert.Null(forbidden.Keyboard);

        var unsupported = TelegramAccessRenderer.Render(new AccessVerdict.AccessUnsupportedOnHost(
            NonEmptyString.From(PlainString.From("needs cffi transport")), Trail), copy, Arabic);
        Assert.NotNull(unsupported);
        Assert.Null(unsupported.Keyboard);
    }

    [Fact]
    public void UnavailableBySource_RendersSuggestionButtons_OrPlainNotice()
    {
        var copy = Copy(English);
        var source = SourceId.Mostaql;

        var withSuggestions = TelegramAccessRenderer.Render(
            new AccessVerdict.AccessUnavailableBySource(
                NonEmptyString.From(PlainString.From("no source supports this")),
                [source], Trail),
            copy, English,
            sourceName: _ => NonEmptyString.From(PlainString.From("Mostaql")));

        Assert.NotNull(withSuggestions);
        var row = Assert.Single(withSuggestions.Keyboard!);
        var (label, callback) = Assert.Single(row);
        Assert.Equal("Mostaql", label.Value);
        var decoded = TelegramCallbackCodec.Parse(callback);
        Assert.Equal(BotCallbackKind.SourceToggle, decoded.Kind);

        var withoutSuggestions = TelegramAccessRenderer.Render(
            new AccessVerdict.AccessUnavailableBySource(
                NonEmptyString.From(PlainString.From("no source supports this")),
                [], Trail),
            copy, English);
        Assert.NotNull(withoutSuggestions);
        Assert.Null(withoutSuggestions.Keyboard);
    }

    [Fact]
    public void BilingualCopy_NeverEmpty()
    {
        foreach (var tag in new[] { Arabic, English })
        {
            var copy = Copy(tag);
            var render = TelegramAccessRenderer.Render(RequiresUpgrade(), copy, tag);
            Assert.NotNull(render);
            Assert.False(string.IsNullOrWhiteSpace(render.Text.Value));
        }
    }

    // Note: the renderer's switch is exhaustive over the closed Dunet union —
    // every AccessVerdict variant is covered by the tests above, and the
    // default arm throws on any future variant added without a renderer case.
}
