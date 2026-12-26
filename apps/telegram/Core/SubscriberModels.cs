using MostaqlK.Types.Brands;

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
/// Identity fields are branded: <see cref="TelegramChatId"/>, <see cref="LanguageTag"/>,
/// <see cref="SourceId"/> — raw primitives never cross the Core boundary.
/// </summary>
public sealed record SubscriberSnapshot(
    TelegramChatId ChatId,
    string DisplayName,
    LanguageTag LanguageTag,
    SubscriberState State,
    OnboardingStep OnboardingStep,
    IReadOnlySet<SourceId> Sources,
    IReadOnlySet<string> Categories,
    PendingInputKind PendingInput,
    long RowVersion);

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
    string? Text);

/// <summary>What the bot should do next — the state machine emits these, hosts render them.</summary>
public enum BotActionKind
{
    SendMessage,
    EditMessage,
}

/// <summary>
/// A single outbound bot action. <see cref="Keyboard"/> carries inline-button rows as
/// (label, callbackData) pairs — callback payloads are <see cref="TelegramCallbackData"/>
/// so the 64-byte wire cap is enforced at construction, never at send time.
/// </summary>
public sealed record BotAction(
    BotActionKind Kind,
    string Text,
    IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? Keyboard = null);

/// <summary>Cached project facts (telegram_cached_projects row) — the match/format input.</summary>
public sealed record CachedProject(
    SourceId SourceId,
    string SiteProjectId,
    string Title,
    string? Description,
    string? CategorySlug,
    string? BudgetText,
    string? BudgetMin,
    string? BudgetMax,
    string? CurrencyIso,
    long? ProposalCount,
    string? DurationText,
    string? OwnerRating,
    CanonicalProjectUrl Url,
    string? PublishedAtUtc,
    IReadOnlyList<string> Skills,
    /// <summary>
    /// The source's canonical-path pattern (regex source) this URL was validated against —
    /// persisted so reads re-verify with the SAME grammar, not the default one. Null means the
    /// default <c>/project/{id}-{slug}</c> shape.
    /// </summary>
    string? UrlPattern = null);

/// <summary>Delivery ledger row states (telegram_delivery_ledger.status).</summary>
public enum DeliveryStatus
{
    Pending,
    Sent,
    FailedRetryable,
    FailedPermanent,
}
