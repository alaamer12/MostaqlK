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
/// Pure snapshot of a subscriber's persisted preferences — the only state the Core ever sees.
/// Sources/categories empty means "all" per <see cref="ProjectMatchPolicy"/>.
/// </summary>
public sealed record SubscriberSnapshot(
    long ChatId,
    string DisplayName,
    string LanguageTag,
    SubscriberState State,
    OnboardingStep OnboardingStep,
    IReadOnlySet<string> Sources,
    IReadOnlySet<string> Categories,
    long RowVersion);

/// <summary>A normalized bot input: either a slash command or an inline-callback payload.</summary>
public sealed record BotInput(
    long ChatId,
    string? Command,
    string? CallbackData,
    string? Text);

/// <summary>What the bot should do next — the state machine emits these, hosts render them.</summary>
public enum BotActionKind
{
    SendMessage,
    EditMessage,
    AnswerCallback,
}

/// <summary>
/// A single outbound bot action. <see cref="Keyboard"/> carries inline-button rows as
/// (label, callbackData) pairs — the transport maps them to Telegram markup.
/// </summary>
public sealed record BotAction(
    BotActionKind Kind,
    string Text,
    IReadOnlyList<IReadOnlyList<(string Label, string CallbackData)>>? Keyboard = null,
    long? ReplyToMessageId = null);

/// <summary>Cached project facts (telegram_cached_projects row) — the match/format input.</summary>
public sealed record CachedProject(
    string SourceId,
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
    string Url,
    string? PublishedAtUtc,
    IReadOnlyList<string> Skills);

/// <summary>Delivery ledger row states (telegram_delivery_ledger.status).</summary>
public enum DeliveryStatus
{
    Pending,
    Sent,
    FailedRetryable,
    FailedPermanent,
}
