using System.Globalization;
using MostaqlK.Telegram.Localization;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Core;

/// <summary>
/// Pure onboarding + command state machine (Ring 1: zero I/O). Maps
/// (snapshot, input) → (new snapshot, actions). All user-visible strings come from
/// <see cref="ITelegramCopyPack"/> — this file contains no literals.
/// Commands arrive already parsed as <see cref="TelegramBotCommand"/> and
/// callbacks already decoded as <see cref="BotCallback"/> — the machine switches
/// on closed enums only. Wizard: <c>/start</c> → sources picker → paginated categories
/// picker → confirm (with localized summary) → active.
/// </summary>
public static class OnboardingStateMachine
{
    /// <summary>Categories rendered per inline-keyboard page (comfortably under Telegram's 100-button cap).</summary>
    public const int CategoriesPerPage = 10;

    /// <summary>Processes one input against <paramref name="subscriber"/>.</summary>
    public static (SubscriberSnapshot Next, IReadOnlyList<BotAction> Actions) Reduce(
        SubscriberSnapshot subscriber,
        BotInput input,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> availableSources,
        IReadOnlyList<NonEmptyString> availableCategories,
        IReadOnlyDictionary<SourceId, NonEmptyString>? sourceLabels = null,
        IReadOnlyDictionary<NonEmptyString, NonEmptyString>? categoryLabels = null)
    {
        // Preserve whether the subscriber entered with a pending query so CancelQuery
        // can respond cleanly instead of hitting a dead branch after clearing.
        var wasPendingQuery = subscriber.PendingInput == PendingInputKind.Query;

        // pending_input is single-shot: any command or callback consumes it. Plain text is
        // intercepted by the application service before Reduce is ever called, so reaching
        // here with pending set means the user moved on — clear and proceed normally.
        var s = wasPendingQuery && (input.Command is not null || input.Callback is not null)
            ? subscriber with { PendingInput = PendingInputKind.None }
            : subscriber;

        if (input.Command is { } command)
        {
            return ReduceCommand(s, command, copy, availableSources, sourceLabels);
        }

        if (input.Callback is { } callback)
        {
            return ReduceCallback(
                s, wasPendingQuery, callback, copy, availableSources, availableCategories,
                sourceLabels, categoryLabels);
        }

        return (s, []);
    }

    private static (SubscriberSnapshot, IReadOnlyList<BotAction>) ReduceCommand(
        SubscriberSnapshot s,
        TelegramBotCommand command,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> sources,
        IReadOnlyDictionary<SourceId, NonEmptyString>? sourceLabels)
    {
        switch (command)
        {
            case TelegramBotCommand.Start:
                return BeginOnboarding(s, copy, sources, sourceLabels, editInPlace: false);
            case TelegramBotCommand.Prefs:
                return s.State is SubscriberState.Active or SubscriberState.Paused
                    ? BeginOnboarding(s, copy, sources, sourceLabels, editInPlace: false)
                    : (s, [Message(copy.Help(s.LanguageTag))]);
            case TelegramBotCommand.Lang:
                return (s, [Message(copy.LanguagePicker(s.LanguageTag), LanguageKeyboard(copy))]);
            case TelegramBotCommand.Pause:
                return s.State == SubscriberState.Active
                    ? (s with { State = SubscriberState.Paused }, [Message(copy.Paused())])
                    : (s, [Message(copy.Help(s.LanguageTag))]);
            case TelegramBotCommand.Resume:
                return s.State == SubscriberState.Paused
                    ? (s with { State = SubscriberState.Active }, [Message(copy.Resumed())])
                    : (s, [Message(copy.Help(s.LanguageTag))]);
            case TelegramBotCommand.Stop:
                return (s with
                {
                    State = SubscriberState.Onboarding,
                    OnboardingStep = OnboardingStep.Sources,
                    Sources = new HashSet<SourceId>(),
                    Categories = new HashSet<NonEmptyString>(),
                }, [Message(copy.Stopped())]);
            case TelegramBotCommand.Filter:
                return (s with { PendingInput = PendingInputKind.Query },
                    [Message(copy.FilterPrompt(s.LanguageTag),
                        [[(Text(copy.CancelLabel(s.LanguageTag)), TelegramCallbackCodec.CancelQuery)]])]);
            case TelegramBotCommand.Help:
                return (s, [Message(copy.Help(s.LanguageTag))]);
            default:
                return (s, [Message(copy.UnknownCommand(s.LanguageTag))]);
        }
    }

