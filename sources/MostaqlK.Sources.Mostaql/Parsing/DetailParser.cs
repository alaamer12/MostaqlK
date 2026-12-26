using HtmlAgilityPack;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Primitives;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql.Parsing;

/// <summary>
/// Parses a Mostaql project detail page HTML into a fully populated <see cref="ProjectDetails"/>.
/// Mirrors pipeline.py's <c>parse_project()</c> combinator (see
/// .repertoire/progress/python/parser/scratch/pipeline.py): per meta-row field, prefer the
/// structural (class/id) value when it passes a sanity check, otherwise fall back to
/// <see cref="FieldInferenceEngine"/>, cross-validate whenever both are available, and enforce the
/// nullable-by-design rules for the "completed only" fields. Title/skills/description/
/// attachments stay structural-only, exactly as in pipeline.py.
/// After the A1 generalization this file is only the ORDER OF OPERATIONS: every heuristic runs
/// in <c>Core/Parsing</c>, every Mostaql fact (labels, statuses, markers, selectors) arrives as
/// <see cref="MostaqlParseProfile"/>/<see cref="MostaqlSelectors"/> data.
/// </summary>
public static class DetailParser
{
    private static ParseProfile Profile => MostaqlParseProfile.Profile;
    private static SelectorMap S => MostaqlSelectors.Selectors;

    // Some fields have more than one Arabic label synonym on the page (e.g. proposal_count is
    // labeled "عدد العروض" on some layouts and "عدد المقترحات" on others). The label-presence
    // check must accept ANY of a field's known labels, not just the first one that happened to
    // be grouped, otherwise a page using the other synonym gets wrongly
    // treated as "label absent".
    private static readonly Dictionary<FieldKey, NonEmptyString[]> FieldToLabels =
        Profile.LabelToField
            .GroupBy(kv => kv.Value)
            .ToDictionary(group => group.Key, group => group.Select(kv => kv.Key).ToArray());

    // Mirrors analyzer.NOT_CALCULATED_MARKERS used by pipeline.py's _is_placeholder/_sanity_ok.

