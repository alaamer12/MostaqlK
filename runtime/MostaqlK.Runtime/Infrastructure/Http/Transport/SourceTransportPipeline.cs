using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MostaqlK.Core;
using MostaqlK.Core.Business;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Transport;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Infrastructure.Http.Transport;

/// <summary>Tunables for one pipeline run; every cap can only tighten engine defaults.</summary>
public sealed record TransportSendOptions(
    DeadlineBudgetMs TotalBudget,
    TransportCostUnits MaxCostUnits,
    NonNegativeInt MaxTotalAttempts,
    PlainBool EscalationEnabled,
    Func<Uri, bool>? AdditionalUriApproval = null,
    IReadOnlySet<NonEmptyString>? AllowedTransportTiers = null,
    NonEmptyString? SurfaceName = null);

/// <summary>Persisted hysteresis read model consumed by the pure Auto policy (store-owned).</summary>
public interface ITransportLadderStateStore
{
    /// <summary>Reads the persisted rung state for <paramref name="source"/>; null when never escalated.</summary>
    public Task<PersistedTransportLadderState?> GetAsync(SourceId source, CancellationToken cancellationToken);

    /// <summary>
    /// Applies one ladder outcome to the persisted state: a <c>Cffi</c> win marks
    /// <c>active_tier='cffi'</c> with a probe cooldown; a clean probe win de-escalates back to
    /// <c>requests</c>; block signals accumulate <c>consecutive_blocks</c> and escalate at the
    /// threshold; anything else only refreshes <c>last_signal_kind</c>/<c>updated_at_utc</c>.
    /// </summary>
    public Task RecordOutcomeAsync(
        SourceId source,
        EffectiveTransportTier? winnerTier,
        TransportSignalKind signal,
        PlainBool probeSucceeded,
        UtcInstant now,
        CancellationToken cancellationToken);

    /// <summary>Operator reset (Admin <c>:resetLadder</c>) — returns the row to <c>requests</c> with zeroed counters.</summary>
    public Task ResetAsync(SourceId source, UtcInstant now, CancellationToken cancellationToken);

    /// <summary>All rows for the Admin diagnostics endpoint.</summary>
    public Task<IReadOnlyList<TransportStateEntry>> ListAsync(CancellationToken cancellationToken);
}

/// <summary>Read model of one <c>source_transport_state</c> row for diagnostics.</summary>
public sealed record TransportStateEntry(
    SourceId Source,
    EffectiveTransportTier ActiveTier,
    NonNegativeInt ConsecutiveBlocks,
    NonNegativeInt EscalationCount,
    UtcInstant? EscalatedAtUtc,
    UtcInstant? NextProbeAtUtc,
    TransportSignalKind? LastSignalKind,
    UtcInstant UpdatedAtUtc);

/// <summary>
/// The sole interpret boundary of the transport ladder: performs DNS/SSRF checks, the per-hop
/// <see cref="ISourceRequestGate"/> permit, redirect approval (≤3, no HTTPS downgrade), plugin
/// dispatch, WAF mint-and-retry, sliced deadline/cost budgets, signal classification through
/// <see cref="HttpFailurePolicy.ClassifyTransport"/>, verdicts through the pure
/// <see cref="TransportLadderDecider"/>, hysteresis persistence, and audit-trail assembly.
/// </summary>
public sealed class SourceTransportPipeline
{
    private const int MaxRedirectHops = 3;
    private const int MaxAttemptsPerRung = 4;
    private static readonly TimeSpan RetryBaseDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan RetryDelayCap = TimeSpan.FromSeconds(10);
    private const double RetryJitterFraction = 0.20;
    private const int RetryBudgetWindowSize = 100;
    private const int RetryBudgetMaxRetries = 10;

    private static readonly Meter TransportMeter = new($"{MostaqlK.Core.Platform.ChannelIdentity.BaseAppName}.Transport");
    private static readonly Counter<long> EscalationCounter =
        TransportMeter.CreateCounter<long>("transport_escalation_total");

    private readonly TransportPluginRegistry _registry;
    private readonly ICffiHttpEngine _cffiEngine;
    private readonly ITransportLadderStateStore? _stateStore;
    private readonly IHttpClientPolicyFactory _requestPolicies;
    private readonly IWafTokenProvider? _wafTokenProvider;
    private readonly TimeProvider _clock;
    private readonly Action<SourceId, SourceRequestKind, NonNegativeLong, TransportSignalKind, UtcInstant?>? _onOutcome;
    private readonly ConcurrentDictionary<SourceId, RetryBudgetWindow> _retryBudgets = new();

