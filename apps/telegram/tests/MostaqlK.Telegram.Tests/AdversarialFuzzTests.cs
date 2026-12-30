using System.Text;
using CsCheck;
using MostaqlK.Core;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Runtime.Features.Flags;
using MostaqlK.Telegram.Application;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.FeatureFlags;
using MostaqlK.Telegram.Infrastructure.Persistence;
using MostaqlK.Telegram.Infrastructure.PlatformApi;
using MostaqlK.Telegram.Localization;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

// S2699: the assertion IS the boolean property evaluated by CsCheck's
// Gen.Sample / Check.SampleAsync — they throw on failure; xUnit sees no Assert by design.
#pragma warning disable S2699

namespace MostaqlK.Telegram.Tests;

/// <summary>
/// Adversarial property/fuzz suite (CsCheck): hostile Unicode (RTL, BiDi controls,
/// zero-width, combining marks, lone surrogates, CJK, emoji), HTML/SQL/format-string
/// metacharacters, oversized payloads, malformed JSON, and random update sequences —
/// driven through the formatter, excerpt extractor, escaper, codecs, state machine,
/// scheduler policy, command service, feed sync, HTTP client, and the real SQLite stores.
/// Every property asserts the bot's contract: never throw, bounded output, valid HTML,
/// deterministic termination, and lossless round-trips.
/// </summary>
public sealed class AdversarialFuzzTests : IAsyncLifetime
{
    private readonly string _dataRoot = Path.Combine(
        Path.GetTempPath(), "mostaqlk-tg-fuzz", Guid.NewGuid().ToString("N"));

    private SqliteConnectionFactory _factory = null!;

