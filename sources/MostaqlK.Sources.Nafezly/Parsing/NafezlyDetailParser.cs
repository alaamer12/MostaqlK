using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Primitives;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Nafezly.Parsing;

/// <summary>
/// Parses a nafezly project detail page into <see cref="ProjectDetails"/>. Order of operations only —
/// every shared heuristic lives in <c>Core/Parsing</c>, every nafezly fact arrives as
/// <see cref="NafezlyParseProfile"/>/<see cref="NafezlySelectors"/> data.
/// </summary>
/// <remarks>
/// Resolution precedence (A2 handoff + backend-ui-contract §7): the JSON-LD <c>JobPosting</c> block is
/// the PRIMARY structured source (title, skills CSV, workHours == days, datePosted); the بطاقة المشروع
/// label rows are the fallback for status / budget / proposals / publish; the generic
/// <see cref="FieldInferenceEngine"/> is the last tier for a fact neither structured source carried.
/// Fields the anonymous HTML does NOT expose (executor success count, numeric rating,
/// supervised flag) stay null — never guessed (capture-manifest §1.9-§1.11). Attachments ARE
/// public CDN links on the project card and are extracted module-locally (see
/// <see cref="ExtractAttachments"/>).
/// </remarks>
public static class NafezlyDetailParser
{
    private static ParseProfile Profile => NafezlyParseProfile.Profile;
    private static SelectorMap S => NafezlySelectors.Selectors;

    // Field key → its Arabic panel label(s), derived from the profile's LabelToField synonyms.
    private static readonly Dictionary<FieldKey, NonEmptyString[]> FieldToLabels =
        Profile.LabelToField
            .GroupBy(kv => kv.Value)
            .ToDictionary(g => g.Key, g => g.Select(kv => kv.Key).ToArray());