    public SourceTransportPipeline(
        TransportPluginRegistry registry,
        ICffiHttpEngine cffiEngine,
        IHttpClientPolicyFactory requestPolicies,
        ITransportLadderStateStore? stateStore = null,
        IWafTokenProvider? wafTokenProvider = null,
        TimeProvider? clock = null,
        Action<SourceId, SourceRequestKind, NonNegativeLong, TransportSignalKind, UtcInstant?>? onOutcome = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _cffiEngine = cffiEngine ?? throw new ArgumentNullException(nameof(cffiEngine));
        _requestPolicies = requestPolicies ?? throw new ArgumentNullException(nameof(requestPolicies));
        _stateStore = stateStore;
        _wafTokenProvider = wafTokenProvider;
        _clock = clock ?? TimeProvider.System;
        _onOutcome = onOutcome;
    }

    /// <summary>
    /// Runs the full ladder for one logical request. Total: always returns a
    /// <see cref="TransportAttemptOutcome"/>; only caller cancellation escapes as
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    public async Task<TransportAttemptOutcome> SendAsync(
        ISourceDescriptor descriptor,
        TransportSendRequest request,
        TransportSendOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        var requirement = descriptor.Transport;
        var startedAt = _clock.GetUtcNow();
        var totalBudgetMs = DeadlineBudgetMs.From(PlainInt.From(Math.Clamp(
            options.TotalBudget.Primitive.Value, DeadlineBudgetMsFloor, DeadlineBudgetMsCeiling)));
        var deadline = startedAt.AddMilliseconds(totalBudgetMs.Primitive.Value);

        PersistedTransportLadderState? persisted = _stateStore is null
            ? null
            : await _stateStore.GetAsync(descriptor.Id, cancellationToken).ConfigureAwait(false);

        var (rungs, probeActive, startError) = ResolveRungs(descriptor, requirement, persisted, options);
        if (startError is not null)
        {
            return new TransportAttemptOutcome.Exhausted(
                new TransportAuditTrail(null, LadderRuleId.From(PlainString.From("terminal.exhausted")),
                    [], totalBudgetMs, SpentTransportCost.Zero),
                LadderRuleId.From(PlainString.From("terminal.exhausted")), startError);
        }

        var witnesses = new List<RungWitness>();
        var dnsCache = new Dictionary<string, PlainBool>(StringComparer.OrdinalIgnoreCase);
        var spentCost = 0;
        var totalAttempts = 0;
        var lastRedirectCount = 0;
        long lastBodyBytes = 0;
        var lastTlsDowngradeBlocked = false;
        DomainError? lastError = null;
        // Null until an attempt is actually classified — persisting a synthetic Clean on a
        // zero-attempt exhaustion would wipe consecutive_blocks in the state store.
        TransportSignalKind? lastSignal = null;
        TransportSendResponse? lastResponse = null;

        for (var rungIndex = 0; rungIndex < rungs.Count; rungIndex++)
        {
            var plugin = rungs[rungIndex];
            if (!plugin.IsAvailable.Value)
            {
                witnesses.Add(Witness(plugin, LadderRuleId.From(PlainString.From("rung.unavailable")),
                    RungOutcomeKind.SkippedUnavailable, null));
                continue;
            }

            var rungAttempts = 0;
            var wafMintUsed = false;
            var escalated = false;

            while (rungAttempts < MaxAttemptsPerRung && totalAttempts < options.MaxTotalAttempts.Value)
            {
                totalAttempts++;
                rungAttempts++;
                spentCost += plugin.CostUnits.Primitive.Value;
                RecordAttemptOutcome(descriptor.Id, isRetry: totalAttempts > 1);

                // ---- Tier 1 + Tier 2 pre-attempt guards (Signal = null → only sec/budget/start rules can match)
                var preFacts = await BuildFactsAsync(
                    descriptor, request, options, persisted, dnsCache,
                    signal: null, is403Block: false, wafMintAvailable: _wafTokenProvider is not null,
                    wafMintUsed, attemptsRemaining: plugin.MaxRetries.Value - rungAttempts + 1,
                    spentCost, totalAttempts, lastRedirectCount, lastBodyBytes, lastTlsDowngradeBlocked,
                    deadline, cancellationToken).ConfigureAwait(false);
                var pre = TransportLadderDecider.Decide(preFacts);
                if (pre.Verdict == LadderVerdictKind.Deny)
                {
                    lastError = GuardError(pre, request);
                    witnesses.Add(Witness(plugin, pre.RuleId, RungOutcomeKind.AbortedTerminal, null));
                    return await Finish(descriptor, witnesses, totalBudgetMs, spentCost, pre.RuleId, lastError,
                        lastSignal, lastResponse, cancellationToken).ConfigureAwait(false);
                }

                // ---- Attempt: send with the approved-redirect loop (≤3 hops, all guards re-run per hop)
                var attemptStartedAt = _clock.GetUtcNow();
                var send = await SendWithRedirectsAsync(
                    descriptor, plugin, request, options, dnsCache, deadline, cancellationToken).ConfigureAwait(false);
                var attemptLatencyMs = NonNegativeLong.From(PlainLong.From(
                    Math.Max(0L, (long)(_clock.GetUtcNow() - attemptStartedAt).TotalMilliseconds)));
                lastRedirectCount = send.RedirectCount;
                lastTlsDowngradeBlocked = send.TlsDowngradeBlocked;

                if (send.Response is { } response)
                {
                    lastResponse = response;
                    lastBodyBytes = response.Body.Length;
                    var status = response.Status.Primitive.Value;
                    // A WAF challenge can arrive as a 2xx (HTTP 202 interstitial), carry the
                    // cf-mitigated challenge header, or serve a Cloudflare JS interstitial (e.g.
                    // 503 "Just a moment...") — none of those are wins. Route all through signal
                    // classification so the decider can mint-and-retry or escalate instead of
                    // handing an interstitial to a parser.
                    var isChallenge = IsChallengeResponse(response);
                    if (status is >= 200 and < 300 && !isChallenge)
                    {
                        lastSignal = TransportSignalKind.Clean;
                        EmitOutcomeTelemetry(descriptor.Id, attemptLatencyMs, TransportSignalKind.Clean, response);
                        witnesses.Add(Witness(plugin, LadderRuleId.From(PlainString.From("win.clean")),
                            RungOutcomeKind.Won, TransportSignalKind.Clean));
                        await PersistOutcomeAsync(descriptor, plugin.Tier, TransportSignalKind.Clean, PlainBool.From(probeActive), cancellationToken).ConfigureAwait(false);
                        return new TransportAttemptOutcome.Won(
                            response, BuildAudit(winner: plugin.Tier, LadderRuleId.From(PlainString.From("win.clean")),
                                witnesses, totalBudgetMs, SpentTransportCost.From(PlainInt.From(spentCost))));
                    }

                    // Non-2xx (and 2xx challenge markers) is an OUTCOME, not a win: classify it into
                    // a signal and let the decider choose abort/retry/escalate exactly like a
                    // transport failure.
                    send = (null, ClassifyStatus(descriptor, send.FinalUri ?? request.Url, response, isChallenge),
                        send.FinalUri, send.RedirectCount, send.TlsDowngradeBlocked);
                }

                // ---- Classify the failure and let the pure decider choose retry / mint / escalate / abort
                var assessment = HttpFailurePolicy.ClassifyTransport(send.Error!);
                lastSignal = assessment.Signal;
                lastError = send.Error;
                EmitOutcomeTelemetry(descriptor.Id, attemptLatencyMs, assessment.Signal, lastResponse);

                var postFacts = await BuildFactsAsync(
                    descriptor, request, options, persisted, dnsCache,
                    signal: assessment.Signal, is403Block: assessment.Is403Block.Value,
                    wafMintAvailable: _wafTokenProvider is not null, wafMintUsed,
                    attemptsRemaining: plugin.MaxRetries.Value - rungAttempts + 1,
                    spentCost, totalAttempts, lastRedirectCount, lastBodyBytes, lastTlsDowngradeBlocked,
                    deadline, cancellationToken).ConfigureAwait(false);
                var post = TransportLadderDecider.Decide(postFacts);

                switch (post.Action)
                {
                    case LadderActionKind.RetrySameRung:
                        witnesses.Add(Witness(plugin, post.RuleId, RungOutcomeKind.Retried, assessment.Signal));
                        var retryDelay = ComputeRetryDelay(lastResponse, rungAttempts - 1);
                        var remainingBudget = deadline - _clock.GetUtcNow();
                        if (retryDelay > TimeSpan.Zero && retryDelay < remainingBudget)
                        {
                            await Task.Delay(retryDelay, _clock, cancellationToken).ConfigureAwait(false);
                        }
                        continue;

                    case LadderActionKind.MintAndRetryOnce when !wafMintUsed:
                        wafMintUsed = true;
                        witnesses.Add(Witness(plugin, post.RuleId, RungOutcomeKind.Retried, assessment.Signal));
                        request = await TryMintAsync(descriptor, request, cancellationToken).ConfigureAwait(false);
                        continue;

                    case LadderActionKind.EscalateNextTier:
                        witnesses.Add(Witness(plugin, post.RuleId, RungOutcomeKind.Escalated, assessment.Signal));
                        EmitEscalationMetric(descriptor, plugin.Tier, NextTier(rungs, rungIndex), assessment.Signal);
                        escalated = true;
                        break;

                    default: // Abort/Exhausted and any future action terminate the rung
                        witnesses.Add(Witness(plugin, post.RuleId, RungOutcomeKind.AbortedTerminal, assessment.Signal));
                        return await Finish(descriptor, witnesses, totalBudgetMs, spentCost, post.RuleId,
                            MapTerminalError(descriptor, assessment.Signal, send.Error!, request),
                            lastSignal, lastResponse, cancellationToken).ConfigureAwait(false);
                }

                if (escalated)
                {
                    break;
                }
            }

            if (!escalated)
            {
                // Retries/budget exhausted on this rung — escalate to the next rung when one exists.
                witnesses.Add(Witness(plugin, LadderRuleId.From(PlainString.From("rung.exhausted")),
                    RungOutcomeKind.Escalated, lastSignal));
                EmitEscalationMetric(descriptor, plugin.Tier, NextTier(rungs, rungIndex), lastSignal);
            }
        }

        // Totality: every rung exhausted without a win.
        var terminalRule = LadderRuleId.From(PlainString.From("terminal.exhausted"));
        return await Finish(descriptor, witnesses, totalBudgetMs, spentCost, terminalRule,
            lastError ?? HttpErrors.Unexpected(
                HttpUrl.From(PlainString.From(request.Url.AbsoluteUri)),
                new InvalidOperationException("Transport ladder exhausted all rungs."),
                descriptor.DisplayNameLatin),
            lastSignal, lastResponse, cancellationToken).ConfigureAwait(false);
    }

