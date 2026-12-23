using MostaqlK.Telegram.Core;

namespace MostaqlK.Telegram.Tests;

/// <summary>Ring 1: pure Core — zero I/O, deterministic.</summary>
public sealed class CorePolicyTests
{
    private static readonly ITelegramCopyPack Copy = BuiltInTelegramCopyPacks.Resolve("en");

    private static SubscriberSnapshot Subscriber(
        SubscriberState state = SubscriberState.Active,
        IReadOnlySet<string>? sources = null,
        IReadOnlySet<string>? categories = null,
        OnboardingStep step = OnboardingStep.Complete) =>
        new(12345, "Test", "en", state, step,
            sources ?? new HashSet<string>(), categories ?? new HashSet<string>(), 1);

    private static CachedProject Project(
        string source = "mostaql",
        string category = "design",
        IReadOnlyList<string>? skills = null) =>
        new(source, "42", "Build me an app", "Desc", category,
            "$100", "100", "500", "USD", 3, "3 days", "4.9",
            "https://example.com/p/42", null, skills ?? ["design"]);

    // ---------- ProjectMatchPolicy ----------

    [Fact]
    public void Match_EmptyPrefs_MatchesEverything()
    {
        Assert.True(ProjectMatchPolicy.Matches(Subscriber(), Project()));
    }

    [Fact]
    public void Match_SourceFilter_ExcludesOtherSources()
    {
        var sub = Subscriber(sources: new HashSet<string> { "mostaql" });
        Assert.True(ProjectMatchPolicy.Matches(sub, Project(source: "mostaql")));
        Assert.False(ProjectMatchPolicy.Matches(sub, Project(source: "nafezly")));
    }

    [Fact]
    public void Match_CategoryFilter_MatchesSlugOrSkill()
    {
        var sub = Subscriber(categories: new HashSet<string> { "writing" });
        Assert.False(ProjectMatchPolicy.Matches(sub, Project(category: "design", skills: ["design"])));
        Assert.True(ProjectMatchPolicy.Matches(sub, Project(category: "writing", skills: [])));
        Assert.True(ProjectMatchPolicy.Matches(sub, Project(category: "other", skills: ["writing"])));
    }

    [Fact]
    public void Match_NonActive_NeverMatches()
    {
        Assert.False(ProjectMatchPolicy.Matches(
            Subscriber(SubscriberState.Paused), Project()));
        Assert.False(ProjectMatchPolicy.Matches(
            Subscriber(SubscriberState.Onboarding), Project()));
    }

    // ---------- DeliverySchedulerPolicy ----------

    [Fact]
    public void Retry_HonorsRetryAfter()
    {
        var now = DateTimeOffset.UtcNow;
        var next = DeliverySchedulerPolicy.NextRetryAt(now, 1, retryAfterSeconds: 120);
        Assert.True(next >= now.AddSeconds(120));
        Assert.True(next <= now.AddSeconds(120 * 1.25 + 1));
    }

    [Fact]
    public void Retry_BackoffGrowsExponentially()
    {
        var now = DateTimeOffset.UtcNow;
        var d1 = DeliverySchedulerPolicy.NextRetryAt(now, 1) - now;
        var d3 = DeliverySchedulerPolicy.NextRetryAt(now, 3) - now;
        Assert.True(d3 > d1);
    }