    public static ProjectDetails Parse(SiteProjectId projectId, PlainString html, TimeProvider? clock = null)
    {
        if (html.IsNullOrWhiteSpace)
        {
            throw ParseErrors.EmptyHtml(NonEmptyString.From(PlainString.From(nameof(DetailParser))));
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html.Value);
        var root = doc.DocumentNode;

        var title = ExtractTitle(root);
        if (string.IsNullOrEmpty(title))
        {
            throw ParseErrors.MissingTitle(projectId);
        }

        var description = ExtractDescription(root);
        var skills = ExtractSkills(root);

        // ---- structural-first / inference-fallback combinator per label/field. ----
        var structural = HtmlStructureEngine.ExtractMetaFields(root, Profile, S);
        var labelDriven = HtmlStructureEngine.LabelDrivenExtract(root, Profile.KnownLabels.Select(l => l.Value).ToArray());

        Dictionary<string, FieldInferenceResult>? inferenceResults = null; // computed lazily, once per page.
        var fields = new Dictionary<FieldKey, FieldResolution>();
        var mismatches = new List<FieldMismatch>();

        foreach (var (field, labels) in FieldToLabels)
        {
            // Prefer the structural extraction across known synonym labels, falling back
            // to the label-driven DOM adjacency heuristic.
            string? sVal = null;
            foreach (var label in labels)
            {
                var labelKey = HtmlStructureEngine.NormalizeLabel(PlainString.From(label.Value)).Value;
                if (structural.TryGetValue(labelKey, out var sv) || labelDriven.TryGetValue(labelKey, out sv))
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

            // Cross-validate even when the structural fast path was trusted, as long as
            // inference has already been computed (cheap - it runs once for the whole page).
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

        // Enforce nullable-by-design completed-only fields and label-presence validation.
        // (1) If the field's Arabic label text is not literally present anywhere on the page,
        // an inference-sourced value has nothing genuine to latch onto - force null.
        // Compared through NormalizeLabel so an orthographic variant of the label on the page
        // (trailing colon, diacritics, alef/ya spelling) still counts as "the label is present".
        var pageText = HtmlStructureEngine.NormalizeLabel(PlainString.From(HtmlEntity.DeEntitize(root.InnerText))).Value;
        foreach (var f in Profile.CompletedOnlyFields)
        {
            if (fields.TryGetValue(f, out var res) && res.Source == ExtractionPath.Inference)
            {
                var labels = FieldToLabels.GetValueOrDefault(f)?.Select(l => HtmlStructureEngine.NormalizeLabel(PlainString.From(l.Value)).Value).ToArray() ?? [];
                if (labels.Length > 0 && !labels.Any(l => pageText.Contains(l, StringComparison.Ordinal)))
                {
                    fields[f] = new FieldResolution(null, ExtractionPath.Unknown, UnitIntervalDouble.Zero);
                }
            }
        }

        // Real Mostaql project detail pages (as of this writing) never render an "عدد العروض"/
        // "عدد المقترحات" label anywhere in the DOM - the count only exists implicitly as the
        // number of bid rows under the "العروض المقدمة" (submitted proposals) panel. Because
        // that label text genuinely isn't present, ANY text-based resolution for this field -
        // structural (e.g. a selector coincidentally grabbing an unrelated rating-stars "5.0"
        // value) or inferred (guessing from unrelated numbers/years/ratings) - is untrustworthy.
        // So proposal_count always prefers the deterministic DOM fact (actual bid rows counted),
        // and only keeps a text-derived value when the real label genuinely is present on the
        // page and there are no bid rows to count (future-proofing against a layout that does
        // add an explicit counter).
        var proposalLabels = FieldToLabels.GetValueOrDefault(FieldKey.ProposalCount)?.Select(l => HtmlStructureEngine.NormalizeLabel(PlainString.From(l.Value)).Value).ToArray()
            ?? [];
        var proposalLabelPresent = proposalLabels.Any(l => pageText.Contains(l, StringComparison.Ordinal));
        var bidCount = CountBidItems(root);
        if (bidCount > 0)
        {
            fields[FieldKey.ProposalCount] = new FieldResolution(
                PlainString.From($"{bidCount}{Profile.ProposalCountSuffix}"),
                ExtractionPath.Structural,
                UnitIntervalDouble.One);
        }
        else if (!proposalLabelPresent)
        {
            fields[FieldKey.ProposalCount] = new FieldResolution(null, ExtractionPath.Unknown, UnitIntervalDouble.Zero);
        }

        // (2) Regardless of (1), these fields are only meaningful when the project is
        // actually completed.
        var completedProjectsField = FieldKey.From(PlainString.From("completed_projects_count"));
        var statusValue = fields.GetValueOrDefault(FieldKey.ProjectStatus)?.Value?.Value;
        if (statusValue is null || !statusValue.Contains(Profile.CompletedStatusText.Value, StringComparison.Ordinal))
        {
            foreach (var f in Profile.CompletedOnlyFields)
            {
                if (f != completedProjectsField && fields.TryGetValue(f, out var res))
                {
                    fields[f] = res with { Value = null };
                }
            }
        }

        // «يتجدد كل» (renewal period) replaces «مدة التنفيذ» on recurring contracts by site
        // design — the contract gate below exempts Duration when this label is present.
        // Inference-sourced durations are already downgraded to absent for required fields,
        // so no separate mis-latch guard is needed here.
        bool LabelPresent(FieldKey field) =>
            FieldToLabels.GetValueOrDefault(field)?.Select(l => HtmlStructureEngine.NormalizeLabel(PlainString.From(l.Value)).Value)
                .Any(l => pageText.Contains(l, StringComparison.Ordinal)) == true;

        var rawOwnerId = ExtractOwnerId(root);
        var ownerProfileUrl = ExtractOwnerProfileUrl(root);
        var owner = new Owner
        {
            OwnerId = OwnerId.TryFrom(PlainLong.From(rawOwnerId), out var parsedOwnerId) ? parsedOwnerId : default,
            Name = PlainString.From(ExtractOwnerName(root, labelDriven) ?? string.Empty),
            ProfileUrl = ownerProfileUrl is not null && HttpUrl.TryFrom(PlainString.From(ownerProfileUrl), out var parsedOwnerUrl)
                ? parsedOwnerUrl
                : null,
            HiringRatePercent = ParsePercent(fields.GetValueOrDefault(FieldKey.HireRate)?.Value?.Value) is { } hr
                && PercentageDecimal.TryFrom(PlainDecimal.From(hr), out var hrPct)
                ? hrPct
                : null,
            CompletedProjectsCount = ParseLeadingNonNegativeInt(fields.GetValueOrDefault(completedProjectsField)?.Value?.Value),
            RegisteredAt = ToNonEmpty(fields.GetValueOrDefault(FieldKey.RegistrationDate)?.Value),
            OpenProjectsCount = ParseLeadingNonNegativeInt(fields.GetValueOrDefault(FieldKey.OpenProjectsCount)?.Value?.Value),
            InProgressProjectsCount = ParseLeadingNonNegativeInt(fields.GetValueOrDefault(FieldKey.InProgressCount)?.Value?.Value),
            OngoingCommunicationsCount = ParseLeadingNonNegativeInt(fields.GetValueOrDefault(FieldKey.OngoingConversations)?.Value?.Value),
        };

        var clientMeta = ExtractOwnerProfession(root) is { Length: > 0 } profession
            ? ScrapedText.ClientMeta(PlainString.From(profession))
            : null;

        var attachmentCandidates = HtmlStructureEngine.ExtractAttachments(root, Profile, S);
        var attachments = attachmentCandidates.Select(a => new Asset
        {
            ProjectId = projectId,
            FileName = PlainString.From(a.Filename),
            Url = a.Url is not null && HttpUrl.TryFrom(PlainString.From(a.Url), out var assetUrl) ? assetUrl : null,
            Extension = a.Extension is not null && FileExtension.TryFrom(PlainString.From(a.Extension), out var ext) ? ext : null,
            RawUrl = a.RawUrl is not null && NonEmptyString.TryFrom(PlainString.From(a.RawUrl), out var rawUrl) ? rawUrl : null,
            RequiresAuth = PlainBool.From(a.RequiresAuth),
            SizeText = a.SizeText is not null && NonEmptyString.TryFrom(PlainString.From(a.SizeText), out var sizeText) ? sizeText : null,
        }).ToList();

        var publishedDateText = fields.GetValueOrDefault(FieldKey.PublishedDate)?.Value;
        var publishTimeNumber = ArabicRelativeTime.ParseRelativeNumber(publishedDateText);
        var proposalText = fields.GetValueOrDefault(FieldKey.ProposalCount)?.Value;
        var (proposalCount, originalProposalText) = ArabicProposalParser.Parse(proposalText);
        var deliveryDays = ParseLeadingInt(fields.GetValueOrDefault(FieldKey.Duration)?.Value?.Value);
        var canonicalUrl = ExtractCanonicalUrl(root);
        var now = UtcTimestamp.Now(clock);

        // Contract gate: the detail card always renders «الميزانية», «حالة المشروع» and (on
        // one-off projects) «مدة التنفيذ», plus the «صاحب المشروع» owner block. A page that
        // yields a title but leaves a contractual row unresolved is gated, truncated or
        // drifted — mark it Failed honestly instead of Enriched-with-nulls. Duration is
        // exempt only when the recurring-contract «يتجدد كل» label is present (that row
        // replaces مدة التنفيذ by site design); owner name counts as a required fact too.
        // Brand coercion is part of "resolved": a capture the Tier-2 brand refuses
        // (e.g. a bare float latched as the status) is absent, not a contractual fact.
        var budgetText = ScrapedText.Budget(fields.GetValueOrDefault(FieldKey.Budget)?.Value);
        var projectStatusText = ScrapedText.ProjectStatus(fields.GetValueOrDefault(FieldKey.ProjectStatus)?.Value);
        bool HasResolved(FieldKey field)
        {
            if (field == FieldKey.Budget) return budgetText is not null;
            if (field == FieldKey.ProjectStatus) return projectStatusText is not null;
            return fields.TryGetValue(field, out var res)
                && res.Value is { } plain && !plain.IsNullOrWhiteSpace;
        }
        var missingRequired = Profile.RequiredDetailFields
            .Where(f => !(f == FieldKey.Duration && LabelPresent(FieldKey.RenewalPeriod)))
            .Where(f => !HasResolved(f))
            .ToList();
        var enrichmentStatus = missingRequired.Count > 0 || owner.Name.IsNullOrWhiteSpace
            ? EnrichmentStatus.Failed
            : EnrichmentStatus.Enriched;

        return new ProjectDetails
        {
            ProjectId = projectId,
            Title = ProjectTitle.From(PlainString.From(title)),
            Url = ProjectUrl.TryFrom(PlainString.From(canonicalUrl), out var parsedCanonicalUrl) ? parsedCanonicalUrl : default,
            Description = PlainString.From(description),
            Budget = budgetText,
            ProjectType = ScrapedText.ProjectType(fields.GetValueOrDefault(FieldKey.ProjectType)?.Value),
            RenewalPeriod = ScrapedText.RenewalPeriod(fields.GetValueOrDefault(FieldKey.RenewalPeriod)?.Value),
            DeliveryDays = deliveryDays is > 0 ? DurationDays.From(PlainInt.From(deliveryDays.Value)) : null,
            ProjectStatus = projectStatusText,
            ClientMeta = clientMeta,
            PublishTimeNumber = publishTimeNumber,
            PublishTimeText = publishedDateText ?? PlainString.Empty,
            ProposalCount = proposalCount,
            ProposalCountText = originalProposalText,
            Skills = skills,
            Owner = owner,
            Attachments = attachments,
            EnrichmentStatus = enrichmentStatus,
            DiscoveredAt = now,
            EnrichedAt = enrichmentStatus == EnrichmentStatus.Enriched ? now : null,
            FieldProvenance = fields,
            Mismatches = mismatches,
            Attributes = ScrapedAttributeValueFactory.FromFieldProvenance(fields)
                .Concat(ScrapedAttributeValueFactory.FromMetaTags(ExtractMetaTags(root)))
                .ToList(),
        };
    }

    private static NonEmptyString? ToNonEmpty(PlainString? value) =>
        value is { } plain && NonEmptyString.TryFrom(plain, out var nonEmpty) ? nonEmpty : null;

    private static NonNegativeInt? ParseLeadingNonNegativeInt(string? text) =>
        ParseLeadingInt(text) is { } parsed && NonNegativeInt.TryFrom(PlainInt.From(parsed), out var nonNeg)
            ? nonNeg
            : null;

    /// <summary>
    /// Mirrors pipeline.py's _sanity_ok: cheap type-shape check on the structural fast-path
    /// value; if it fails, the selector result isn't trusted and the caller falls back to
    /// inference.
    /// </summary>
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
            // a recognized placeholder is a VALID (nullable) resolution, not a sanity failure.
            return true;
        }
        var hasDigit = TextNormalization.ToAsciiDigits(PlainString.From(v)).Value.Any(char.IsAsciiDigit);
        if (Profile.NumericFields.Contains(field))
        {
            return hasDigit;
        }
        // dates/status/free text: any non-empty structural value is acceptable.
        return true;
    }