    private static readonly Regex GroupedIntRegex = new(@"\d{1,3}(?:[.,]\d{3})+|\d+", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex ControlCharRegex = new(@"[\r\n\t]+", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex DateSqueezeRegex = new(@"\s*-\s*", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex WorkspaceRegex = new(@"\s+", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    public static ProjectDetails Parse(SiteProjectId projectId, PlainString html, TimeProvider? clock = null)
    {
        if (html.IsNullOrWhiteSpace)
        {
            throw NafezlyParseErrors.EmptyHtml(NonEmptyString.From(PlainString.From(nameof(NafezlyDetailParser))));
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html.Value);
        var root = doc.DocumentNode;

        var jobPosting = TryGetJobPosting(root);

        // ---- structured label rows (بطاقة المشروع) + identifier-blind adjacency fallback. ----
        var metaCard = FindMetaCard(root);
        var structural = metaCard is not null
            ? HtmlStructureEngine.ExtractMetaFields(metaCard, Profile, S)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        var labelDriven = HtmlStructureEngine.LabelDrivenExtract(root, Profile.KnownLabels.Select(l => l.Value).ToArray());

        Dictionary<string, FieldInferenceResult>? inferenceResults = null;
        var fields = new Dictionary<FieldKey, FieldResolution>();
        var mismatches = new List<FieldMismatch>();

        foreach (var (field, labels) in FieldToLabels)
        {
            string? sVal = null;
            foreach (var label in labels)
            {
                var key = HtmlStructureEngine.NormalizeLabel(PlainString.From(label.Value)).Value;
                if (structural.TryGetValue(key, out var sv) || labelDriven.TryGetValue(key, out sv))
                {
                    sVal = sv;
                    break;
                }
            }

            var sOk = SanityOk(field, sVal);
            string? value;
            ExtractionPath source;
            double confidence;

            if (sOk)
            {
                value = sVal;
                source = ExtractionPath.Structural;
                confidence = 1.0;
            }
            else
            {
                inferenceResults ??= FieldInferenceEngine.InferFields(root, Profile.FieldProfiles);
                var infRes = inferenceResults.GetValueOrDefault(field.AsPlain().Value);
                value = infRes?.Value?.Value;
                confidence = infRes?.Confidence.Value ?? 0.0;
                source = value is not null ? ExtractionPath.Inference : ExtractionPath.Unknown;
            }

            if (inferenceResults is not null && sVal is not null)
            {
                var infVal = inferenceResults.GetValueOrDefault(field.AsPlain().Value)?.Value?.Value;
                if (infVal is not null && !ValuesAgree(sVal, infVal))
                {
                    mismatches.Add(new FieldMismatch(field, PlainString.From(sVal), PlainString.From(infVal)));
                    if (!sOk)
                    {
                        value = infVal;
                    }
                }
            }

            // Contractual fields (budget/status/duration) demand anchored provenance: a bare
            // inference hit can latch onto lookalike numbers elsewhere on the page (a related
            // service price, a bid amount, a rating) and fabricate a "budget". Treat an
            // inference-only resolution of a required field as absent so the contract gate
            // below marks the page Failed honestly instead of storing a guess.
            if (source == ExtractionPath.Inference && Profile.RequiredDetailFields.Contains(field))
            {
                value = null;
                source = ExtractionPath.Unknown;
                confidence = 0.0;
            }

            if (IsPlaceholder(value))
            {
                value = null;
            }

            fields[field] = new FieldResolution(
                value is null ? null : PlainString.From(value),
                source,
                UnitIntervalDouble.From(PlainDouble.From(Math.Clamp(confidence, 0.0, 1.0))));
        }

        // ---- title: JSON-LD primary → h1 → og:title → <title> (site suffix stripped). ----
        var ldTitle = GetString(jobPosting, "title");
        var title = FirstNonEmpty(
            ldTitle,
            ExtractH1(root),
            ExtractMetaContent(root, "//meta[@property='og:title' or @name='og:title']"),
            StripSiteSuffix(HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(
                root.SelectSingleNode("//title")?.InnerText ?? string.Empty))).Value)) ?? string.Empty;

        if (string.IsNullOrEmpty(title))
        {
            throw NafezlyParseErrors.MissingTitle(projectId);
        }

        // ---- skills: JSON-LD skills CSV primary → skill-anchor href shape fallback. ----
        var skills = ExtractSkills(jobPosting, root);

        // ---- description: JSON-LD description primary → densest body prose fallback. ----
        var description = FirstNonEmpty(
            GetString(jobPosting, "description"),
            DensestProse(root)) ?? string.Empty;

        // ---- duration (days): JSON-LD workHours (which is actually DAYS on nafezly) primary, and
        //      recorded as the provenance source when it wins. ----
        int? ldWorkHours = ParseIntSafe(GetString(jobPosting, "workHours"));
        int? deliveryDays = ldWorkHours ?? ParseLeadingInt(fields.GetValueOrDefault(FieldKey.Duration)?.Value?.Value);
        if (ldWorkHours is not null)
        {
            fields[FieldKey.Duration] = new FieldResolution(PlainString.From($"{ldWorkHours}"), ExtractionPath.JsonLd, UnitIntervalDouble.One);
        }

        // ---- budget: meta الميزانية (display string verbatim, e.g. "10 - 25 $"). ----
        var budget = fields.GetValueOrDefault(FieldKey.Budget)?.Value;

        // ---- state: meta حالة المشروع, scraped text verbatim (no colour → no retint). ----
        var projectStatus = fields.GetValueOrDefault(FieldKey.ProjectStatus)?.Value;

        // ---- proposals: deterministic offer-row count == عدد المتقدمين; else the label value. ----
        var offerCount = HtmlStructureEngine.SelectByClassContains(root, PlainString.From("div"), PlainString.From("offer-order")).Count();
        // The count and the identities come off the SAME root in the SAME pass, so the feed's
        // «عدد المتقدمين» and the bidder list can never become two truths about one page (asserted
        // equal by TestNafezlyBidderRows).
        var bidders = NafezlyBidderParser.Parse(root, projectId);
        var proposalLabelText = fields.GetValueOrDefault(FieldKey.ProposalCount)?.Value?.Value;
        int proposalNum;
        string proposalText;
        if (offerCount > 0)
        {
            proposalNum = offerCount;
            proposalText = $"{offerCount}{Profile.ProposalCountSuffix}";
            fields[FieldKey.ProposalCount] = new FieldResolution(PlainString.From(proposalText), ExtractionPath.Structural, UnitIntervalDouble.One);
        }
        else
        {
            var (n, t) = ArabicProposalParser.Parse(PlainString.From(proposalLabelText));
            proposalNum = n.Primitive.Value;
            proposalText = t.IsEmpty ? (proposalLabelText ?? string.Empty) : t.Value;
        }

        // ---- publish: relative text from the meta panel (JSON-LD datePosted has no relative form;
        //      the panel is the only display-shape source for "منذ …"). ----
        var publishedText = fields.GetValueOrDefault(FieldKey.PublishedDate)?.Value?.Value ?? string.Empty;
        var publishNumber = ArabicRelativeTime.ParseRelativeNumber(PlainString.From(publishedText));

        // ---- owner (poster): app-gated, so read the owner anchor text + avatar directly. ----
        var owner = ExtractOwner(root);
        var clientMeta = ExtractOwnerCountry(root) is { Length: > 0 } country
            ? ScrapedText.ClientMeta(PlainString.From(country))
            : null;

        // ---- executor (منفذ المشروع): present only on awarded projects; the name is the
        //      freelancer anchor in the بطاقة المشروع person block (capture-manifest §1.9). The
        //      success-count / rating / profile URL are app-gated → never read here (name only). ----
        var executorName = ExtractExecutorName(root);

        // Attachments ARE public on nafezly (live-verified 60254): the project card renders
        // thumbnail-nafezly anchors whose href is a direct public CDN object — no session
        // needed. The shared HtmlStructureEngine scanner stays neutralised for this source
        // (its data-file-type/bdi-badge signals don't match nafezly markup), so extraction
        // is module-local below.
        var attachments = ExtractAttachments(root, projectId);

        // Contract gate: بطاقة المشروع + JSON-LD JobPosting always carry status, budget and
        // duration on every nafezly project, and the owner anchor always carries a name. A
        // page that yields a title but misses a contractual fact is gated/app-shell or
        // drifted — Failed honestly, never Enriched-with-nulls and never retried into a
        // poisoned queue (returned as Ok so the summary is stored with the honest state).
        // Brand coercion is part of "resolved": a capture the Tier-2 brand refuses
        // (e.g. a bare float latched as the status) is absent, not a contractual fact.
        var budgetText = ScrapedText.Budget(budget);
        var projectStatusText = ScrapedText.ProjectStatus(projectStatus);
        bool HasResolved(FieldKey field)
        {
            if (field == FieldKey.Budget) return budgetText is not null;
            if (field == FieldKey.ProjectStatus) return projectStatusText is not null;
            return fields.TryGetValue(field, out var res)
                && res.Value is { } plain && !plain.IsNullOrWhiteSpace;
        }
        var missingRequired = Profile.RequiredDetailFields
            .Where(f => !HasResolved(f))
            .ToList();
        var status = missingRequired.Count == 0 && !owner.Name.IsNullOrWhiteSpace
            ? EnrichmentStatus.Enriched
            : EnrichmentStatus.Failed;
        var now = UtcTimestamp.Now(clock);

        return new ProjectDetails
        {
            ProjectId = projectId,
            Title = ProjectTitle.From(PlainString.From(title)),
            Url = default,
            Description = PlainString.From(description),
            Budget = budgetText,
            DeliveryDays = deliveryDays is > 0 ? DurationDays.From(PlainInt.From(deliveryDays.Value)) : null,
            ProjectStatus = projectStatusText,
            ClientMeta = clientMeta,
            PublishTimeNumber = publishNumber,
            PublishTimeText = PlainString.From(publishedText),
            ProposalCount = ProposalCount.From(PlainInt.From(Math.Max(0, proposalNum))),
            ProposalCountText = PlainString.From(proposalText),
            Skills = skills,
            Owner = owner,
            ExecutorName = ScrapedText.Person(PlainString.From(executorName)),
            Attachments = attachments,
            Bidders = [.. bidders],
            EnrichmentStatus = status,
            DiscoveredAt = now,
            // Only stamp EnrichedAt when enrichment truly succeeded (the feed sorts on it).
            EnrichedAt = status == EnrichmentStatus.Enriched ? now : null,
            FieldProvenance = fields,
            Mismatches = mismatches,
            Attributes = ScrapedAttributeValueFactory.FromFieldProvenance(fields)
                .Concat(ScrapedAttributeValueFactory.FromMetaTags(ExtractMetaTags(root)))
                .ToList(),
        };
    }

    private static NonEmptyString? ToNonEmpty(PlainString? value) =>
        value is { } plain && NonEmptyString.TryFrom(plain, out var nonEmpty) ? nonEmpty : null;

    // ----------------------------------------------------------------- JSON-LD

    /// <summary>
    /// Finds the <c>JobPosting</c> object among the page's <c>application/ld+json</c> script blocks.
    /// nafezly's LD carries literal newlines inside string values (e.g. <c>datePosted</c>), which a
    /// strict JSON reader rejects, so the block text is control-char-sanitised first; a per-field
    /// regex fallback covers a page whose LD is malformed beyond that.
    /// </summary>
    private static JsonElement? TryGetJobPosting(HtmlNode root)
    {
        var ldScripts = (root.SelectNodes("//script[@type='application/ld+json']") ?? Enumerable.Empty<HtmlNode>())
            .Select(script => script.InnerText);
        foreach (var raw in ldScripts)
        {
            if (raw is null || raw.IndexOf("JobPosting", StringComparison.Ordinal) < 0)
            {
                continue;
            }

            var sanitized = ControlCharRegex.Replace(raw, " ");
            try
            {
                using var parsed = JsonDocument.Parse(sanitized);
                var found = FindJobPosting(parsed.RootElement);
                if (found is not null)
                {
                    return found.Value.Clone();
                }
            }
            catch (JsonException)
            {
                // Leave this block; the regex fallback in GetString/ParseIntSafe still applies per field.
            }
        }

        return null;
    }

    private static JsonElement? FindJobPosting(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                if (TryGetStringProperty(element, "@type", out var type) && string.Equals(type, "JobPosting", StringComparison.Ordinal))
                {
                    return element;
                }
                foreach (var prop in element.EnumerateObject())
                {
                    var nested = FindJobPosting(prop.Value);
                    if (nested is not null)
                    {
                        return nested;
                    }
                }
                return null;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    var nested = FindJobPosting(item);
                    if (nested is not null)
                    {
                        return nested;
                    }
                }
                return null;
            default:
                return null;
        }
    }