    private static (SubscriberSnapshot, IReadOnlyList<BotAction>) ReduceCallback(
        SubscriberSnapshot s,
        bool wasPendingQuery,
        BotCallback callback,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> sources,
        IReadOnlyList<NonEmptyString> categories,
        IReadOnlyDictionary<SourceId, NonEmptyString>? sourceLabels,
        IReadOnlyDictionary<NonEmptyString, NonEmptyString>? categoryLabels)
    {
        switch (callback.Kind)
        {
            case BotCallbackKind.LanguageSwitch:
                var switched = TelegramLanguages.ParseSupported(callback.Argument) is { } lang
                    ? s with { LanguageTag = lang }
                    : s;
                // Resolve response copy using the NEW language pack after switch.
                var switchedCopy = BuiltInTelegramCopyPacks.Resolve(switched.LanguageTag);
                return (switched, [Edit(switchedCopy.LanguageSet(switched.LanguageTag))]);

            case BotCallbackKind.Restart:
                return BeginOnboarding(s, copy, sources, sourceLabels, editInPlace: true);

            case BotCallbackKind.Next:
                return s.OnboardingStep switch
                {
                    OnboardingStep.Sources =>
                        (s with { OnboardingStep = OnboardingStep.Categories },
                            CategoryPickerActions(s, copy, categories, categoryLabels, page: 0, editInPlace: true)),
                    OnboardingStep.Categories =>
                        (s with { OnboardingStep = OnboardingStep.Confirm },
                            [Edit(BuildConfirmSummary(s, copy, sourceLabels, categoryLabels),
                                [[(Text(copy.ConfirmStep(s.LanguageTag)), TelegramCallbackCodec.Confirm)],
                                 [(Text(copy.RestartLabel(s.LanguageTag)), TelegramCallbackCodec.Restart)]])]),
                    _ => (s, []),
                };

            case BotCallbackKind.CancelQuery:
                return wasPendingQuery
                    ? (s with { PendingInput = PendingInputKind.None }, [Edit(copy.QueryCancelled())])
                    : (s, []);

            case BotCallbackKind.Confirm:
                return s.OnboardingStep == OnboardingStep.Confirm
                    ? (s with
                    {
                        State = SubscriberState.Active,
                        OnboardingStep = OnboardingStep.Complete,
                    }, [Edit(copy.WelcomeActive(s.LanguageTag))])
                    : (s, []);

            case BotCallbackKind.SourceToggle
                when s.OnboardingStep == OnboardingStep.Sources
                    && SourceId.TryFrom(callback.Argument, out var source)
                    && sources.Contains(source):
                var updatedSources = s with { Sources = Toggle(s.Sources, source) };
                return (updatedSources, SourcePickerActions(updatedSources, copy, sources, sourceLabels, editInPlace: true));

            case BotCallbackKind.CategoryPage
                when s.OnboardingStep == OnboardingStep.Categories
                    && int.TryParse(callback.Argument.Value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var pageIndex)
                    && pageIndex >= 0:
                return (s, CategoryPickerActions(s, copy, categories, categoryLabels, pageIndex, editInPlace: true));

            case BotCallbackKind.CategoryToggle
                when s.OnboardingStep == OnboardingStep.Categories
                    && int.TryParse(callback.Argument.Value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var categoryIndex)
                    && categoryIndex >= 0 && categoryIndex < categories.Count:
                var categorySlug = categories[categoryIndex];
                var updatedCategories = s with { Categories = Toggle(s.Categories, categorySlug) };
                var page = categoryIndex / CategoriesPerPage;
                return (updatedCategories, CategoryPickerActions(updatedCategories, copy, categories, categoryLabels, page, editInPlace: true));

            default:
                return (s, []);
        }
    }

    private static (SubscriberSnapshot, IReadOnlyList<BotAction>) BeginOnboarding(
        SubscriberSnapshot s,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> sources,
        IReadOnlyDictionary<SourceId, NonEmptyString>? sourceLabels,
        bool editInPlace)
    {
        var next = s with
        {
            State = SubscriberState.Onboarding,
            OnboardingStep = OnboardingStep.Sources,
            Sources = new HashSet<SourceId>(s.Sources),
            Categories = new HashSet<NonEmptyString>(s.Categories),
        };
        return (next, SourcePickerActions(next, copy, sources, sourceLabels, editInPlace));
    }

    private static string BuildConfirmSummary(
        SubscriberSnapshot s,
        ITelegramCopyPack copy,
        IReadOnlyDictionary<SourceId, NonEmptyString>? sourceLabels,
        IReadOnlyDictionary<NonEmptyString, NonEmptyString>? categoryLabels)
    {
        var allLabel = copy.AllOption(s.LanguageTag);
        var sourcesText = s.Sources.Count == 0
            ? allLabel
            : string.Join(", ", s.Sources.Select(id =>
                sourceLabels is not null && sourceLabels.TryGetValue(id, out var label)
                    ? label.Value
                    : id.ToString()));
        var categoriesText = s.Categories.Count == 0
            ? allLabel
            : string.Join(", ", s.Categories.Select(slug =>
                categoryLabels is not null && categoryLabels.TryGetValue(slug, out var label)
                    ? label.Value
                    : slug.Value));

        return copy.ConfirmSummary(s.LanguageTag, sourcesText, categoriesText);
    }