    /// <summary>Mirrors pipeline.py's _is_placeholder.</summary>
    private static bool IsPlaceholder(string? value) =>
        value is not null && Profile.NotCalculatedMarkers.Any(m => value.Contains(m.Value));

    /// <summary>
    /// Counts the actual bid rows rendered under the "العروض المقدمة" (submitted proposals)
    /// panel by counting elements carrying the bid-row attribute - each real bid row on the
    /// detail page carries a unique <c>data-bid-item="&lt;id&gt;"</c> attribute, so this is a
    /// deterministic DOM fact rather than a text-pattern guess.
    /// </summary>
    private static int CountBidItems(HtmlNode root) =>
        root.SelectNodes($"//*[@{S.BidItemAttribute}]")?.Count ?? 0;

    /// <summary>Mirrors pipeline.py's _values_agree.</summary>
    private static bool ValuesAgree(string? a, string? b)
    {
        if (a is null || b is null)
        {
            return true;
        }
        var aNorm = a.Trim();
        var bNorm = b.Trim();
        return string.Equals(aNorm, bNorm, StringComparison.Ordinal) || bNorm.Contains(aNorm, StringComparison.Ordinal) || aNorm.Contains(bNorm, StringComparison.Ordinal);
    }

    /// <summary>
    /// Resolves the page title through a fallback chain instead of the prototype's single
    /// <c>//h1</c> lookup: h1 -> <c>og:title</c> meta -> <c>&lt;title&gt;</c> (with Mostaql's
    /// " - مستقل" site suffix stripped). A redesign that demotes the project title to an
    /// <c>h2</c>/styled div used to make the whole parse throw <see cref="ParseErrors.MissingTitle"/>
    /// even though the title was plainly available in the document head.
    /// </summary>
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