    [Fact]
    public void Retry_IsDeterministic()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(
            DeliverySchedulerPolicy.NextRetryAt(now, 2),
            DeliverySchedulerPolicy.NextRetryAt(now, 2));
    }

    // ---------- SentenceExcerptExtractor ----------

    [Fact]
    public void Excerpt_KeepsTwoSentences()
    {
        var result = SentenceExcerptExtractor.Extract("First sentence. Second sentence. Third.", 2);
        Assert.Contains("First sentence.", result);
        Assert.Contains("Second sentence.", result);
        Assert.DoesNotContain("Third", result);
    }

    [Fact]
    public void Excerpt_DoesNotSplitDecimals()
    {
        var result = SentenceExcerptExtractor.Extract("Budget is 3.5 million. Done.", 1);
        Assert.Contains("3.5", result);
    }

    [Fact]
    public void Excerpt_HandlesArabicQuestionMark()
    {
        var result = SentenceExcerptExtractor.Extract("هل هذا جيد؟ نعم.", 1);
        Assert.Contains("جيد؟", result);
    }

    // ---------- TelegramHtmlEscaper ----------

    [Fact]
    public void Escaper_EscapesHtmlAndIsolates()
    {
        var escaped = TelegramHtmlEscaper.Escape("<b>&\"");
        Assert.DoesNotContain("<b>", escaped);
        var isolated = TelegramHtmlEscaper.Isolate("text");
        Assert.StartsWith("\u2068", isolated);
        Assert.EndsWith("\u2069", isolated);
    }

    // ---------- TelegramMessageFormatter ----------

    [Fact]
    public void Format_WithinCap_AndBalanced()
    {
        var html = TelegramMessageFormatter.Format(Project(), TelegramMessageProfile.StandardCard, Copy, "en");
        Assert.True(html.Length <= TelegramMessageFormatter.MaxUtf16Units);
        Assert.Contains("<b>", html);
        Assert.Contains("</b>", html);
        Assert.Contains("https://example.com/p/42", html);
    }

    [Fact]
    public void Format_UnavailableField_OmitsLine()
    {
        var support = new Dictionary<string, FieldSupport> { ["budget"] = FieldSupport.Unavailable };
        var html = TelegramMessageFormatter.Format(Project(), TelegramMessageProfile.StandardCard, Copy, "en", support);
        Assert.DoesNotContain("Budget", html);
        Assert.DoesNotContain("100 - 500", html);
    }

    [Fact]
    public void Format_FullButAbsent_RendersPlaceholder()
    {
        var project = Project() with { BudgetText = null, BudgetMin = null, BudgetMax = null };
        var html = TelegramMessageFormatter.Format(project, TelegramMessageProfile.StandardCard, Copy, "en");
        Assert.Contains("Budget", html);
    }

    [Fact]
    public void Format_HugeDescription_StillFits()
    {
        var project = Project() with { Description = new string('x', 20000) };
        var html = TelegramMessageFormatter.Format(project, TelegramMessageProfile.StandardCard, Copy, "en");
        Assert.True(html.Length <= TelegramMessageFormatter.MaxUtf16Units);
    }

    [Fact]
    public void Format_EscapesTitle()
    {
        var project = Project() with { Title = "<script>alert(1)</script>" };
        var html = TelegramMessageFormatter.Format(project, TelegramMessageProfile.StandardCard, Copy, "en");
        Assert.DoesNotContain("<script>", html);
    }

    // ---------- OnboardingStateMachine ----------

    [Fact]
    public void Onboarding_Start_ShowsSourcePicker()
    {
        var (next, actions) = OnboardingStateMachine.Reduce(
            Subscriber(state: SubscriberState.Blocked),
            new BotInput(1, "/start", null, null),
            Copy, ["mostaql", "nafezly"], ["design"]);
        Assert.Equal(SubscriberState.Onboarding, next.State);
        Assert.Equal(OnboardingStep.Sources, next.OnboardingStep);
        Assert.Single(actions);
        Assert.NotNull(actions[0].Keyboard);
    }

    [Fact]
    public void Onboarding_CallbackFlow_ReachesActive()
    {
        var sub = Subscriber(state: SubscriberState.Onboarding, step: OnboardingStep.Sources);
        var (s1, _) = OnboardingStateMachine.Reduce(
            sub, new BotInput(1, null, "tg:src:mostaql", null), Copy, ["mostaql"], ["design"]);
        Assert.Contains("mostaql", s1.Sources);

        var (s2, _) = OnboardingStateMachine.Reduce(
            s1 with { OnboardingStep = OnboardingStep.Sources },
            new BotInput(1, null, "tg:next", null), Copy, ["mostaql"], ["design"]);
        Assert.Equal(OnboardingStep.Categories, s2.OnboardingStep);

        var (s3, _) = OnboardingStateMachine.Reduce(
            s2 with { OnboardingStep = OnboardingStep.Categories },
            new BotInput(1, null, "tg:next", null), Copy, ["mostaql"], ["design"]);
        Assert.Equal(OnboardingStep.Confirm, s3.OnboardingStep);

        var (s4, _) = OnboardingStateMachine.Reduce(
            s3, new BotInput(1, null, "tg:ok", null), Copy, ["mostaql"], ["design"]);
        Assert.Equal(SubscriberState.Active, s4.State);
        Assert.Equal(OnboardingStep.Complete, s4.OnboardingStep);
    }

    [Fact]
    public void Commands_PauseResumeStop()
    {
        var active = Subscriber();
        var (paused, _) = OnboardingStateMachine.Reduce(
            active, new BotInput(1, "/pause", null, null), Copy, [], []);
        Assert.Equal(SubscriberState.Paused, paused.State);
        var (resumed, _) = OnboardingStateMachine.Reduce(
            paused, new BotInput(1, "/resume", null, null), Copy, [], []);
        Assert.Equal(SubscriberState.Active, resumed.State);
    }

    [Fact]
    public void UnknownCommand_ReturnsHelpAction()
    {
        var (_, actions) = OnboardingStateMachine.Reduce(
            Subscriber(), new BotInput(1, "/bogus", null, null), Copy, [], []);
        Assert.Single(actions);
        Assert.Equal(BotActionKind.SendMessage, actions[0].Kind);
    }
}