    private static string? GetString(JsonElement? jobPosting, string field)
    {
        if (jobPosting is not null && jobPosting.Value.ValueKind == JsonValueKind.Object
            && jobPosting.Value.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString();
            return string.IsNullOrWhiteSpace(text) ? null : WorkspaceRegex.Replace(text, " ").Trim();
        }
        return null;
    }

    private static bool TryGetStringProperty(JsonElement obj, string name, out string value)
    {
        if (obj.TryGetProperty(name, out var el))
        {
            if (el.ValueKind == JsonValueKind.String)
            {
                value = el.GetString() ?? string.Empty;
                return true;
            }
            if (el.ValueKind == JsonValueKind.Array && el.GetArrayLength() > 0)
            {
                value = el[0].GetString() ?? string.Empty;
                return true;
            }
        }
        value = string.Empty;
        return false;
    }

    // ----------------------------------------------------------------- structured meta card

    /// <summary>
    /// Locates the بطاقة المشروع fact panel by climbing from its header to the nearest ancestor that
    /// actually contains the meta rows, so <see cref="HtmlStructureEngine.ExtractMetaFields"/> is
    /// scoped to just that card (nafezly reuses the generic box class all over the page).
    /// </summary>
    private static HtmlNode? FindMetaCard(HtmlNode root)
    {
        foreach (var ancestor in HtmlStructureEngine.FindLabelElements(root, PlainString.From("بطاقة المشروع"))
                     .Select(header => header.ParentNode))
        {
            var node = ancestor;
            while (node is not null && node.NodeType == HtmlNodeType.Element)
            {
                var text = node.InnerText;
                if (text.Contains("الميزانية", StringComparison.Ordinal)
                    && text.Contains("عدد المتقدمين", StringComparison.Ordinal))
                {
                    return node;
                }
                node = node.ParentNode;
            }
        }
        return null;
    }