    private static IReadOnlyList<BotAction> SourcePickerActions(
        SubscriberSnapshot s,
        ITelegramCopyPack copy,
        IReadOnlyList<SourceId> sources,
        IReadOnlyDictionary<SourceId, NonEmptyString>? sourceLabels,
        bool editInPlace)
    {
        var keyboard = sources
            .Select(src =>
            {
                var label = sourceLabels is not null && sourceLabels.TryGetValue(src, out var localized)
                    ? localized.Value
                    : src.ToString();
                return new[]
                {
                    (Label: Text((s.Sources.Contains(src) ? "✅ " : "⬜ ") + label),
                        CallbackData: TelegramCallbackCodec.Source(src)),
                };
            })
            .ToList();
        keyboard.Add([(Text(copy.NextStep(s.LanguageTag)), TelegramCallbackCodec.Next)]);
        return [Picker(copy.SourcePickerPrompt(s.LanguageTag, sources.Count), keyboard, editInPlace)];
    }

    private static IReadOnlyList<BotAction> CategoryPickerActions(
        SubscriberSnapshot s,
        ITelegramCopyPack copy,
        IReadOnlyList<NonEmptyString> categories,
        IReadOnlyDictionary<NonEmptyString, NonEmptyString>? categoryLabels,
        int page,
        bool editInPlace)
    {
        var totalPages = Math.Max(1, (categories.Count + CategoriesPerPage - 1) / CategoriesPerPage);
        var currentPage = Math.Clamp(page, 0, totalPages - 1);
        var start = currentPage * CategoriesPerPage;
        var count = Math.Min(CategoriesPerPage, Math.Max(0, categories.Count - start));

        var keyboard = new List<(NonEmptyString Label, TelegramCallbackData CallbackData)[]>();
        for (var i = 0; i < count; i++)
        {
            var index = start + i;
            var cat = categories[index];
            var display = categoryLabels is not null && categoryLabels.TryGetValue(cat, out var localized)
                ? localized.Value
                : cat.Value;
            keyboard.Add([
                (Label: Text((s.Categories.Contains(cat) ? "✅ " : "⬜ ") + display),
                    CallbackData: TelegramCallbackCodec.Category(NonNegativeInt.From(PlainInt.From(index)))),
            ]);
        }

        if (totalPages > 1)
        {
            var navRow = new List<(NonEmptyString Label, TelegramCallbackData CallbackData)>();
            if (currentPage > 0)
            {
                navRow.Add((Text(copy.PrevPage(s.LanguageTag)),
                    TelegramCallbackCodec.CategoryPage(NonNegativeInt.From(PlainInt.From(currentPage - 1)))));
            }

            if (currentPage + 1 < totalPages)
            {
                navRow.Add((Text(copy.NextPage(s.LanguageTag)),
                    TelegramCallbackCodec.CategoryPage(NonNegativeInt.From(PlainInt.From(currentPage + 1)))));
            }

            if (navRow.Count > 0)
            {
                keyboard.Add(navRow.ToArray());
            }
        }

        keyboard.Add([(Text(copy.NextStep(s.LanguageTag)), TelegramCallbackCodec.Next)]);
        return [Picker(copy.CategoryPickerPrompt(s.LanguageTag, categories.Count), keyboard, editInPlace)];
    }

    private static IReadOnlyList<IReadOnlyList<(NonEmptyString, TelegramCallbackData)>> LanguageKeyboard(
        ITelegramCopyPack copy) =>
    [
        [(Text(copy.LanguageName(LanguageTag.Arabic)), TelegramCallbackCodec.Language(LanguageTag.Arabic))],
        [(Text(copy.LanguageName(LanguageTag.English)), TelegramCallbackCodec.Language(LanguageTag.English))],
    ];

    private static HashSet<T> Toggle<T>(IReadOnlySet<T> set, T value)
    {
        var next = new HashSet<T>(set);
        if (!next.Add(value))
        {
            next.Remove(value);
        }

        return next;
    }

    private static NonEmptyString Text(string value) =>
        NonEmptyString.From(PlainString.From(string.IsNullOrWhiteSpace(value) ? "-" : value));

    private static BotAction Message(string text, IReadOnlyList<IReadOnlyList<(NonEmptyString, TelegramCallbackData)>>? keyboard = null) =>
        new(BotActionKind.SendMessage, PlainString.From(text), keyboard);

    private static BotAction Edit(string text, IReadOnlyList<IReadOnlyList<(NonEmptyString, TelegramCallbackData)>>? keyboard = null) =>
        new(BotActionKind.EditMessage, PlainString.From(text), keyboard);

    private static BotAction Picker(
        string text,
        IReadOnlyList<IReadOnlyList<(NonEmptyString, TelegramCallbackData)>> keyboard,
        bool editInPlace) =>
        editInPlace
            ? new BotAction(BotActionKind.EditMessage, PlainString.From(text), keyboard)
            : new BotAction(BotActionKind.SendMessage, PlainString.From(text), keyboard);
}