    private static string ExtractTitle(HtmlNode root)
    {
        // 1. Structural: The main project header inside the details section.
        var h1 = root.SelectSingleNode("//h1");
        if (h1 is not null)
        {
            var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(h1.InnerText))).Value;
            if (text.Length > 0)
            {
                var stripped = StripSiteSuffix(text);
                if (!string.IsNullOrEmpty(stripped)) return stripped;
            }
        }

        // 2. OpenGraph: Usually contains the project title.
        var og = root.SelectSingleNode("//meta[@property='og:title' or @name='og:title']");
        var ogTitle = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(og?.GetAttributeValue("content", string.Empty) ?? string.Empty))).Value;
        if (ogTitle.Length > 0)
        {
            var stripped = StripSiteSuffix(ogTitle);
            if (!string.IsNullOrEmpty(stripped)) return stripped;
        }

        // 3. Fallback: The <title> tag.
        var titleTag = root.SelectSingleNode("//title");
        var docTitle = titleTag is not null
            ? HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(titleTag.InnerText))).Value
            : string.Empty;
        return StripSiteSuffix(docTitle);
    }

    private static string StripSiteSuffix(string title)
    {
        // Remove common site name suffixes from the end
        foreach (var sep in Profile.TitleSuffixSeparators.Select(s => s.Value))
        {
            var idx = title.LastIndexOf(sep, StringComparison.Ordinal);
            if (idx > 0)
            {
                var suffix = title[(idx + sep.Length)..];
                if (Profile.TitleSiteKeywords.Any(k => suffix.Contains(k.Value, StringComparison.OrdinalIgnoreCase)))
                {
                    title = title[..idx].Trim();
                }
            }
        }

        // Also handle cases where the keyword is just part of the string without a separator
#pragma warning disable S3267 // Sequential suffix stripping mutates 'title' each pass; no single LINQ pass preserves the order-dependent semantics.
        foreach (var keyword in Profile.TitleSiteKeywords.Select(k => k.Value))
        {
            if (title.EndsWith(keyword, StringComparison.OrdinalIgnoreCase))
            {
                title = title[..^keyword.Length].Trim();
            }
        }
#pragma warning restore S3267

        return title;
    }

    /// <summary>
    /// Mirrors pipeline.py's description resolution: <c>#projectDetailsTab</c> is unique and
    /// always wraps the real description (a review comment/proposal reuse the same
    /// "text-wrapper-div" class elsewhere), so scope the lookup inside it first, only falling
    /// back to a page-wide search when the tab itself is absent.
    /// </summary>
    private static string ExtractDescription(HtmlNode root)
    {
        var detailsTab = root.SelectSingleNode($"//*[@id='{S.DetailsTabId}']");
        HtmlNode? desc;
        if (detailsTab is not null)
        {
            desc = HtmlStructureEngine.SelectByClassContains(detailsTab, PlainString.From("div"), PlainString.From(S.DescriptionClassSubstring.Value)).FirstOrDefault() ?? detailsTab;
        }
        else
        {
            desc = HtmlStructureEngine.SelectByClassContains(root, PlainString.From("div"), PlainString.From(S.DescriptionClassSubstring.Value)).FirstOrDefault();
        }
        // Uses NormalizeMultiline (not Normalize) so the description keeps its paragraph/line
        // structure - Normalize collapses ALL whitespace (including newlines) into a single
        // space, which is exactly what was flattening Mostaql's bullet-style briefs
        // ("المهام:\n\n...") into one run-on sentence.
        if (desc is not null)
        {
            var text = HtmlStructureEngine.NormalizeMultiline(desc).Value;
            if (text.Length > 0)
            {
                return text;
            }
        }

        // Identifier-blind fallbacks, in descending order of trust - none of which the Python
        // prototype had. If "text-wrapper-div" ever gets renamed, the description would
        // previously come back as an empty string with no error at all (a silent data loss).
        var og = root.SelectSingleNode("//meta[@property='og:description' or @name='description']");
        var ogText = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(og?.GetAttributeValue("content", string.Empty) ?? string.Empty))).Value;

        var densest = FindDensestTextBlock(root);
        if (densest is not null)
        {
            var text = HtmlStructureEngine.NormalizeMultiline(densest).Value;
            // Only prefer the heuristic block over og:description when it is meaningfully
            // richer - og:description is usually a truncated teaser of the real brief.
            if (text.Length > ogText.Length)
            {
                return text;
            }
        }

        return ogText;
    }

    /// <summary>
    /// Last-resort description heuristic: the element carrying the largest amount of *own*
    /// prose (paragraph-ish text not attributable to a nested block), which on a project page
    /// is overwhelmingly the brief itself. Deliberately ignores classes/ids entirely.
    /// </summary>
    private static HtmlNode? FindDensestTextBlock(HtmlNode root)
    {
        HtmlNode? best = null;
        var bestLength = 200; // ignore short nav/footer blurbs entirely

        foreach (var node in root.SelectNodes("//div|//article|//section") ?? Enumerable.Empty<HtmlNode>())
        {
            // Skip containers that merely wrap other block containers - we want the innermost
            // element that actually owns the prose.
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

        return best;
    }

    private static List<ProjectSkill> ExtractSkills(HtmlNode root)
    {
        var skillsList = root.SelectSingleNode($"//ul[contains(concat(' ', normalize-space(@class), ' '), ' {S.SkillsListClassSubstring} ')]")
                         ?? HtmlStructureEngine.SelectByClassContains(root, PlainString.From("ul"), PlainString.From(S.SkillsListClassSubstring.Value)).FirstOrDefault();

        var result = new List<ProjectSkill>();
        if (skillsList is not null)
        {
            foreach (var li in skillsList.SelectNodes("./li") ?? Enumerable.Empty<HtmlNode>())
            {
                var name = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(li.InnerText))).Value;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var link = li.SelectSingleNode(".//a");
                result.Add(new ProjectSkill
                {
                    Name = SkillName.From(PlainString.From(name)),
                    Url = ResolveSkillUrl(link?.Attributes["href"]?.Value),
                });
            }
        }

        if (result.Count > 0)
        {
            return result;
        }

        // Identifier-blind fallback (not present in the Python prototype, which returned an
        // empty list the moment "ul.skills" disappeared): every skill on Mostaql is a link
        // into the skill taxonomy, so recognize them by their href shape rather than by the
        // class of the list that happens to wrap them today.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in root.SelectNodes("//a[@href]") ?? Enumerable.Empty<HtmlNode>())
        {
            var href = a.GetAttributeValue("href", string.Empty);
            if (!LooksLikeSkillHref(href))
            {
                continue;
            }

            var name = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(a.InnerText))).Value;
            if (name.Length == 0 || name.Length > 60 || !seen.Add(name))
            {
                continue;
            }

            result.Add(new ProjectSkill { Name = SkillName.From(PlainString.From(name)), Url = ResolveSkillUrl(href) });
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
            ? MostaqlSource.Instance.BuildAbsoluteUrl(PlainString.From(trimmed))
            : null;
    }

    private static bool LooksLikeSkillHref(string href) =>
        S.SkillHrefSubstrings.Any(fragment => href.Contains(fragment.Value, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Resolves the project owner's display name through a fallback chain. The prototype only
    /// looked for <c>div.profile_card h5.profile__name</c>, so a single class rename blanked
    /// the whole owner card (the exact symptom reported against this parser). Order: the
    /// original selector -> any element whose class mentions "profile__name"/"profile-name"
    /// anywhere on the page -> the identifier-blind "صاحب المشروع" label walk -> the anchor
    /// text of the first user-profile link (<c>/u/{username}</c>).
    /// </summary>
    private static string? ExtractOwnerName(HtmlNode root, Dictionary<string, string> labelDriven)
    {
        // 1. Look specifically within the profile card/owner section
        var ownerCard = HtmlStructureEngine.FindOwnerCard(root, S, PlainString.From(Profile.OwnerLabel.Value));

        if (ownerCard is not null)
        {
            // The name is typically in an h5 or h3 or inside a link.
            var nameNode = ownerCard.SelectSingleNode($".//h5[contains(@class, '{S.OwnerNameClassSubstring}')]")
                        ?? ownerCard.SelectSingleNode($".//h3[contains(@class, '{S.OwnerNameClassSubstring}')]")
                        ?? ownerCard.SelectSingleNode($".//a[contains(@href, '{S.ProfileUrlPathSegment}')]")
                        ?? ownerCard.SelectSingleNode(".//h5")
                        ?? ownerCard.SelectSingleNode(".//h3");

            if (nameNode is not null)
            {
                var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(nameNode.InnerText))).Value;
                if (text.Length > 0) return text;
            }
        }

        // 2. Fallback to the label-driven approach if identified as the owner label
        var labelled = labelDriven.GetValueOrDefault(HtmlStructureEngine.NormalizeLabel(PlainString.From(Profile.OwnerLabel.Value)).Value);
        if (!string.IsNullOrEmpty(labelled) && labelled.Length <= 80)
        {
            return labelled;
        }

        // 3. Last resort: find any link to a user profile within the details area and take its text
        var detailsArea = root.SelectSingleNode($"//*[@id='{S.DetailsTabId}']")
                       ?? root.SelectSingleNode($"//div[contains(@class, '{S.ProjectDetailsClassSubstring}')]")
                       ?? root.SelectSingleNode("//article");

        var profileLink = ((detailsArea ?? root).SelectNodes($".//a[contains(@href, '{S.ProfileUrlPathSegment}')]") ?? Enumerable.Empty<HtmlNode>())
            .FirstOrDefault(a =>
            {
                var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(a.InnerText))).Value;
                return text.Length is > 0 and <= 60;
            });

        return profileLink is not null
            ? HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(profileLink.InnerText))).Value
            : null;
    }

    /// <summary>
    /// The owner's profession/job title — the anchor text inside the owner card's
    /// «meta_items» list (rendered beside «صاحب المشروع», e.g. «مدير تنفيذي» linking to
    /// /freelancers/{profession}). Null when the card or list is absent.
    /// </summary>
    private static string? ExtractOwnerProfession(HtmlNode root)
    {
        var ownerCard = HtmlStructureEngine.FindOwnerCard(root, S, PlainString.From(Profile.OwnerLabel.Value));
        var link = ownerCard?.SelectSingleNode(".//ul[contains(@class,'meta_items')]//a");
        if (link is null)
        {
            return null;
        }

        var text = HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(link.InnerText))).Value;
        return text.Length is > 0 and <= 80 && !string.IsNullOrWhiteSpace(text) ? text : null;
    }

    /// <summary>
    /// Extracts the owner's Profile URL from the project page.
    /// Mostaql profile URLs typically follow the pattern https://mostaql.com/u/username.
    /// </summary>
    private static string? ExtractOwnerProfileUrl(HtmlNode root)
    {
        var ownerCard = HtmlStructureEngine.FindOwnerCard(root, S, PlainString.From(Profile.OwnerLabel.Value));
        if (ownerCard is not null)
        {
            var profileLink = ownerCard.SelectSingleNode($".//a[contains(@href, '{S.ProfileUrlPathSegment}')]");
            if (profileLink is not null)
            {
                var url = profileLink.GetAttributeValue("href", string.Empty);
                if (!string.IsNullOrEmpty(url))
                {
                    if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    {
                        url = MostaqlSource.Instance.BuildAbsoluteUrl(PlainString.From(url)).Primitive.Value;
                    }
                    return url;
                }
            }
        }

        // Fallback: search anywhere for profile links if owner card lookup failed, but scoped to details
        var detailsArea = root.SelectSingleNode($"//*[@id='{S.DetailsTabId}']")
                       ?? root.SelectSingleNode($"//div[contains(@class, '{S.ProjectDetailsClassSubstring}')]")
                       ?? root.SelectSingleNode("//article")
                       ?? root;

        var anyProfileLink = detailsArea.SelectSingleNode($".//a[contains(@href, '{S.ProfileUrlPathSegment}')]");
        var fallbackUrl = anyProfileLink?.GetAttributeValue("href", string.Empty);
        if (!string.IsNullOrEmpty(fallbackUrl) && !fallbackUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            fallbackUrl = MostaqlSource.Instance.BuildAbsoluteUrl(PlainString.From(fallbackUrl)).Primitive.Value;
        }
        return string.IsNullOrEmpty(fallbackUrl) ? null : fallbackUrl;
    }

    /// <summary>
    /// Extracts a unique numeric ID for the owner if available.
    /// Mostaql uses usernames in URLs, but some data-attributes might contain a numeric ID.
    /// If not found, we might need a fallback or use a hash of the username if the DB requires an INT.
    /// </summary>
    private static long ExtractOwnerId(HtmlNode root)
    {
        var ownerCard = HtmlStructureEngine.FindOwnerCard(root, S, PlainString.From(Profile.OwnerLabel.Value));
        string? username = null;

        if (ownerCard is not null)
        {
            // Look for the numeric-id data attribute or similar
            var idAttr = ownerCard.GetAttributeValue(S.OwnerUserIdAttribute.Value, string.Empty);
            if (string.IsNullOrEmpty(idAttr))
            {
                idAttr = ownerCard.SelectSingleNode($".//*[@{S.OwnerUserIdAttribute}]")?.GetAttributeValue(S.OwnerUserIdAttribute.Value, string.Empty);
            }

            if (long.TryParse(idAttr, System.Globalization.CultureInfo.InvariantCulture, out var id)) return id;

            // Try to find it in links
            var profileLink = ownerCard.SelectSingleNode($".//a[contains(@href, '{S.ProfileUrlPathSegment}')]");
            var href = profileLink?.GetAttributeValue("href", string.Empty) ?? string.Empty;
            if (!string.IsNullOrEmpty(href))
            {
                // Mostaql URLs are usually /u/username
                var parts = href.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var uIdx = Array.IndexOf(parts, S.ProfileUrlSegmentToken.Value);
                if (uIdx >= 0 && uIdx + 1 < parts.Length)
                {
                    username = parts[uIdx + 1];
                }
            }
        }

        if (username == null)
        {
            // Fallback: search within the project details area, NOT the whole root which includes header/nav
            var detailsArea = root.SelectSingleNode($"//*[@id='{S.DetailsTabId}']")
                           ?? root.SelectSingleNode($"//div[contains(@class, '{S.ProjectDetailsClassSubstring}')]")
                           ?? root.SelectSingleNode("//article")
                           ?? root;

            var anyProfileLink = detailsArea.SelectSingleNode($".//a[contains(@href, '{S.ProfileUrlPathSegment}')]");
            var href = anyProfileLink?.GetAttributeValue("href", string.Empty) ?? string.Empty;
            if (!string.IsNullOrEmpty(href))
            {
                var parts = href.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var uIdx = Array.IndexOf(parts, S.ProfileUrlSegmentToken.Value);
                if (uIdx >= 0 && uIdx + 1 < parts.Length)
                {
                    username = parts[uIdx + 1];
                }
            }
        }

        if (username != null)
        {
            return StableOwnerHash(username);
        }

        // Last resort: if we have a name, hash it
        var nameNode = (HtmlStructureEngine.FindOwnerCard(root, S, PlainString.From(Profile.OwnerLabel.Value)) ?? root).SelectSingleNode($".//h5[contains(@class, '{S.OwnerNameClassSubstring}')]")
                    ?? (HtmlStructureEngine.FindOwnerCard(root, S, PlainString.From(Profile.OwnerLabel.Value)) ?? root).SelectSingleNode($".//h3[contains(@class, '{S.OwnerNameClassSubstring}')]")
                    ?? (HtmlStructureEngine.FindOwnerCard(root, S, PlainString.From(Profile.OwnerLabel.Value)) ?? root).SelectSingleNode($".//a[contains(@href, '{S.ProfileUrlPathSegment}')]")
                    ?? (HtmlStructureEngine.FindOwnerCard(root, S, PlainString.From(Profile.OwnerLabel.Value)) ?? root).SelectSingleNode(".//h5")
                    ?? (HtmlStructureEngine.FindOwnerCard(root, S, PlainString.From(Profile.OwnerLabel.Value)) ?? root).SelectSingleNode(".//h3");

        var ownerName = nameNode != null ? HtmlStructureEngine.Normalize(PlainString.From(HtmlEntity.DeEntitize(nameNode.InnerText))).Value : null;
        if (!string.IsNullOrEmpty(ownerName))
        {
            return StableOwnerHash(ownerName);
        }

        return 0;
    }

    private static long StableOwnerHash(string value)
    {
        // Keep fallback owner hashes strictly inside Mostaql's declared InternalIdCapacity window
        // so OwnerRepository.ToInternalId never rejects a hashed owner without a numeric profile ID.
        ulong hash = 0;
        foreach (char c in value)
        {
            hash = unchecked((hash * 31UL) + c);
        }

        ulong capacity = (ulong)((Core.Sources.ISourceDescriptor)MostaqlSource.Instance).InternalIdCapacity.Value;
        return checked((long)(hash % capacity));
    }

    private static string ExtractCanonicalUrl(HtmlNode root)
    {
        var canonical = root.SelectSingleNode("//link[@rel='canonical']")?.GetAttributeValue("href", string.Empty)
                     ?? root.SelectSingleNode("//meta[@property='og:url']")?.GetAttributeValue("content", string.Empty);

        return string.IsNullOrWhiteSpace(canonical)
            ? string.Empty
            : MostaqlSource.Instance.BuildAbsoluteUrl(PlainString.From(canonical.Trim())).Primitive.Value;
    }

    private static readonly System.Text.RegularExpressions.Regex PercentNumberRegex =
        new(@"\d+(?:[.,]\d+)?", System.Text.RegularExpressions.RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Parses a percentage like "36.36%" or "6.25%" into a decimal percent value (36.36, 6.25).
    /// Mostaql's hire-rate stat is a real decimal, so we parse the leading numeric run with its
    /// optional decimal separator without truncating or rounding away precision. Parsing straight
    /// to <see cref="decimal"/> (never via <see cref="double"/>) keeps "36.36" exact — the
    /// double closest to 36.36 is 36.359999999999999431565811392, and current runtimes convert
    /// double→decimal exactly, so a double round-trip would store that noise in the brand.
    /// </summary>
    private static decimal? ParsePercent(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var match = PercentNumberRegex.Match(HtmlStructureEngine.ToAsciiDigits(PlainString.From(text)).Value);
        if (!match.Success)
        {
            return null;
        }

        var normalized = match.Value.Replace(',', '.');
        return decimal.TryParse(normalized, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    /// <summary>
    /// First integer appearing in the text, tolerant of Arabic-Indic numerals and of thousands
    /// separators ("1,250" / "1.250" both read as 1250) - the prototype's plain digit-run scan
    /// returned 1 for either of those and null for any Arabic-Indic number.
    /// </summary>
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
        return int.TryParse(digits, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static readonly System.Text.RegularExpressions.Regex GroupedIntRegex =
        new(@"\d{1,3}(?:[.,]\d{3})+|\d+", System.Text.RegularExpressions.RegexOptions.Compiled, TimeSpan.FromSeconds(1));
}
