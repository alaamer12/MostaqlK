using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>Lifecycle state of a Telegram subscriber (mirrors telegram_subscribers.state).</summary>
public enum SubscriberState
{
    Onboarding,
    Active,
    Paused,
    Blocked,
}

/// <summary>Onboarding wizard step (mirrors telegram_subscribers.onboarding_step).</summary>
public enum OnboardingStep
{
    Sources,
    Categories,
    Confirm,
    Complete,
}

/// <summary>
/// What free-text input the bot is currently waiting for (mirrors
/// telegram_subscribers.pending_input). Orthogonal to the onboarding wizard: a pending
/// query capture can happen at any lifecycle state.
/// </summary>
public enum PendingInputKind
{
    None,
    Query,
}

/// <summary>
/// Pure snapshot of a subscriber's persisted preferences — the only state the Core ever sees.
/// Sources/categories empty means "all" per <see cref="ProjectMatchPolicy"/>.
/// All fields use <c>MostaqlK.Types</c> — raw CLR primitives never cross the Core boundary.
/// </summary>
public sealed record SubscriberSnapshot(
    TelegramChatId ChatId,
    NonEmptyString DisplayName,
    LanguageTag LanguageTag,
    SubscriberState State,
    OnboardingStep OnboardingStep,
    IReadOnlySet<SourceId> Sources,
    IReadOnlySet<NonEmptyString> Categories,
    PendingInputKind PendingInput,
    PositiveLong RowVersion);

/// <summary>
/// A normalized bot input with parsing already done at the transport boundary:
/// <see cref="Command"/> is null when the update carried no slash command,
/// <see cref="Callback"/> is null when it carried no inline-keyboard payload.
/// The state machine switches on these closed values only — never raw strings.
/// </summary>
public sealed record BotInput(
    TelegramChatId ChatId,
    TelegramBotCommand? Command,
    BotCallback? Callback,
    PlainString? Text);

/// <summary>What the bot should do next — the state machine emits these, hosts render them.</summary>
public enum BotActionKind
{
    SendMessage,
    EditMessage,
}

/// <summary>
/// One inline-keyboard button cell: either a callback-data button or an external URL button.
/// Using a typed cell lets alert cards attach an inline URL button alongside onboarding callbacks.
/// </summary>
public sealed record InlineButtonCell(
    NonEmptyString Label,
    TelegramCallbackData? CallbackData,
    ProjectUrl? Url = null)
{
    /// <summary>Creates a callback button.</summary>
    public static InlineButtonCell Callback(NonEmptyString label, TelegramCallbackData callbackData) =>
        new(label, callbackData, Url: null);

    /// <summary>Creates a URL link button.</summary>
    public static InlineButtonCell Link(NonEmptyString label, ProjectUrl url) =>
        new(label, CallbackData: null, Url: url);
}

/// <summary>
/// A single outbound bot action. <see cref="Keyboard"/> carries inline-button rows as
/// (label, callbackData) pairs — callback payloads are <see cref="TelegramCallbackData"/>
/// so the 64-byte wire cap is enforced at construction, never at send time.
/// </summary>
public sealed record BotAction(
    BotActionKind Kind,
    PlainString Text,
    IReadOnlyList<IReadOnlyList<(NonEmptyString Label, TelegramCallbackData CallbackData)>>? Keyboard = null);

/// <summary>Cached project facts (telegram_cached_projects row) — the match/format input.</summary>
public sealed record CachedProject(
    SourceId SourceId,
    SiteProjectId SiteProjectId,
    ProjectTitle Title,
    PlainString? Description,
    PlainString? CategorySlug,
    PlainString? BudgetText,
    PlainString? BudgetMin,
    PlainString? BudgetMax,
    CurrencyIso? CurrencyIso,
    ProposalCount? ProposalCount,
    PlainString? DurationText,
    PlainString? OwnerRating,
    CanonicalProjectUrl Url,
    UtcTimestamp? PublishedAtUtc,
    IReadOnlyList<SkillName> Skills,
    /// <summary>
    /// The source's canonical-path pattern (regex source) this URL was validated against —
    /// persisted so reads re-verify with the SAME grammar, not the default one. Null means the
    /// default <c>/project/{id}-{slug}</c> shape.
    /// </summary>
    CanonicalProjectUrlPattern? UrlPattern = null,
    /// <summary>Source-native currency placement (Prefix vs Suffix) preserved from Platform API.</summary>
    CurrencyPlacement CurrencyPlacement = CurrencyPlacement.Suffix,
    /// <summary>Raw proposal count text when numeric count is absent.</summary>
    PlainString? ProposalCountText = null,
    /// <summary>Polymorphic Silver budget shape (ADR-0023).</summary>
    BudgetShapeKind BudgetShape = BudgetShapeKind.Unknown,
    /// <summary>Polymorphic Silver duration shape (ADR-0023).</summary>
    DurationShapeKind DurationShape = DurationShapeKind.Unknown,
    /// <summary>Honest client identity state (ADR-0023).</summary>
    ClientIdentityState ClientIdentityState = ClientIdentityState.Unknown,
    /// <summary>Localized source display name preserved from descriptor discovery.</summary>
    PlainString? SourceDisplayName = null);

/// <summary>Delivery ledger row states (telegram_delivery_ledger.status).</summary>
public enum DeliveryStatus
{
    Pending,
    Sent,
    FailedRetryable,
    FailedPermanent,
}