    private (IReadOnlyList<ITransportPlugin> Rungs, bool ProbeActive, DomainError? Error) ResolveRungs(
        ISourceDescriptor descriptor,
        TransportRequirement requirement,
        PersistedTransportLadderState? persisted,
        TransportSendOptions options)
    {
        var allowedTiers = options.AllowedTransportTiers;
        var surfaceName = options.SurfaceName ?? NonEmptyString.From(PlainString.From("default"));

        if (allowedTiers is { Count: 0 })
        {
            return ([], false, FlowControlErrors.TransportDisallowed(requirement.Tier, surfaceName));
        }

        var start = AutoTransportLadderPolicy.DecideStart(
            requirement, persisted, UtcInstant.From(_clock.GetUtcNow()), _cffiEngine.IsAvailable);
        if (start.IsError.Value)
        {
            return ([], false, start.Error);
        }

        var decision = start.Value;
        if (decision.CffiDegraded.Value)
        {
            // TR-003 is a warning, not a failure: Auto degrades to Requests-only and the send
            // proceeds — but the degradation must be visible, never silent.
            var warning = TransportErrors.CffiUnavailableUnderAuto();
            InteractionLogger.Mark(PlainString.From("TransportPipeline.TR-003"), PlainString.From("W"),
                new { Source = descriptor.Id.ToString(), Code = warning.Code.Value });
        }

        if (decision.Kind == AutoStartKind.Custom || requirement.Tier != TransportTier.Auto)
        {
            // Fixed tiers and Custom dispatch resolve exactly one rung — no ladder, no escalation.
            var single = _registry.Resolve(descriptor, requirement);
            if (allowedTiers is not null && !allowedTiers.Contains(single.Tier.ToWire().AsNonEmpty()))
            {
                return ([], false, FlowControlErrors.TransportDisallowed(requirement.Tier, surfaceName));
            }

            return ([single], false, null);
        }

        var rungs = AutoTransportPlugin.BuildRungs(_registry, descriptor, decision, _cffiEngine);
        if (allowedTiers is not null)
        {
            rungs = rungs.Where(r => allowedTiers.Contains(r.Tier.ToWire().AsNonEmpty())).ToArray();
            if (rungs.Count == 0)
            {
                return ([], false, FlowControlErrors.TransportDisallowed(requirement.Tier, surfaceName));
            }
        }

        return (rungs, decision.IsProbe.Value, null);
    }