    // ----------------------------------------------------------------- field extraction

    private static List<ProjectSkill> ExtractSkills(JsonElement? jobPosting, HtmlNode root)
    {
        var result = new List<ProjectSkill>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Primary: JSON-LD skills CSV.
        var csv = GetString(jobPosting, "skills");
        if (!string.IsNullOrWhiteSpace(csv))
        {
            foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var name = HtmlStructureEngine.Normalize(PlainString.From(part)).Value;
                if (name.Length > 0 && seen.Add(name))
                {
                    result.Add(new ProjectSkill { Name = SkillName.From(PlainString.From(name)), Url = null });
                }
            }
            if (result.Count > 0)
            {
                return result;
            }
        }

        // Fallback: skill-taxonomy anchors (a[href*="/projects/skill/"]), label = text after the tag icon.
        foreach (var a in root.SelectNodes("//a[@href]") ?? Enumerable.Empty<HtmlNode>())
        {
            var href = a.GetAttributeValue("href", string.Empty);
            if (!S.SkillHrefSubstrings.Any(fragment => href.Contains(fragment.Value, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            var name = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(a.InnerText))).Value;
            if (name.Length is > 0 and <= 60 && seen.Add(name))
            {
                result.Add(new ProjectSkill { Name = SkillName.From(PlainString.From(name)), Url = ResolveSkillUrl(href) });
            }
        }
        return result;
    }