    public ValueTask InitializeAsync()
    {
        _factory = TelegramDatabase.CreateFactory(_dataRoot);
        return ValueTask.CompletedTask;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Ignored)]
    public ValueTask DisposeAsync()
    {
        try
        {
            if (Directory.Exists(_dataRoot))
            {
                Directory.Delete(_dataRoot, recursive: true);
            }
        }
        catch (IOException)
        {
        }

        return ValueTask.CompletedTask;
    }

    // ======================== generators ========================

    /// <summary>
    /// Hostile character pool: C0 controls (minus NUL), ASCII metacharacters (HTML, SQL,
    /// format strings, quoting), Latin-1, combining marks, Arabic + Arabic-Indic digits,
    /// zero-width/BiDi controls, embeddings/overrides/isolates, currency symbols, CJK,
    /// fullwidth forms, variation selectors, and lone UTF-16 surrogates — everything a
    /// hostile or corrupt upstream could realistically emit.
    /// </summary>
    private static readonly Gen<char> HostileChar = Gen.OneOf(
        Gen.Select(Gen.Int[0x0001, 0x001F], i => (char)i),      // C0 controls
        Gen.Select(Gen.Int[0x0020, 0x007E], i => (char)i),      // ASCII printable
        Gen.Select(Gen.Int[0x00A0, 0x00FF], i => (char)i),      // Latin-1 supplement
        Gen.Select(Gen.Int[0x0300, 0x036F], i => (char)i),      // combining diacritics
        Gen.Select(Gen.Int[0x0600, 0x06FF], i => (char)i),      // Arabic
        Gen.Select(Gen.Int[0x0750, 0x077F], i => (char)i),      // Arabic supplement
        Gen.Select(Gen.Int[0x200B, 0x200F], i => (char)i),      // ZWSP/ZWNJ/ZWJ/LRM/RLM
        Gen.Select(Gen.Int[0x2010, 0x202E], i => (char)i),      // punctuation + bidi embeddings
        Gen.Select(Gen.Int[0x2060, 0x2069], i => (char)i),      // word joiner + isolates
        Gen.Select(Gen.Int[0x20AC, 0x20BF], i => (char)i),      // currency symbols
        Gen.Select(Gen.Int[0x4E00, 0x9FFF], i => (char)i),      // CJK ideographs
        Gen.Select(Gen.Int[0xFF01, 0xFF5E], i => (char)i),      // fullwidth forms
        Gen.Select(Gen.Int[0xFE00, 0xFE0F], i => (char)i),      // variation selectors
        Gen.Select(Gen.Int[0xD800, 0xDFFF], i => (char)i));     // lone surrogates

    private static readonly Gen<string> HostileText = Gen.String[HostileChar, 0, 200];

    private static readonly Gen<string> LongHostileText = Gen.String[HostileChar, 800, 6000];

    private static readonly Gen<string> AnyText = Gen.Frequency(
        (80, (IGen<string>)HostileText), (20, (IGen<string>)LongHostileText));

    private static readonly Gen<string?> MaybeHostileText = Gen.Null(AnyText, 0.35);

    private static readonly SourceId NafezlyId = SourceId.From(PlainString.From("nafezly"));

    private static readonly Gen<SourceId> AnySource = Gen.OneOf(SourceId.Mostaql, NafezlyId);

    private static readonly Gen<CanonicalProjectUrl> ProjectUrl = Gen.SelectMany(
        Gen.Int[1, 99_999_999],
        Gen.Null(HostileText, 0.4),
        (id, query) =>
        {
            var candidate = $"https://mostaql.com/project/{id}-fuzz-slug"
                + (query is null ? string.Empty : $"?q={query}");
            return CanonicalProjectUrl.TryFrom(PlainString.From(candidate), out var url)
                ? Gen.Const(url)
                : Gen.Const(CanonicalProjectUrl.From(
                    PlainString.From($"https://mostaql.com/project/{id}-fuzz-slug")));
        });

    private static PlainString Ps(string value) => PlainString.From(value);
    private static PlainString? PsNull(string? value) => value is null ? null : PlainString.From(value);
    private static NonEmptyString Ne(string value) => NonEmptyString.From(PlainString.From(value));

    private static readonly Gen<CachedProject> HostileProject = Gen.Select(
        AnySource,
        Gen.Int[1, 999_999_999],
        AnyText,
        MaybeHostileText,
        MaybeHostileText,
        MaybeHostileText,
        MaybeHostileText,
        MaybeHostileText,
        Gen.Nullable(Gen.Int[0, 1_000_000]),
        MaybeHostileText,
        MaybeHostileText,
        ProjectUrl,
        HostileText.List,
        (source, pid, title, desc, cat, budgetText, budgetMin, budgetMax,
         proposals, duration, owner, url, skills) =>
            new CachedProject(
                source,
                SiteProjectId.From(PlainLong.From(pid)),
                ProjectTitle.From(Ps(string.IsNullOrWhiteSpace(title) ? "x" : title)),
                PsNull(desc),
                PsNull(cat),
                PsNull(budgetText),
                PsNull(budgetMin),
                PsNull(budgetMax),
                CurrencyIso.Usd,
                proposals is { } p ? ProposalCount.From(PlainInt.From(p)) : null,
                PsNull(duration),
                PsNull(owner),
                url,
                PublishedAtUtc: null,
                skills.Take(40).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => SkillName.From(Ps(s))).ToArray()));

    private static readonly Gen<LanguageTag> AnyLanguage =
        Gen.OneOf(LanguageTag.Arabic, LanguageTag.English);

    private static readonly Gen<SubscriberState> AnyState = Gen.Enum<SubscriberState>();
    private static readonly Gen<OnboardingStep> AnyStep = Gen.Enum<OnboardingStep>();
    private static readonly Gen<PendingInputKind> AnyPending = Gen.Enum<PendingInputKind>();

    // ======================== formatter / display ========================

    private static bool HasNoUnpairedSurrogates(string value)
    {
        var i = 0;
        while (i < value.Length)
        {
            if (char.IsHighSurrogate(value[i]))
            {
                if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                {
                    return false;
                }

                i += 2;
            }
            else if (char.IsLowSurrogate(value[i]))
            {
                return false;
            }
            else
            {
                i++;
            }
        }

        return true;
    }

    /// <summary>Local replica of the formatter's tag-balance contract.</summary>
    private static bool IsBalancedTelegramHtml(string html)
    {
        var depth = 0;
        var i = 0;
        while (i < html.Length)
        {
            var next = html.IndexOf('<', i);
            if (next < 0)
            {
                break;
            }

            var rest = html.AsSpan(next);
            if (rest.StartsWith("</b>") || rest.StartsWith("</a>"))
            {
                if (--depth < 0)
                {
                    return false;
                }

                i = next + 4;
            }
            else if (rest.StartsWith("<b>") || rest.StartsWith("<a "))
            {
                depth++;
                var end = html.IndexOf('>', next);
                i = end < 0 ? html.Length : end + 1;
            }
            else
            {
                i = next + 1;
            }
        }

        return depth == 0;
    }

    [Fact]
    public void Formatter_HostileProjects_AlwaysEmitValidTelegramHtml()
    {
        HostileProject.Sample(project =>
        {
            var copy = BuiltInTelegramCopyPacks.Resolve(LanguageTag.English);
            var support = Enum.GetValues<TelegramProjectField>()
                .ToDictionary(f => f, _ => FieldSupport.Full);

            var html = TelegramMessageFormatter.Format(
                project, TelegramMessageProfile.StandardCard, copy, LanguageTag.English, support).Value;

            return html.Length <= TelegramMessageFormatter.MaxUtf16Units
                && HasNoUnpairedSurrogates(html)
                && IsBalancedTelegramHtml(html);
        });
    }

    [Fact]
    public void Formatter_AllProfiles_AndLanguages_StayValid()
    {
        HostileProject.Sample(project =>
        {
            foreach (var profile in Enum.GetValues<TelegramMessageProfile>())
            {
                foreach (var language in new[] { LanguageTag.Arabic, LanguageTag.English })
                {
                    var copy = BuiltInTelegramCopyPacks.Resolve(language);
                    var html = TelegramMessageFormatter.Format(project, profile, copy, language).Value;
                    if (html.Length > TelegramMessageFormatter.MaxUtf16Units
                        || !HasNoUnpairedSurrogates(html)
                        || !IsBalancedTelegramHtml(html))
                    {
                        return false;
                    }
                }
            }

            return true;
        });
    }

    // ======================== excerpt extractor ========================

    [Fact]
    public void ExcerptExtractor_AnyInput_StaysInBudget_AndWellFormed()
    {
        Gen.Select(AnyText, Gen.Int[1, 5], Gen.Int[10, 500],
            (description, sentences, maxChars) => (description, sentences, maxChars))
            .Sample(case_ =>
            {
                var result = SentenceExcerptExtractor.Extract(
                    PsNull(case_.description),
                    PositiveInt.From(PlainInt.From(case_.sentences)),
                    PositiveInt.From(PlainInt.From(case_.maxChars))).Value;

                var trimmed = (case_.description ?? string.Empty).Trim();
                if (trimmed.Length == 0)
                {
                    return result.Length == 0;
                }

                // Non-empty input must yield a non-empty excerpt within budget
                // (content + ellipsis marker only) and never a lone surrogate.
                return result.Length > 0
                    && result.Length <= case_.maxChars + 2
                    && HasNoUnpairedSurrogates(result);
            });
    }

    // ======================== escaper ========================

    [Fact]
    public void HtmlEscaper_EscapesAllMarkupMetacharacters()
    {
        AnyText.Sample(text =>
        {
            var escaped = TelegramHtmlEscaper.Escape(Ps(text)).Value;
            if (escaped.Contains('<') || escaped.Contains('>'))
            {
                return false;
            }

            // Every '&' must open a known entity, never raw text.
            for (var i = 0; i < escaped.Length; i++)
            {
                if (escaped[i] == '&'
                    && !escaped.AsSpan(i).StartsWith("&amp;")
                    && !escaped.AsSpan(i).StartsWith("&lt;")
                    && !escaped.AsSpan(i).StartsWith("&gt;"))
                {
                    return false;
                }
            }

            var isolated = TelegramHtmlEscaper.Isolate(Ps(text)).Value;
            return isolated.Length >= 2
                && isolated[0] == TelegramHtmlEscaper.Fsi
                && isolated[^1] == TelegramHtmlEscaper.Pdi;
        });
    }

    // ======================== codecs / commands ========================

    [Fact]
    public void CallbackCodec_Parse_IsTotal_AndRejectsForeignWires()
    {
        AnyText.Sample(wire =>
        {
            if (!TelegramCallbackData.TryFrom(PlainString.From(wire), out var data))
            {
                return true; // oversized/empty — rejected at the brand boundary (TG-001)
            }

            var parsed = TelegramCallbackCodec.Parse(data);
            if (parsed.Argument.Value is null || !Enum.IsDefined(parsed.Kind))
            {
                return false;
            }

            // Anything not carrying the tg: prefix can never be a bot intent.
            if (!wire.TrimStart().StartsWith("tg:", StringComparison.Ordinal)
                && parsed.Kind != BotCallbackKind.Unknown)
            {
                return false;
            }

            return true;
        });
    }

    [Fact]
    public void CallbackCodec_ValidWires_ParseToTheirIntents()
    {
        var cases = new (TelegramCallbackData Data, BotCallbackKind Kind)[]
        {
            (TelegramCallbackCodec.Next, BotCallbackKind.Next),
            (TelegramCallbackCodec.Confirm, BotCallbackKind.Confirm),
            (TelegramCallbackCodec.Restart, BotCallbackKind.Restart),
            (TelegramCallbackCodec.CancelQuery, BotCallbackKind.CancelQuery),
            (TelegramCallbackCodec.Language(LanguageTag.Arabic), BotCallbackKind.LanguageSwitch),
            (TelegramCallbackCodec.Language(LanguageTag.English), BotCallbackKind.LanguageSwitch),
            (TelegramCallbackCodec.Source(SourceId.Mostaql), BotCallbackKind.SourceToggle),
            (TelegramCallbackCodec.Source(NafezlyId), BotCallbackKind.SourceToggle),
            (TelegramCallbackCodec.Category(NonNegativeInt.From(PlainInt.From(0))), BotCallbackKind.CategoryToggle),
            (TelegramCallbackCodec.Category(NonNegativeInt.From(PlainInt.From(9999))), BotCallbackKind.CategoryToggle),
        };

        foreach (var (data, kind) in cases)
        {
            var parsed = TelegramCallbackCodec.Parse(data);
            Assert.Equal(kind, parsed.Kind);
            Assert.NotNull(parsed.Argument.Value);
        }
    }

    [Fact]
    public void BotCommands_Parse_IsTotal()
    {
        AnyText.Sample(token => Enum.IsDefined(TelegramBotCommands.Parse(Ps(token))));
    }

    // ======================== state machine ========================

    private static readonly Gen<BotCallback> AnyCallback = Gen.Select(
        Gen.Enum<BotCallbackKind>(), Gen.Null(AnyText, 0.3),
        (kind, arg) => new BotCallback(kind, Ps(arg ?? string.Empty)));

    private static readonly Gen<BotInput> AnyBotInput = Gen.Select(
        Gen.Nullable(Gen.Enum<TelegramBotCommand>(), 0.4),
        Gen.Nullable(AnyCallback, 0.4),
        MaybeHostileText,
        (command, callback, text) => new BotInput(
            TelegramChatId.From(PlainLong.From(7)), command, callback, PsNull(text)));

    private static readonly Gen<IReadOnlyList<SourceId>> AnySources =
        Gen.Select(Gen.Int[0, 3], n =>
        {
            var all = new[] { SourceId.Mostaql, NafezlyId };
            return (IReadOnlyList<SourceId>)all.Take(n).ToArray();
        });

    private static readonly Gen<IReadOnlyList<NonEmptyString>> AnyCategories =
        Gen.Select(HostileText.List, list => (IReadOnlyList<NonEmptyString>)list
            .Take(6)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(Ne)
            .ToArray());

    private static readonly Gen<SubscriberSnapshot> AnySnapshot = Gen.Select(
        AnyLanguage, AnyState, AnyStep, AnyPending,
        (language, state, step, pending) => new SubscriberSnapshot(
            TelegramChatId.From(PlainLong.From(7)),
            Ne("user"),
            language,
            state,
            step,
            new HashSet<SourceId>(),
            new HashSet<NonEmptyString>(),
            pending,
            PositiveLong.From(PlainLong.From(1))));

    [Fact]
    public void StateMachine_Reduce_AnyInput_NeverThrows_AndPreservesInvariants()
    {
        Gen.Select(AnySnapshot, AnyBotInput, AnySources, AnyCategories,
            (snapshot, input, sources, categories) => (snapshot, input, sources, categories))
            .Sample(case_ =>
            {
                var copy = BuiltInTelegramCopyPacks.Resolve(case_.snapshot.LanguageTag);
                var (next, actions) = OnboardingStateMachine.Reduce(
                    case_.snapshot, case_.input, copy, case_.sources, case_.categories);

                // pending_input semantics: plain text never reaches this decision in
                // production (the service consumes it first), so Reduce must leave it
                // untouched; commands/callbacks clear it up front (a /filter may
                // legitimately re-arm Query afterwards).
                var pendingOk =
                    case_.input.Command is null && case_.input.Callback is null
                        ? next.PendingInput == case_.snapshot.PendingInput
                        : next.PendingInput is PendingInputKind.None or PendingInputKind.Query;

                // Enum-typed outputs only — never an undefined state.
                return pendingOk
                    && Enum.IsDefined(next.State)
                    && Enum.IsDefined(next.OnboardingStep)
                    && Enum.IsDefined(next.PendingInput)
                    && actions.Count <= 4;
            });
    }

    [Fact]
    public void StateMachine_CategoryToggle_OutOfRangeOrHostileArg_OnlyTogglesWhenValid()
    {
        var categories = new[] { Ne("design"), Ne("dev") };
        Gen.Select(AnySnapshot, AnyText,
            (snapshot, arg) => (snapshot, arg))
            .Sample(case_ =>
            {
                var snapshot = case_.snapshot with
                {
                    OnboardingStep = OnboardingStep.Categories,
                    Categories = new HashSet<NonEmptyString>(),
                };
                var input = new BotInput(
                    snapshot.ChatId, null,
                    new BotCallback(BotCallbackKind.CategoryToggle, Ps(case_.arg ?? string.Empty)),
                    null);
                var copy = BuiltInTelegramCopyPacks.Resolve(snapshot.LanguageTag);
                var (next, _) = OnboardingStateMachine.Reduce(
                    snapshot, input, copy, [SourceId.Mostaql], categories);

                var valid = int.TryParse(case_.arg, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var index)
                    && index >= 0 && index < categories.Length;
                var expected = valid
                    ? new HashSet<NonEmptyString> { categories[index] }
                    : new HashSet<NonEmptyString>();
                return next.Categories.SetEquals(expected);
            });
    }

    [Fact]
    public void StateMachine_Confirm_OnlyActivatesFromConfirmStep()
    {
        Gen.Enum<OnboardingStep>().Sample(step =>
        {
            var snapshot = new SubscriberSnapshot(
                TelegramChatId.From(PlainLong.From(7)), Ne("user"), LanguageTag.English,
                SubscriberState.Onboarding, step,
                new HashSet<SourceId>(), new HashSet<NonEmptyString>(),
                PendingInputKind.None, PositiveLong.From(PlainLong.From(1)));
            var copy = BuiltInTelegramCopyPacks.Resolve(LanguageTag.English);
            var (next, _) = OnboardingStateMachine.Reduce(
                snapshot,
                new BotInput(snapshot.ChatId, null,
                    new BotCallback(BotCallbackKind.Confirm, PlainString.Empty), null),
                copy, [SourceId.Mostaql], [Ne("design")]);
            return step == OnboardingStep.Confirm
                ? next.State == SubscriberState.Active
                : next.State != SubscriberState.Active;
        });
    }

    // ======================== scheduler policy ========================

    [Fact]
    public void NextRetryAt_AnyAttemptAndHint_StaysBoundedAndFuture()
    {
        Gen.Select(Gen.Int[0, 1000],
            Gen.Nullable(Gen.Int[1, int.MaxValue], 0.3),
            Gen.Select(Gen.DateTime[DateTime.MinValue, DateTime.MaxValue],
                dt => new DateTimeOffset(dt, TimeSpan.Zero)),
            (attempt, hint, now) => (attempt, hint, now))
            .Sample(case_ =>
            {
                var retryAt = DeliverySchedulerPolicy.NextRetryAt(
                    UtcInstant.From(case_.now),
                    NonNegativeInt.From(PlainInt.From(case_.attempt)),
                    case_.hint is { } h ? PositiveInt.From(PlainInt.From(h)) : null);
                var ceiling = case_.now.AddSeconds(
                    DeliverySchedulerPolicy.MaxHonoredRetryAfterSeconds * 1.3);
                return retryAt.Value >= case_.now && retryAt.Value <= ceiling;
            });
    }

    // ======================== command service (integration fuzz) ========================

    private static readonly Gen<string?> CommandToken = Gen.OneOf(
        Gen.Const<string?>("/start"),
        Gen.Const<string?>("/start@fuzzbot"),
        Gen.Const<string?>("/START"),
        Gen.Const<string?>("/prefs"),
        Gen.Const<string?>("/filter"),
        Gen.Const<string?>("/help"),
        Gen.Const<string?>("/pause"),
        Gen.Const<string?>("/resume"),
        Gen.Const<string?>("/stop"),
        Gen.Const<string?>("/lang"),
        Gen.Const<string?>("/bogus"),
        Gen.Const<string?>("///"),
        Gen.Const<string?>("/"),
        Gen.Const<string?>(""),
        MaybeHostileText);

    private static readonly Gen<string?> CallbackWireGen = Gen.OneOf(
        Gen.Const<string?>("tg:next"),
        Gen.Const<string?>("tg:ok"),
        Gen.Const<string?>("tg:restart"),
        Gen.Const<string?>("tg:cancelq"),
        Gen.Const<string?>("tg:lang:ar"),
        Gen.Const<string?>("tg:lang:en"),
        Gen.Const<string?>("tg:src:mostaql"),
        Gen.Const<string?>("tg:src:nafezly"),
        Gen.Const<string?>("tg:cat:0"),
        Gen.Const<string?>("tg:cat:-1"),
        Gen.Const<string?>("tg:cat:999999"),
        Gen.Const<string?>("tg:src:" + new string('x', 80)),
        Gen.Const<string?>(new string('z', 100)),
        MaybeHostileText);

    private sealed record UpdateCase(
        long? ChatIdRaw, string? DisplayName, string? Command,
        string? CallbackWire, string? ChatText, int? MessageIdRaw, string? CallbackQueryId);

    private static readonly Gen<UpdateCase> AnyUpdate = Gen.Select(
        Gen.Nullable(Gen.Long[-9_000_000_000_000, 9_000_000_000_000], 0.1),
        MaybeHostileText,
        CommandToken,
        CallbackWireGen,
        MaybeHostileText,
        Gen.Nullable(Gen.Int[0, 2_000_000_000], 0.2),
        MaybeHostileText,
        (chat, name, cmd, cb, text, mid, cbq) => new UpdateCase(chat, name, cmd, cb, text, mid, cbq));

    private static TelegramUpdate BuildUpdate(UpdateCase c)
    {
        var chatId = c.ChatIdRaw is { } raw && TelegramChatId.TryFrom(PlainLong.From(raw), out var cid)
            ? cid : (TelegramChatId?)null;
        var callback = c.CallbackWire is { } wire
            && TelegramCallbackData.TryFrom(PlainString.From(wire), out var cd) ? cd : (TelegramCallbackData?)null;
        var messageId = c.MessageIdRaw is { } mid
            && TelegramMessageId.TryFrom(PlainInt.From(mid), out var midBrand) ? midBrand : (TelegramMessageId?)null;
        return new TelegramUpdate(1, chatId, c.DisplayName, c.Command, callback, c.ChatText, c.CallbackQueryId, messageId);
    }

    private static readonly IReadOnlyDictionary<FeatureFlagKey, PlainBool> SavedQueriesOn =
        new Dictionary<FeatureFlagKey, PlainBool> { [TelegramFlags.RelTelegramSavedQueries] = PlainBool.True };

    private BotCommandService NewCommandService(FakeTransport transport, FuzzPlatformApi api,
        bool savedQueries = false) =>
        new(new SqliteSubscriberRepository(_factory),
            new SqliteSubscriberQueryRepository(_factory, new SqliteSubscriberRepository(_factory)),
            api, transport,
            new TelegramFeatureFacade(new RuntimeFeatureFlagEvaluator(FeatureSurface.TelegramBot, TelegramFlags.Catalog,
                runtimeOverrides: savedQueries ? SavedQueriesOn : null)));

    [Fact]
    [ErrorOutcome(ErrorOutcome.Handled, Label = "fuzz-cancellation-returns-false")]
    public async Task CommandService_AnyUpdate_NeverThrows_AndStaysResponsive()
    {
        var transport = new FakeTransport();
        var api = new FuzzPlatformApi();
        var commands = NewCommandService(transport, api, savedQueries: true);

        // CsCheck samples predicates on a thread pool — serialize: the fixtures
        // (transport.Sent, the subscriber row, the saved-query table) are shared.
        var gate = new SemaphoreSlim(1, 1);
        await Check.SampleAsync(AnyUpdate, async updateCase =>
        {
            await gate.WaitAsync();
            try
            {
                transport.Sent.Clear();
                var update = BuildUpdate(updateCase);
                try
                {
                    await commands.HandleUpdateAsync(update, CancellationToken.None);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }

                // One update must never fan out into a message storm.
                return transport.Sent.Count <= 30;
            }
            finally
            {
                gate.Release();
            }
        });
    }

    [Fact]
    public async Task CommandService_QueryFlow_HostileText_ConsumesPending_AndRespondsOnce()
    {
        var transport = new FakeTransport();
        var api = new FuzzPlatformApi();
        var commands = NewCommandService(transport, api, savedQueries: true);
        var chatId = TelegramChatId.From(PlainLong.From(424242));
        var subscribers = new SqliteSubscriberRepository(_factory);

        // Arm pending_input via /filter.
        await commands.HandleUpdateAsync(
            new TelegramUpdate(1, chatId, "U", "/filter", null, "/filter", null,
                TelegramMessageId.From(PlainInt.From(1))),
            CancellationToken.None);

        var gate = new SemaphoreSlim(1, 1);
        await Check.SampleAsync(AnyText, async text =>
        {
            await gate.WaitAsync();
            try
            {
                // pending_input is single-shot: re-arm it before every sample or only the
                // first non-blank text would be captured and the rest correctly ignored.
                var armed = await subscribers.GetAsync(chatId, CancellationToken.None);
                if (armed is not null)
                {
                    await subscribers.SaveAsync(
                        armed with { PendingInput = PendingInputKind.Query }, CancellationToken.None);
                }

                transport.Sent.Clear();
                var update = new TelegramUpdate(2, chatId, "U", null, null, text, null,
                    TelegramMessageId.From(PlainInt.From(2)));
                await commands.HandleUpdateAsync(update, CancellationToken.None);

                var snapshot = await subscribers.GetAsync(chatId, CancellationToken.None);
                if (string.IsNullOrWhiteSpace(text))
                {
                    // Whitespace does not capture: pending stays armed, nothing sent.
                    return transport.Sent.Count == 0
                        && snapshot is not null
                        && snapshot.PendingInput == PendingInputKind.Query;
                }

                // Exactly one outcome message per captured query; pending consumed.
                return transport.Sent.Count == 1
                    && snapshot is not null
                    && snapshot.PendingInput == PendingInputKind.None;
            }
            finally
            {
                gate.Release();
            }
        });
    }

    // ======================== feed sync ========================

    private sealed class SeqPlatformApi : IPlatformApiClient
    {
        public readonly List<ProjectPage> Pages = [];
        public int Calls;

        public Task<PlatformApiResult<ProjectPage>> FetchProjectsPageAsync(
            string? pageToken, string? filter, CancellationToken cancellationToken)
        {
            Calls++;
            var page = Pages.Count == 0
                ? new ProjectPage([], string.Empty)
                : Pages[Math.Min(Calls - 1, Pages.Count - 1)];
            return Task.FromResult(new PlatformApiResult<ProjectPage>(true, page, null));
        }

        public Task<PlatformApiResult<ProjectPage>> FetchQueryProjectsPageAsync(
            string queryId, string? pageToken, CancellationToken cancellationToken) =>
            FetchProjectsPageAsync(pageToken, null, cancellationToken);

        public Task<PlatformApiResult<SourceList>> FetchSourcesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformApiResult<SourceList>(
                true, new SourceList([]), null));

        public Task<PlatformApiResult<CategoryList>> FetchCategoriesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformApiResult<CategoryList>(
                true, new CategoryList([]), null));

        public Task<PlatformApiResult<SavedQueryRegistration>> RegisterQueryAsync(
            string text, string? sourceId, string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformApiResult<SavedQueryRegistration>(
                true, new SavedQueryRegistration("q", "mostaql", text, "active", 0, 1, true, false), null));

        public Task<PlatformApiResult<int>> AdjustQuerySubscribersAsync(
            string queryId, int delta, CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformApiResult<int>(true, 1, null));
    }

    [Fact]
    public async Task FeedSync_RepeatingOrHostileTokens_TerminatesWithinPageBudget()
    {
        var stores = new SqliteBotStores(_factory);
        var api = new SeqPlatformApi();
        var options = new TelegramOptions { MaxFeedPagesPerCycle = 3 };
        var flags = new RuntimeFeatureFlagEvaluator(FeatureSurface.TelegramBot, TelegramFlags.Catalog);
        var subscribers = new SqliteSubscriberRepository(_factory);
        var queries = new SqliteSubscriberQueryRepository(_factory, subscribers);
        var sync = new FeedSyncService(api, stores, stores, stores, queries, new TelegramFeatureFacade(flags), options);

        // A pathological token stream: same token forever (loop guard), then a fresh
        // token, then hostile garbage — must still terminate inside the page budget.
        api.Pages.Add(new ProjectPage([MakeHostileProject(1)], "tok-a"));
        api.Pages.Add(new ProjectPage([MakeHostileProject(2)], "tok-a")); // repeat → break
        api.Pages.Add(new ProjectPage([MakeHostileProject(3)], "<script>"));
        api.Pages.Add(new ProjectPage([MakeHostileProject(4)], string.Empty));

        var seen = await sync.SyncOnceAsync(CancellationToken.None);

        // Global feed consumed ≤ MaxFeedPagesPerCycle pages; no throw, sane count.
        Assert.True(api.Calls <= options.MaxFeedPagesPerCycle);
        Assert.True(seen.Value >= 0);
    }

    // ======================== platform API client (hostile JSON) ========================

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private static readonly Gen<string> HostileJson = Gen.Frequency(
        (40, (IGen<string>)Gen.String[Gen.OneOf(
            Gen.Select(Gen.Int[0x20, 0x7E], i => (char)i),
            Gen.Select(Gen.Int[0x0400, 0x04FF], i => (char)i)), 0, 1500]),
        (30, (IGen<string>)Gen.Const("{\"results\":\"not-an-array\"}")),
        (15, (IGen<string>)Gen.Const("{\"results\":[{\"title\":123,\"url\":{},\"skills\":\"nope\"}]}")),
        (15, (IGen<string>)Gen.Const("[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[")),
        (10, (IGen<string>)Gen.Select(Gen.Int[50, 500], depth =>
            new string('[', depth) + new string(']', depth))));

    private static PlatformApiHttpClient JsonClient(string body) =>
        new(new HttpClient(new StubHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        }))
        { BaseAddress = new Uri("http://api.fuzz") },
            new TelegramOptions { ApiKey = "mk_fuzz" });

    [Fact]
    public async Task PlatformApiClient_MalformedJson_ReturnsTypedResult_NeverThrows()
    {
        await Check.SampleAsync(HostileJson, async body =>
        {
            var client = JsonClient(body);
            var page = await client.FetchProjectsPageAsync(null, null, CancellationToken.None);
            var sources = await client.FetchSourcesAsync(CancellationToken.None);
            var categories = await client.FetchCategoriesAsync(CancellationToken.None);
            var registration = await client.RegisterQueryAsync(
                "q", null, "idem", CancellationToken.None);
            var queryPage = await client.FetchQueryProjectsPageAsync(
                "qid", null, CancellationToken.None);

            // The Result contract: every call resolves to Success XOR a typed error —
            // a JsonException escaping would kill the caller's update/sync cycle.
            return IsResultShape(page) && IsResultShape(sources)
                && IsResultShape(categories) && IsResultShape(registration)
                && IsResultShape(queryPage);
        });
    }

    private static bool IsResultShape<T>(PlatformApiResult<T> result) =>
        result.Success
            ? result.Value is not null && result.Error is null
            : result.Value is null;

    // ======================== persistence round-trips ========================

    private static readonly Gen<string> StoredText = Gen.Frequency(
        (70, (IGen<string>)HostileText), (20, (IGen<string>)Gen.String[HostileChar, 200, 5000]),
        (10, (IGen<string>)Gen.Const("")));

    [Fact]
    public async Task SubscriberStore_RoundTripsHostileFields()
    {
        var subscribers = new SqliteSubscriberRepository(_factory);
        var chatId = TelegramChatId.From(PlainLong.From(777001));
        var gate = new SemaphoreSlim(1, 1);

        await Check.SampleAsync(
            Gen.Select(StoredText, AnyLanguage, AnyState, AnyStep, AnyPending,
                (name, lang, state, step, pending) => (name, lang, state, step, pending)),
            async case_ =>
            {
                await gate.WaitAsync();
                try
                {
                    var displayName = string.IsNullOrWhiteSpace(case_.name) ? "user" : case_.name;
                    var snapshot = new SubscriberSnapshot(
                        chatId, Ne(displayName), case_.lang, case_.state, case_.step,
                        new HashSet<SourceId> { SourceId.Mostaql, NafezlyId },
                        new HashSet<NonEmptyString> { Ne("design"), Ne("' OR 1=1 --"), Ne("'; DROP TABLE x;--") },
                        case_.pending, PositiveLong.From(PlainLong.From(1)));
                    await subscribers.SaveAsync(snapshot, CancellationToken.None);
                    var loaded = await subscribers.GetAsync(chatId, CancellationToken.None);
                    var expectedDisplayName = Utf16Text.Sanitize(Ps(displayName))?.Value;
                    return loaded is not null
                        && string.Equals(loaded.DisplayName.Value, expectedDisplayName, StringComparison.Ordinal)
                        && loaded.LanguageTag == case_.lang
                        && loaded.State == case_.state
                        && loaded.OnboardingStep == case_.step
                        && loaded.PendingInput == case_.pending
                        && loaded.Sources.SetEquals(snapshot.Sources)
                        && loaded.Categories.SetEquals(snapshot.Categories);
                }
                finally
                {
                    gate.Release();
                }
            });
    }

    [Fact]
    public async Task CursorStore_RoundTripsHostileNamesAndTokens()
    {
        var stores = new SqliteBotStores(_factory);
        var gate = new SemaphoreSlim(1, 1);

        await Check.SampleAsync(StoredText, async pair =>
        {
            await gate.WaitAsync();
            try
            {
                var feedName = "feed:" + (pair.Length > 0 ? pair : "x");
                var token = pair + "\u0001";
                await stores.SaveTokenAsync(feedName, token, CancellationToken.None);
                var loaded = await stores.GetTokenAsync(feedName, CancellationToken.None);
                return string.Equals(loaded, Utf16Text.Sanitize(Ps(token))?.Value, StringComparison.Ordinal);
            }
            finally
            {
                gate.Release();
            }
        });
    }

    [Fact]
    public async Task CachedProjectStore_EnqueueClaim_RoundTripsHostileFields()
    {
        var stores = new SqliteBotStores(_factory);
        var subscribers = new SqliteSubscriberRepository(_factory);
        var chatId = TelegramChatId.From(PlainLong.From(888001));
        await subscribers.SaveAsync(new SubscriberSnapshot(
            chatId, Ne("U"), LanguageTag.English, SubscriberState.Active, OnboardingStep.Complete,
            new HashSet<SourceId>(), new HashSet<NonEmptyString>(),
            PendingInputKind.None, PositiveLong.From(PlainLong.From(1))), CancellationToken.None);

        var violations = new List<string>();
        var gate = new SemaphoreSlim(1, 1);
        await Check.SampleAsync(HostileProject, async project =>
        {
            await gate.WaitAsync();
            try
            {
                await stores.UpsertProjectsAsync([project], CancellationToken.None);
                var enqueued = await stores.EnqueueMatchesAsync(project, CancellationToken.None);
                var rows = await stores.ClaimDueAsync(1000, CancellationToken.None);

                var row = rows.FirstOrDefault(r =>
                    string.Equals(r.Project.SiteProjectId.ToString(), project.SiteProjectId.ToString(), StringComparison.Ordinal)
                    && r.Project.SourceId == project.SourceId);
                if (row is null)
                {
                    if (enqueued != 0)
                    {
                        violations.Add($"row-missing enqueued={enqueued} pid={project.SiteProjectId} src={project.SourceId}");
                    }

                    return true;
                }

                static string? S(PlainString? v) => v is null ? null : Utf16Text.Sanitize(v)?.Value;
                var expectedSkills = project.Skills
                    .Select(skill => S(skill.Primitive.AsPlain()))
                    .OfType<string>()
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .ToHashSet(StringComparer.Ordinal);
                var actualSkills = row.Project.Skills
                    .Select(skill => skill.Primitive.Value)
                    .ToHashSet(StringComparer.Ordinal);
                var diffs = new List<string>();
                void Diff(string name, bool same) { if (!same) { diffs.Add(name); } }
                Diff("Title", string.Equals(row.Project.Title.Primitive.Value, S(project.Title.Primitive.AsPlain()), StringComparison.Ordinal));
                Diff("Description", string.Equals(row.Project.Description?.Value, S(project.Description), StringComparison.Ordinal));
                Diff("CategorySlug", string.Equals(row.Project.CategorySlug?.Value, S(project.CategorySlug), StringComparison.Ordinal));
                Diff("BudgetText", string.Equals(row.Project.BudgetText?.Value, S(project.BudgetText), StringComparison.Ordinal));
                Diff("BudgetMin", string.Equals(row.Project.BudgetMin?.Value, S(project.BudgetMin), StringComparison.Ordinal));
                Diff("BudgetMax", string.Equals(row.Project.BudgetMax?.Value, S(project.BudgetMax), StringComparison.Ordinal));
                Diff("CurrencyIso", row.Project.CurrencyIso == project.CurrencyIso);
                Diff("ProposalCount", row.Project.ProposalCount == project.ProposalCount);
                Diff("DurationText", string.Equals(row.Project.DurationText?.Value, S(project.DurationText), StringComparison.Ordinal));
                Diff("OwnerRating", string.Equals(row.Project.OwnerRating?.Value, S(project.OwnerRating), StringComparison.Ordinal));
                Diff("Url", row.Project.Url.Equals(project.Url));
                Diff("Skills", actualSkills.SetEquals(expectedSkills));
                if (diffs.Count > 0)
                {
                    violations.Add($"pid={project.SiteProjectId} diffs={string.Join(",", diffs)}");
                }

                return true;
            }
            finally
            {
                gate.Release();
            }
        });

        Assert.True(violations.Count == 0,
            string.Join("\n", violations.Take(5)));
    }

    private static CachedProject MakeHostileProject(int seed) =>
        new(SourceId.Mostaql,
            SiteProjectId.From(PlainLong.From(Math.Max(1, seed))),
            ProjectTitle.From(Ps("<b>unclosed " + new string('x', seed * 700) + "&lt;script&gt;")),
            Ps("desc \u202E\u2066rtl\u2069 \u0000 nul \uD800 lone"),
            Ps("cat' OR '1'='1"),
            Ps("\" onmouseover=\"alert(1)"),
            Ps("-1"),
            Ps("999999999999"),
            CurrencyIso.Usd,
            ProposalCount.From(PlainInt.From(0)),
            Ps("forever"),
            Ps("5.0 \u0665"),
            CanonicalProjectUrl.From(
                PlainString.From($"https://mostaql.com/project/{seed}-hostile")),
            PublishedAtUtc: null,
            [SkillName.From(Ps("<img src=x onerror=alert(1)>")), SkillName.From(Ps("'; DROP TABLE telegram_subscribers;--"))]);

    // ======================== fakes ========================

    private sealed class FuzzPlatformApi : IPlatformApiClient
    {
        public Task<PlatformApiResult<ProjectPage>> FetchProjectsPageAsync(
            string? pageToken, string? filter, CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformApiResult<ProjectPage>(
                true, new ProjectPage([], string.Empty), null));

        public Task<PlatformApiResult<ProjectPage>> FetchQueryProjectsPageAsync(
            string queryId, string? pageToken, CancellationToken cancellationToken) =>
            FetchProjectsPageAsync(pageToken, null, cancellationToken);

        public Task<PlatformApiResult<SourceList>> FetchSourcesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(PlatformApiResult<SourceList>.Ok(
                new SourceList([new SourceDescriptorDto(SourceId.Mostaql, Ne("Mostaql"), CurrencyIso.Usd, CurrencyPlacement.Suffix)])));

        public Task<PlatformApiResult<CategoryList>> FetchCategoriesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformApiResult<CategoryList>(
                true, new CategoryList([new CategoryDto("design", "Design", "Design")]), null));

        public Task<PlatformApiResult<SavedQueryRegistration>> RegisterQueryAsync(
            string text, string? sourceId, string idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformApiResult<SavedQueryRegistration>(
                true, new SavedQueryRegistration("q-fuzz", "mostaql", text, "active", 0, 1, true, false), null));

        public Task<PlatformApiResult<int>> AdjustQuerySubscribersAsync(
            string queryId, int delta, CancellationToken cancellationToken) =>
            Task.FromResult(new PlatformApiResult<int>(true, 1, null));
    }

    private sealed class FakeTransport : ITelegramTransport
    {
        public List<(TelegramChatId ChatId, string Text, object? Keyboard)> Sent { get; } = [];

        public Task<TelegramTransportResult<TelegramMessageId>> SendMessageAsync(
            TelegramChatId chatId, string htmlText,
            IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? keyboard,
            CancellationToken cancellationToken)
        {
            Sent.Add((chatId, htmlText, keyboard));
            return Task.FromResult(new TelegramTransportResult<TelegramMessageId>(
                true, TelegramMessageId.From(PlainInt.From(Sent.Count)), null));
        }

        public Task<TelegramTransportResult<bool>> EditMessageAsync(
            TelegramChatId chatId, TelegramMessageId messageId, string htmlText,
            IReadOnlyList<IReadOnlyList<(string Label, TelegramCallbackData CallbackData)>>? keyboard,
            CancellationToken cancellationToken) =>
            Task.FromResult(new TelegramTransportResult<bool>(true, true, null));

        public Task AnswerCallbackAsync(string callbackQueryId, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<TelegramTransportResult<bool>> SetMyCommandsAsync(
            IReadOnlyList<BotCommandSpec> commands, string? languageCode, CancellationToken cancellationToken) =>
            Task.FromResult(new TelegramTransportResult<bool>(true, true, null));

        public Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
            long offset, int timeoutSeconds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TelegramUpdate>>([]);
    }
}

#pragma warning restore S2699