    private async Task<TransportLadderFacts> BuildFactsAsync(
        ISourceDescriptor descriptor,
        TransportSendRequest request,
        TransportSendOptions options,
        PersistedTransportLadderState? persisted,
        Dictionary<string, PlainBool> dnsCache,
        TransportSignalKind? signal,
        bool is403Block,
        bool wafMintAvailable,
        bool wafMintUsed,
        int attemptsRemaining,
        int spentCost,
        int totalAttempts,
        int redirectCount,
        long bodyBytes,
        bool tlsDowngradeBlocked,
        DateTimeOffset deadline,
        CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        var remainingMs = (long)(deadline - now).TotalMilliseconds;
        var publicIp = await IsPublicDestinationCachedAsync(request.Url, dnsCache, cancellationToken).ConfigureAwait(false);
        // spentCost already includes the in-flight attempt's cost units (incremented before this
        // call), so the budget fact is a plain cap check — adding CostUnits again would deny one
        // attempt early whenever the budget fits exactly.
        var costOk = spentCost <= options.MaxCostUnits.Primitive.Value;
        var isIdempotent = request.Method == HttpMethod.Get
            || request.Method == HttpMethod.Head
            || HasNonEmptyHeader(request, "Idempotency-Key");

        return new TransportLadderFacts(
            UriApproved: PlainBool.From(IsUriApproved(descriptor, request.Url, options)),
            CookieOnCleartext: PlainBool.From(HasCookieHeader(request) && !IsHttps(request.Url)),
            TlsDowngradeBlocked: PlainBool.From(tlsDowngradeBlocked),
            PublicIp: publicIp,
            RedirectCount: NonNegativeInt.From(PlainInt.From(Math.Max(0, redirectCount))),
            BodyBytes: NonNegativeLong.From(PlainLong.From(Math.Max(0L, bodyBytes))),
            Cancelled: PlainBool.From(cancellationToken.IsCancellationRequested),
            DeadlineOk: PlainBool.From(remainingMs > 0),
            CostBudgetOk: PlainBool.From(costOk),
            // Phase-aware: pre-attempt (signal null) the in-flight attempt is already counted and
            // permitted by the loop guard, so budget is honestly true; post-attempt the fact answers
            // "can ANOTHER attempt run" — false drains to budget.retry_budget deny (budget tier
            // precedes outcome rules) instead of silently exhausting remaining rungs.
            RetryBudgetOk: signal is null
                ? PlainBool.True
                : PlainBool.From(totalAttempts < options.MaxTotalAttempts.Value && IsRetryBudgetAvailable(descriptor.Id)),
            // The request gate paces via WaitAsync and never denies — a granted permit is the
            // only reachable state here, so the fact is honestly always true.
            RatePermitOk: PlainBool.True,
            Signal: signal,
            MethodIdempotent: PlainBool.From(isIdempotent),
            AttemptsRemaining: NonNegativeInt.From(PlainInt.From(Math.Max(0, attemptsRemaining))),
            WafMintAvailable: PlainBool.From(wafMintAvailable),
            WafMintUsed: PlainBool.From(wafMintUsed),
            Is403Block: PlainBool.From(is403Block),
            EscalationEnabled: options.EscalationEnabled,
            CffiAvailable: _cffiEngine.IsAvailable,
            ActiveTier: persisted?.ActiveTier ?? EffectiveTransportTier.Requests,
            ProbeDue: PlainBool.From(persisted?.NextProbeAtUtc is { } next && now >= next.Value));
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Unexpected plugin exceptions are captured into HttpErrors.Unexpected")]
    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Caller-initiated cancellation propagates untouched")]
    private async Task<(TransportSendResponse? Response, DomainError? Error, Uri? FinalUri, int RedirectCount, bool TlsDowngradeBlocked)> SendWithRedirectsAsync(
        ISourceDescriptor descriptor,
        ITransportPlugin plugin,
        TransportSendRequest request,
        TransportSendOptions options,
        Dictionary<string, PlainBool> dnsCache,
        DateTimeOffset deadline,
        CancellationToken cancellationToken)
    {
        var current = request;
        for (var hop = 0; hop <= MaxRedirectHops; hop++)
        {
            // Sliced deadline: each hop gets at most the remaining budget, never the full
            // per-request timeout — prevents N × timeout stacking across rungs and hops.
            var remaining = deadline - _clock.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                return (null, HttpErrors.Timeout(
                    HttpUrl.From(PlainString.From(current.Url.AbsoluteUri)),
                    new TimeoutException("Transport deadline budget exhausted before send."),
                    descriptor.DisplayNameLatin), null, hop, false);
            }

            if (remaining < current.Timeout)
            {
                current = current with { Timeout = remaining };
            }

            if (_requestPolicies.GetRequestGate(descriptor.Id) is { } gate)
            {
                await gate.WaitAsync(
                    _requestPolicies.GetCurrentRequestKind(descriptor.Id), cancellationToken).ConfigureAwait(false);
            }

            InteractionLogger.Request(PlainString.From(descriptor.Id.ToString()),
                PlainString.From(current.Method.Method), PlainString.From(current.Url.ToString()));

            Result<TransportSendResponse> result;
            try
            {
                result = await plugin.SendAsync(descriptor, current, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return (null, HttpErrors.Unexpected(
                    HttpUrl.From(PlainString.From(current.Url.AbsoluteUri)),
                    ex,
                    descriptor.DisplayNameAr), null, hop, false);
            }

            if (result.IsError.Value)
            {
                return (null, result.Error, null, hop, false);
            }

            var response = result.Value;
            var status = response.Status.Primitive.Value;
            if (status is >= 300 and < 400 && response.Header("Location") is { } location)
            {
                if (hop >= MaxRedirectHops || !Uri.TryCreate(current.Url, location, out var next))
                {
                    var target = string.IsNullOrWhiteSpace(location) ? current.Url.AbsoluteUri : location;
                    return (null, TransportErrors.SecurityViolation(
                        NonEmptyString.From(PlainString.From(target)),
                        NonEmptyString.From(PlainString.From("redirect cap exceeded or invalid Location"))), null, hop + 1, false);
                }

                if (IsHttps(current.Url) && !IsHttps(next))
                {
                    return (null, TransportErrors.SecurityViolation(
                        NonEmptyString.From(PlainString.From(next.AbsoluteUri)),
                        NonEmptyString.From(PlainString.From("HTTPS→HTTP downgrade"))), null, hop + 1, true);
                }

                if (!IsUriApproved(descriptor, next, options))
                {
                    return (null, TransportErrors.SecurityViolation(
                        NonEmptyString.From(PlainString.From(next.AbsoluteUri)),
                        NonEmptyString.From(PlainString.From("redirect target not approved"))), null, hop + 1, false);
                }

                if (!(await IsPublicDestinationCachedAsync(next, dnsCache, cancellationToken).ConfigureAwait(false)).Value)
                {
                    return (null, TransportErrors.SecurityViolation(
                        NonEmptyString.From(PlainString.From(next.AbsoluteUri)),
                        NonEmptyString.From(PlainString.From("redirect target resolves to a non-public address"))), null, hop + 1, false);
                }

                // Cookie scoping: credentials never cross hosts on redirect, even when an
                // AdditionalUriApproval callback admits the target (matches the legacy
                // executor's never-forward-cross-host rule).
                var headers = string.Equals(next.Host, current.Url.Host, StringComparison.OrdinalIgnoreCase)
                    ? current.Headers
                    : current.Headers
                        .Where(pair => !string.Equals(pair.Key, "Cookie", StringComparison.OrdinalIgnoreCase))
                        .ToArray();
                current = current with { Url = next, Headers = headers };
                continue;
            }

            return (response, null, current.Url, hop, false);
        }

        return (null, TransportErrors.SecurityViolation(
            NonEmptyString.From(PlainString.From(current.Url.AbsoluteUri)),
            NonEmptyString.From(PlainString.From("redirect cap exceeded"))), null, MaxRedirectHops + 1, false);
    }

    /// <summary>
    /// Detects WAF/bot-challenge responses arriving with HTTP 202, <c>cf-mitigated: challenge</c>,
    /// or Cloudflare's JS interstitial body (<c>"Just a moment..."</c> on 403/503/2xx).
    /// </summary>
    private static bool IsChallengeResponse(TransportSendResponse response)
    {
        var status = response.Status.Primitive.Value;
        if (status == 202
            || response.Header("cf-mitigated")?.Contains("challenge", StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }

        if (status is 503 or 403 or (>= 200 and < 300) && response.Body.Length is > 0 and <= 65_536)
        {
            var snippet = Encoding.UTF8.GetString(response.Body, 0, Math.Min(response.Body.Length, 4096));
            if (snippet.Contains("Just a moment...", StringComparison.OrdinalIgnoreCase)
                || snippet.Contains("Attention Required! | Cloudflare", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Maps a non-2xx <see cref="TransportSendResponse"/> to the <see cref="DomainError"/> whose
    /// <see cref="HttpFailurePolicy.ClassifyTransport"/> signal the decider consumes. WAF
    /// challenge markers (<c>cf-mitigated: challenge</c>, HTTP 202 interstitials, Cloudflare 503
    /// JS interstitials) produce the signals that drive mint-and-retry / Cffi escalation instead
    /// of a generic client error.
    /// </summary>
    private static DomainError ClassifyStatus(
        ISourceDescriptor descriptor,
        Uri finalUri,
        TransportSendResponse response,
        bool isChallenge)
    {
        var url = HttpUrl.From(PlainString.From(finalUri.AbsoluteUri));
        var site = descriptor.DisplayNameLatin;
        var status = response.Status;

        if (response.Header("cf-mitigated")?.Contains("challenge", StringComparison.OrdinalIgnoreCase) == true
            || (isChallenge && status.Primitive.Value != 202))
        {
            return TransportErrors.TlsOrWafBlocked(url, site);
        }

        return status.Primitive.Value switch
        {
            202 => HttpErrors.WafChallenge(url, status, site),
            404 => HttpErrors.NotFound(url),
            _ => HttpErrors.UnexpectedStatusCode(url, status, site),
        };
    }

    private async Task<TransportSendRequest> TryMintAsync(
        ISourceDescriptor descriptor,
        TransportSendRequest request,
        CancellationToken cancellationToken)
    {
        if (_wafTokenProvider is null)
        {
            return request;
        }

        // If a warm cookie was already sent and still challenged, evict it before minting so the
        // provider cannot hand back the same rejected token for the remainder of its TTL.
        if (HasCookieHeader(request))
        {
            _wafTokenProvider.Invalidate(descriptor);
        }

        var minted = await _wafTokenProvider.MintAsync(descriptor, request.Url, cancellationToken).ConfigureAwait(false);
        if (minted is null)
        {
            return request;
        }

        // Merge, never replace: the session cookie must survive a mint. The minted pair is a
        // "name=value" cookie fragment — any existing pair with the same name is dropped first so
        // a stale token cannot shadow the fresh one.
        var mintedName = minted.Split('=', 2)[0];
        var merged = request.Headers
            .Select(pair => string.Equals(pair.Key, "Cookie", StringComparison.OrdinalIgnoreCase) ? pair.Value : null)
            .Where(value => value is not null)
            .SelectMany(value => value!.Split(';')
                .Select(part => part.Trim())
                .Where(part => part.Length > 0
                    && !string.Equals(part.Split('=', 2)[0], mintedName, StringComparison.Ordinal)))
            .ToList();
        merged.Add(minted);
        var cookieHeader = string.Join("; ", merged);

        var headers = request.Headers
            .Where(pair => !string.Equals(pair.Key, "Cookie", StringComparison.OrdinalIgnoreCase))
            .Append(new KeyValuePair<string, string>("Cookie", cookieHeader))
            .ToArray();
        return request with { Headers = headers };
    }

    private async Task PersistOutcomeAsync(
        ISourceDescriptor descriptor,
        EffectiveTransportTier? winnerTier,
        TransportSignalKind signal,
        PlainBool probeSucceeded,
        CancellationToken cancellationToken)
    {
        if (_stateStore is null || descriptor.Transport.Tier != TransportTier.Auto)
        {
            return;
        }

        await _stateStore.RecordOutcomeAsync(
            descriptor.Id, winnerTier, signal, probeSucceeded, UtcInstant.From(_clock.GetUtcNow()), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<TransportAttemptOutcome> Finish(
        ISourceDescriptor descriptor,
        List<RungWitness> witnesses,
        DeadlineBudgetMs totalBudgetMs,
        int spentCost,
        LadderRuleId terminalRule,
        DomainError lastError,
        TransportSignalKind? lastSignal,
        TransportSendResponse? lastResponse,
        CancellationToken cancellationToken)
    {
        var audit = BuildAudit(null, terminalRule, witnesses, totalBudgetMs,
            SpentTransportCost.From(PlainInt.From(spentCost)));
        if (lastSignal is { } signal)
        {
            await PersistOutcomeAsync(descriptor, null, signal, PlainBool.False, cancellationToken).ConfigureAwait(false);
        }
        InteractionLogger.Mark(PlainString.From("TransportPipeline.Exhausted"), PlainString.From("W"),
            new { Source = descriptor.Id.ToString(), Rule = terminalRule.ToString() });
        return new TransportAttemptOutcome.Exhausted(audit, terminalRule, lastError, lastResponse);
    }

    private static TransportAuditTrail BuildAudit(
        EffectiveTransportTier? winner,
        LadderRuleId winningRule,
        List<RungWitness> witnesses,
        DeadlineBudgetMs totalBudgetMs,
        SpentTransportCost spentCost)
        => new(winner, winningRule, witnesses, totalBudgetMs, spentCost);

    private static RungWitness Witness(
        ITransportPlugin plugin,
        LadderRuleId ruleId,
        RungOutcomeKind outcome,
        TransportSignalKind? signal)
        => new(plugin.Tier, ruleId, outcome, signal, plugin.CostUnits);

    private static DomainError GuardError(LadderDecision decision, TransportSendRequest request) =>
        decision.Action == LadderActionKind.Abort && decision.RuleId.ToString() is { } id && id.StartsWith("budget.", StringComparison.Ordinal)
            ? TransportErrors.BudgetExhausted(decision.RuleId)
            : TransportErrors.SecurityViolation(
                NonEmptyString.From(PlainString.From(request.Url.AbsoluteUri)),
                NonEmptyString.From(PlainString.From($"Ladder guard '{decision.RuleId}' denied the attempt.")));

    private static DomainError MapTerminalError(
        ISourceDescriptor descriptor,
        TransportSignalKind signal,
        DomainError lastError,
        TransportSendRequest request) => signal switch
        {
            TransportSignalKind.SecurityViolation => TransportErrors.SecurityViolation(
                NonEmptyString.From(PlainString.From(request.Url.AbsoluteUri)),
                NonEmptyString.From(PlainString.From(lastError.InternalMessage.Value))),
            TransportSignalKind.TlsOrWafBlocked => TransportErrors.TlsOrWafBlocked(
                HttpUrl.From(PlainString.From(request.Url.AbsoluteUri)), descriptor.DisplayNameAr),
            _ => lastError,
        };

    private static EffectiveTransportTier? NextTier(IReadOnlyList<ITransportPlugin> rungs, int currentIndex) =>
        currentIndex + 1 < rungs.Count ? rungs[currentIndex + 1].Tier : null;

    private static void EmitEscalationMetric(
        ISourceDescriptor descriptor,
        EffectiveTransportTier fromTier,
        EffectiveTransportTier? toTier,
        TransportSignalKind? reason)
    {
        if (toTier is not { } next)
        {
            return;
        }

        EscalationCounter.Add(
            1,
            new KeyValuePair<string, object?>("source", descriptor.Id.ToString()),
            new KeyValuePair<string, object?>("from", fromTier.ToWire().Value),
            new KeyValuePair<string, object?>("to", next.ToWire().Value),
            new KeyValuePair<string, object?>("reason", reason?.ToWire().Value ?? "exhausted"));
    }

    private TimeSpan ComputeRetryDelay(TransportSendResponse? response, int attempt)
    {
        if (response?.Status.Primitive.Value == 503
            && RetryAfterParser.TryParseDelay(response.Header("Retry-After"), RetryDelayCap, out var hinted, _clock))
        {
            return hinted;
        }

        return RetryAfterParser.ComputeBackoff(
            NonNegativeInt.From(PlainInt.From(Math.Max(0, attempt))),
            RetryBaseDelay,
            RetryDelayCap,
            PlainDouble.From(RetryJitterFraction));
    }

    private void EmitOutcomeTelemetry(
        SourceId source,
        NonNegativeLong latencyMs,
        TransportSignalKind signal,
        TransportSendResponse? response)
    {
        if (_onOutcome is null)
        {
            return;
        }

        UtcInstant? retryAfterUntilUtc = null;
        if (response is not null
            && response.Status.Primitive.Value is 429 or 503
            && RetryAfterParser.TryParseDelay(response.Header("Retry-After"), TimeSpan.FromHours(1), out var retryDelay, _clock))
        {
            retryAfterUntilUtc = UtcInstant.From(_clock.GetUtcNow() + retryDelay);
        }

        var kind = _requestPolicies.GetCurrentRequestKind(source);
        _onOutcome(source, kind, latencyMs, signal, retryAfterUntilUtc);
    }

    private void RecordAttemptOutcome(SourceId source, bool isRetry)
    {
        var window = _retryBudgets.GetOrAdd(source, static _ => new RetryBudgetWindow());
        window.Record(isRetry);
    }

    private bool IsRetryBudgetAvailable(SourceId source) =>
        !_retryBudgets.TryGetValue(source, out var window) || window.IsAvailable();

    private sealed class RetryBudgetWindow
    {
        private readonly Lock _gate = new();
        private readonly Queue<bool> _recentOutcomes = new();
        private int _recentRetries;

        public void Record(bool isRetry)
        {
            lock (_gate)
            {
                if (_recentOutcomes.Count >= RetryBudgetWindowSize)
                {
                    if (_recentOutcomes.Dequeue())
                    {
                        _recentRetries--;
                    }
                }

                _recentOutcomes.Enqueue(isRetry);
                if (isRetry)
                {
                    _recentRetries++;
                }
            }
        }

        public bool IsAvailable()
        {
            lock (_gate)
            {
                return _recentOutcomes.Count < RetryBudgetMaxRetries || _recentRetries < RetryBudgetMaxRetries;
            }
        }
    }

    private static bool IsUriApproved(ISourceDescriptor descriptor, Uri uri, TransportSendOptions options) =>
        HttpUrl.TryFrom(PlainString.From(uri.AbsoluteUri), out var httpUrl)
        && (descriptor.IsSameSiteUrl(httpUrl).Value
            || options.AdditionalUriApproval?.Invoke(uri) == true);

    private static bool HasCookieHeader(TransportSendRequest request) =>
        HasNonEmptyHeader(request, "Cookie");

    private static bool HasNonEmptyHeader(TransportSendRequest request, string headerName) =>
        request.Headers.Any(pair =>
            string.Equals(pair.Key, headerName, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(pair.Value));

    private static bool IsHttps(Uri uri) =>
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static async Task<PlainBool> IsPublicDestinationCachedAsync(
        Uri uri,
        Dictionary<string, PlainBool> cache,
        CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(uri.Host, out var cached))
        {
            return cached;
        }

        var result = await IsPublicDestinationAsync(uri, cancellationToken).ConfigureAwait(false);
        cache[uri.Host] = result;
        return result;
    }

    private static async Task<PlainBool> IsPublicDestinationAsync(Uri uri, CancellationToken cancellationToken)
    {
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(uri.Host, cancellationToken).ConfigureAwait(false);
            return PlainBool.From(addresses.Length > 0
                && addresses.All(address => PublicNetworkPolicy.IsPublicAddress(address).Value));
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            return PlainBool.False;
        }
    }

    private const int DeadlineBudgetMsFloor = 100;
    private const int DeadlineBudgetMsCeiling = 120_000;
}