    private static HttpUrl? ResolveSkillUrl(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return null;
        }

        var trimmed = href.Trim();
        if (HttpUrl.TryFrom(PlainString.From(trimmed), out var absolute))
        {
            return absolute;
        }

        return trimmed.StartsWith('/')
            ? NafezlySource.Instance.BuildAbsoluteUrl(PlainString.From(trimmed))
            : null;
    }

    private static Owner ExtractOwner(HtmlNode root)
    {
        var owner = new Owner
        {
            Source = NafezlySource.Instance.Id,
            Name = PlainString.Empty,
        };

        // Every person anchor is a js-profile-app-gate button; the poster carries data-profile-role="owner".
        var ownerAnchor = root.SelectSingleNode("//a[contains(@class, 'js-profile-app-gate')][@data-profile-role='owner']")
                          ?? root.SelectSingleNode("//a[@data-profile-role='owner']");
        if (ownerAnchor is null)
        {
            return owner;
        }

        var name = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(ownerAnchor.InnerText))).Value;
        // The avatar <img alt> mirrors the name; prefer the anchor's own text, fall back to alt.
        if (string.IsNullOrEmpty(name))
        {
            name = string.Equals(ownerAnchor.GetAttributeValue("aria-label", string.Empty), "user", StringComparison.Ordinal)
                ? FindNearbyAvatarAlt(ownerAnchor)
                : string.Empty;
        }
        if (string.IsNullOrEmpty(name))
        {
            name = FindNearbyAvatarAlt(ownerAnchor);
        }

        owner.Name = PlainString.From(name);
        // Profile URLs do not exist in anonymous HTML (href="javascript:void(0)") → null, not guessed.
        owner.ProfileUrl = null;
        var avatarUrl = FindNearbyAvatarUrl(ownerAnchor);
        owner.AvatarUrl = avatarUrl is not null && HttpUrl.TryFrom(PlainString.From(avatarUrl), out var parsedAvatar)
            ? parsedAvatar
            : null;
        // No numeric owner id is exposed anonymously → a stable hash of the name keeps the row keyed.
        var rawOwnerId = name.Length > 0 ? StableHash(name) : 0;
        owner.OwnerId = OwnerId.TryFrom(PlainLong.From(rawOwnerId), out var parsedOwnerId) ? parsedOwnerId : default;
        // rating / completed-projects-count are app-gated → stay null.
        return owner;
    }

    /// <summary>
    /// The owner's country — the text beside the fa-map-marker-alt icon in the owner person
    /// block («مصر» under «صاحب المشروع»; capture-manifest §1.9 person sub-lines). The search
    /// is scoped to the person-row block that follows the «صاحب المشروع» label and contains
    /// the owner anchors — the same shape <see cref="ExtractExecutorName"/> uses for
    /// «منفذ المشروع» — so the executor's own country line can never leak into client_meta.
    /// Null when the label, row, or marker line is absent.
    /// </summary>
    private static string? ExtractOwnerCountry(HtmlNode root)
    {
        foreach (var label in HtmlStructureEngine.FindLabelElements(root, PlainString.From("صاحب المشروع")))
        {
            var sibling = label.ParentNode?.NextSibling;
            while (sibling is not null)
            {
                // The owner person row is the first following block carrying owner anchors;
                // once found, a missing marker means this owner has no country line — do not
                // keep scanning into the executor block.
                if (sibling.SelectSingleNode(".//a[@data-profile-role='owner']") is null)
                {
                    sibling = sibling.NextSibling;
                    continue;
                }

                var marker = sibling.SelectSingleNode(".//span[contains(@class,'fa-map-marker-alt')]");
                if (marker?.ParentNode is not { } wrapper)
                {
                    return null;
                }

                var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(wrapper.InnerText))).Value;
                return text.Length is > 0 and <= 60 && !string.IsNullOrWhiteSpace(text) ? text : null;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the awarded freelancer's name (منفذ المشروع) from the بطاقة المشروع person block. The
    /// label sits in its own <c>col-12</c> wrapper and the person row is the following sibling block,
    /// so the freelancer anchors are located inside that row — deliberately NOT the (far more numerous)
    /// <c>data-profile-role="freelancer"</c> offer-submitter anchors, which live earlier in the page in
    /// <c>#project-load-offers</c>. Open projects carry no <c>منفذ المشروع</c> block at all (capture-
    /// manifest §1.9) → the method returns <c>null</c> and the executor row is simply absent. Name only:
    /// the success-count / rating / profile URL are app-gated and never present in anonymous HTML.
    /// </summary>
    private static string? ExtractExecutorName(HtmlNode root)
    {
        foreach (var label in HtmlStructureEngine.FindLabelElements(root, PlainString.From("منفذ المشروع")))
        {
            // The label's own wrapper (col-12) is followed by the person-row block holding the anchor.
            var sibling = label.ParentNode?.NextSibling;
            while (sibling is not null)
            {
                var anchors = sibling.SelectSingleNode(".//a[@data-profile-role='freelancer']");
                if (anchors is not null)
                {
                    break;
                }

                sibling = sibling.NextSibling;
            }

            var row = sibling;
            if (row is null)
            {
                continue;
            }

            // Prefer the anchor whose own text is the name; fall back to the avatar <img alt> (mirrors
            // the owner path) when the text anchor is empty.
            foreach (var anchor in row.SelectNodes(".//a[@data-profile-role='freelancer']") ?? Enumerable.Empty<HtmlNode>())
            {
                var name = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(anchor.InnerText))).Value;
                if (name.Length > 0)
                {
                    return name;
                }
            }

            foreach (var anchor in row.SelectNodes(".//a[@data-profile-role='freelancer']") ?? Enumerable.Empty<HtmlNode>())
            {
                var alt = FindNearbyAvatarAlt(anchor);
                if (alt.Length > 0)
                {
                    return alt;
                }
            }
        }

        return null;
    }

    private static string FindNearbyAvatarAlt(HtmlNode anchor)
    {
        var scope = anchor.ParentNode;
        var img = scope?.SelectSingleNode(".//img") ?? anchor.SelectSingleNode(".//ancestor::div[1]//img");
        return img is null ? string.Empty : HtmlStructureEngine.Normalize(PlainString.From(img.GetAttributeValue("alt", string.Empty))).Value;
    }

    private static string? FindNearbyAvatarUrl(HtmlNode anchor)
    {
        var scope = anchor.ParentNode;
        var img = scope?.SelectSingleNode(".//img")
                  ?? anchor.SelectSingleNode(".//img")
                  ?? anchor.SelectSingleNode(".//ancestor::div[1]//img");
        var src = img?.GetAttributeValue("src", string.Empty);
        return string.IsNullOrEmpty(src) ? null : src;
    }

    private static readonly Regex AttachmentFilenameExtRegex = new(@"\.(?<ext>[A-Za-z0-9]{2,5})$", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Nafezly renders project attachments as <c>thumbnail-nafezly</c> anchors whose href is a
    /// direct public CDN object (<c>…/uploads/projects/{uid}_{hash}_{name}</c>) — no session
    /// needed (live-verified on project 60254). The filename sits in the anchor's
    /// <c>direction: ltr</c> span and a sibling <c>font-small</c> span carries the size chip
    /// («0M»). Anchors are scoped to the <c>/uploads/projects/</c> CDN path so the same widget
    /// class reused by proposals/messages can never leak in.
    /// </summary>
    private static List<Asset> ExtractAttachments(HtmlNode root, SiteProjectId projectId)
    {
        var result = new List<Asset>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var link in root.SelectNodes("//a[contains(@class,'thumbnail-nafezly')]") ?? Enumerable.Empty<HtmlNode>())
        {
            var href = link.GetAttributeValue("href", string.Empty).Trim();
            if (href.Length == 0
                || !href.Contains("/uploads/projects/", StringComparison.Ordinal)
                || !seen.Add(href))
            {
                continue;
            }

            var nameNode = link.SelectSingleNode(".//span[contains(@style,'ltr')]");
            var fileName = nameNode is null
                ? string.Empty
                : HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(nameNode.InnerText))).Value;
            if (fileName.Length == 0)
            {
                continue;
            }

            // Size chip = the first font-small sibling whose text is non-empty; the filename
            // span is skipped by its ltr style and the download-icon wrapper has no text.
            string? sizeText = null;
            foreach (var span in link.SelectNodes(".//span[contains(@class,'font-small')]") ?? Enumerable.Empty<HtmlNode>())
            {
                if (span.Attributes["style"]?.Value?.Contains("ltr", StringComparison.Ordinal) == true)
                {
                    continue;
                }
                var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(span.InnerText))).Value;
                if (text.Length > 0)
                {
                    sizeText = text;
                    break;
                }
            }

            FileExtension? extension = null;
            var extMatch = AttachmentFilenameExtRegex.Match(fileName);
            if (extMatch.Success
                && FileExtension.TryFrom(PlainString.From(extMatch.Groups["ext"].Value.ToLowerInvariant()), out var parsedExt)
                && Profile.KnownFileExtensions.Contains(parsedExt))
            {
                extension = parsedExt;
            }

            var requiresAuth = Profile.AttachmentAuthUrlSubstrings.Any(f => href.Contains(f.Value, StringComparison.Ordinal));
            result.Add(new Asset
            {
                ProjectId = projectId,
                FileName = PlainString.From(fileName),
                Url = !requiresAuth && HttpUrl.TryFrom(PlainString.From(href), out var assetUrl) ? assetUrl : null,
                RawUrl = NonEmptyString.TryFrom(PlainString.From(href), out var rawUrl) ? rawUrl : null,
                RequiresAuth = PlainBool.From(requiresAuth),
                SizeText = sizeText is not null && NonEmptyString.TryFrom(PlainString.From(sizeText), out var st) ? st : null,
                Extension = extension,
            });
        }
        return result;
    }

    private static string ExtractH1(HtmlNode root)
    {
        var h1 = root.SelectSingleNode("//h1");
        return h1 is null ? string.Empty : StripSiteSuffix(HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(h1.InnerText))).Value);
    }

    private static IEnumerable<(string Key, string? Content)> ExtractMetaTags(HtmlNode root)
    {
        var nodes = root.SelectNodes("//meta[@content]");
        if (nodes is null)
        {
            yield break;
        }

        foreach (var node in nodes)
        {
            var key = node.GetAttributeValue("property", string.Empty);
            if (key.Length == 0)
            {
                key = node.GetAttributeValue("name", string.Empty);
            }

            yield return (key, node.GetAttributeValue("content", string.Empty));
        }
    }

    private static string ExtractMetaContent(HtmlNode root, string xpath)
    {
        var meta = root.SelectSingleNode(xpath);
        return HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(meta?.GetAttributeValue("content", string.Empty) ?? string.Empty))).Value;
    }

    private static string StripSiteSuffix(string title)
    {
        foreach (var sepValue in Profile.TitleSuffixSeparators.Select(sep => sep.Value))
        {
            var idx = title.LastIndexOf(sepValue, StringComparison.Ordinal);
            if (idx > 0)
            {
                var suffix = title[(idx + sepValue.Length)..];
                if (Profile.TitleSiteKeywords.Any(k => suffix.Contains(k.Value, StringComparison.OrdinalIgnoreCase)))
                {
                    title = title[..idx].Trim();
                }
            }
        }
        foreach (var keyword in Profile.TitleSiteKeywords.Where(k => title.EndsWith(k.Value, StringComparison.OrdinalIgnoreCase)))
        {
            title = title[..^keyword.Value.Length].Trim();
        }
        return title;
    }

    private static string DensestProse(HtmlNode root)
    {
        HtmlNode? best = null;
        var bestLength = 200;
        foreach (var node in root.SelectNodes("//div|//article|//section") ?? Enumerable.Empty<HtmlNode>())
        {
            if (node.SelectNodes("./div|./article|./section")?.Count > 2)
            {
                continue;
            }
            var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(node.InnerText))).Value;
            if (text.Length > bestLength)
            {
                best = node;
                bestLength = text.Length;
            }
        }
        return best is null ? string.Empty : HtmlStructureEngine.NormalizeMultiline(best).Value;
    }

    // ----------------------------------------------------------------- sanity / numeric helpers

    private static bool SanityOk(FieldKey field, string? value)
    {
        if (value is null)
        {
            return false;
        }
        var v = value.Trim();
        if (v.Length == 0)
        {
            return false;
        }
        if (IsPlaceholder(v))
        {
            return true;
        }
        if (Profile.NumericFields.Contains(field))
        {
            return TextNormalization.ToAsciiDigits(PlainString.From(v)).Value.Any(char.IsAsciiDigit);
        }
        return true;
    }

    private static bool IsPlaceholder(string? value) =>
        value is not null && Profile.NotCalculatedMarkers.Any(m => value.Contains(m.Value));

    private static bool ValuesAgree(string? a, string? b)
    {
        if (a is null || b is null)
        {
            return true;
        }
        var an = a.Trim();
        var bn = b.Trim();
        return string.Equals(an, bn, StringComparison.Ordinal) || bn.Contains(an, StringComparison.Ordinal) || an.Contains(bn, StringComparison.Ordinal);
    }

    private static int? ParseLeadingInt(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }
        var ascii = HtmlStructureEngine.ToAsciiDigits(PlainString.From(text)).Value;
        var match = GroupedIntRegex.Match(ascii);
        if (!match.Success)
        {
            return null;
        }
        var digits = match.Value.Replace(",", string.Empty).Replace(".", string.Empty);
        return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static int? ParseIntSafe(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        var ascii = HtmlStructureEngine.ToAsciiDigits(PlainString.From(text)).Value.Trim();
        return int.TryParse(ascii, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : ParseLeadingInt(ascii);
    }

    private static long StableHash(string s)
    {
        long hash = 17;
        foreach (var c in s)
        {
            hash = hash * 31 + c;
        }

        // Math.Abs(long.MinValue) stays negative and an unbounded fold would leave Nafezly's
        // declared internal id window, so mask into that window; ids must fit its band capacity.
        return hash & (NafezlySource.OwnerIdSpace - 1);
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        return values.FirstOrDefault(static v => !string.IsNullOrWhiteSpace(v));
    }
}
