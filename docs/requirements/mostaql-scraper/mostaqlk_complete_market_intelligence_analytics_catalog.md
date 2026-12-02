# MostaqlK Market Intelligence & Analytics Catalog

> **Scope:** Full analytical specification for `MostaqlK.Admin`, powered by **DuckDB 2.0 LTS**, **SQLite WAL**, **Lifecycle Re-Polling**, and **Bidder/Proposal Capture**.
> This catalog covers both **Demand-Side (Projects & Clients)** and **Supply-Side (Freelancers & Bidders)** market intelligence, alongside NLP forensics, predictive scoring, and scraper telemetry.

---

## 1. Project Lifecycle & Survival Analytics

Powered by continuous time-series snapshots (`project_snapshots`) rather than single-capture records:

* **Time-to-Hire by Budget Tier:** Measure $P_{25}$, $P_{50}$ (Median), $P_{75}$, and $P_{90}$ elapsed time from `published_at_utc` to the first observation of `InProgress` across tiers (`$25–50`, `$50–100`, `$100–250`, `$250–500`, `$500–1000`, `$1000+`).
* **Project Survival Curves (Kaplan-Meier Style):** Probability that a project remains `Open` after $1\text{h}, 6\text{h}, 24\text{h}, 72\text{h}, 7\text{d}, 14\text{d}$—pinpointing the exact age at which an open project becomes statistically "dead."
* **Proposal Velocity Curves:** Track proposal accumulation at $5\text{m}, 15\text{m}, 30\text{m}, 1\text{h}, 6\text{h}, 24\text{h}$, and at the moment of award, segmented by budget tier and category.
* **The "Golden Window" Detector:** Identify the cutoff time per tier after which proposal inflow saturates and marginal hiring probability drops sharply (e.g., first 15 minutes for `$25–50` tasks vs. 24–48 hours for `$1000+` engagements).
* **Full Status Conversion Funnel:** Exact transition percentages across `Open` $\rightarrow$ `InProgress` $\rightarrow$ `Completed` vs. `Closed (Unfilled)` / `Cancelled`.
* **Ghost Project Rate:** Share of projects expiring past 14 days without awarding or closing silently, segmented by budget tier and client type.
* **Planned vs. Actual Delivery Duration:** Compare requested `delivery_days` against actual observed time between `awarded_at_utc` and `completed_at_utc` across niches.
* **Decision Paralysis Analysis:** Test whether projects receiving excessive bids (e.g., $50+$ proposals) suffer lower conversion rates due to client overwhelm compared to moderately contested projects ($8\text{–}20$ proposals).

---

## 2. Macro Market Economics & Pricing

* **Posted vs. Realized vs. Completed GMV:**
  * *Posted GMV:* Sum of midpoint budgets for all published projects.
  * *Awarded GMV:* Sum of budgets for projects that actually reach `InProgress`.
  * *Completed GMV:* Sum of budgets reaching `Completed`. The gap exposes "phantom demand" on the platform.
* **Effective Daily Rate ($\text{Budget}_{\text{mid}} / \text{Delivery Days}$):** Benchmark daily monetary yield per skill and category to distinguish lucrative niches from time-draining low-margin work.
* **Underpriced Trap Index:** Detect unrealistic scopes (e.g., long briefs + $5+$ distinct skills + $30+$ days duration posted in the `$25–50` tier) and measure their fill and cancellation rates.
* **Skill Price Inflation / Deflation:** Track month-over-month median budget shifts per skill to spot rising premium capabilities vs. commoditized skills.
* **Pareto (80/20) Spend Concentration:** Measure what share of total Awarded GMV comes from the top 10% of budget tiers or top 5% of repeat clients.
* **Budget Tier Migration:** Longitudinal shift in market composition—whether demand is shifting toward micro-tasks or enterprise-sized contracts.

---

## 3. Skills, Competition & Graph Analytics

* **Blue-Ocean vs. Red-Ocean Opportunity Matrix:** Plot every skill on **Median Budget** vs. **Median Proposals** (sized by volume, colored by fill rate):
  * *Blue Ocean:* High budget, low proposal count, high fill rate.
  * *Red Ocean:* Low budget, intense bidding saturation.
* **Normalized Competition Intensity ($\text{Proposals per } \$100$):** Divide median proposals by $(\text{budget\_mid} / 100)$ to compare competition fairly between a `$50` project with 20 bids and a `$1000` project with 20 bids.
* **Skill Co-Occurrence & Bundle Premium (Price Lift):** Graph analysis of which skills appear together most frequently and the exact budget lift of combining them (e.g., `Flutter` alone vs. `Flutter + .NET` vs. `Flutter + AI`).
* **Skill Momentum (Emerging vs. Declining Tech):** Week-over-week (WoW) and month-over-month (MoM) growth rates to catch exploding niches early.
* **Scope Focus vs. "Kitchen-Sink" Briefs:** Compare projects requesting $1\text{–}2$ focused skills against projects tagging $8\text{–}10$ unrelated skills across fill rate, budget, and bidder quality.
* **Fill Rate by Skill:** Separate high-volume/low-conversion skills from low-volume/high-conversion specialties.

---

## 4. Freelancer & Bidder Intelligence (Supply-Side Analytics)

Even when Mostaql does not publicly reveal *which specific freelancer won* a project, analyzing the **publicly visible bidder pool** on each project page unlocks deep supply-side market intelligence.

### A. Bidder Quality & Profile Composition by Budget Tier
* **Star Rating Distribution Across Tiers:** Compare the exact makeup of bidders on `$1000+` projects vs. `$25–50` projects:
  * What percentage of applicants on `$1000+` projects are **5-star freelancers**, **4.5–4.9 stars**, **< 4.5 stars**, or **unrated newcomers**?
  * Are `$25–50` projects dominated by unrated/beginner freelancers building their first reviews, or do seasoned pros still compete there?
* **Job Title & Persona Profiling (`اللقب الوظيفي`):** Map the most frequent freelancer job titles bidding on each budget tier and category (e.g., *Senior Full-Stack Engineer* vs. *Graphic Designer* vs. *Generalist / Freelancer*).
* **Verification, Badges & Seniority Mix:** Measure the share of identity-verified accounts, top-rated badges, and completed-project experience brackets across budget tiers.
* **Title-to-Project Relevance Score:** Quantify "spray-and-pray" bidding by measuring how often bidders whose job title does not match the project's skills apply to `$25` projects vs. `$500+` projects.

### B. Proposal Inter-Arrival Time & Bidding Cadence
Using timestamps on individual bid cards ($t_1, t_2, \dots, t_n$), calculate exact temporal spacing between consecutive applicants:
* **Time-to-First-Bid ($t_1 - t_{\text{publish}}$):** How many seconds/minutes after publication does the very first freelancer apply, broken down by budget tier and time of day?
* **Inter-Arrival Gaps ($\Delta t_n = t_n - t_{n-1}$):** Distribution ($P_{25}, P_{50}, P_{90}$) of the gap between the 1st and 2nd bid, 2nd and 3rd, up to the $N$-th bid:
  * *Burst Phase:* Rapid consecutive arrivals (e.g., every 45–120 seconds in the first 15 minutes).
  * *Decay Phase:* Slowing cadence as the project drops off page 1 of Mostaql's listing feed.
* **Speed vs. Quality Trade-Off:** Correlate **bidder arrival rank** (1st–3rd vs. 4th–10th vs. 11th+) with **freelancer star rating and seniority**. This tests a critical marketplace hypothesis: *Do unrated/template bidders flood the first 2 minutes while 5-star specialists take 15–60 minutes to read the brief and write a tailored proposal?*

### C. Bidder Behavior, Competition Quality & Anomaly Detection
* **Bidder Competition Quality Index (BCQI):** A weighted competition score per project that accounts for *who* is bidding, not just *how many*:
  * Example insight: A `$500` project with 6 bids from 5-star specialists has a higher BCQI (harder to win) than a `$500` project with 25 bids from unrated or off-topic profiles.
* **Automated / Copy-Paste "Sniper" Detection:** Flag accounts that consistently submit bids within $< 60\text{ seconds}$ of publication, across unrelated categories, or continuously across 24-hour windows without sleep gaps.
* **Supply-Side Concentration & Hyper-Active Bidders:** Identify the most active freelancers per niche, their daily bid velocity, and which budget tiers they target.
* **Cross-Tier Mobility:** Measure whether 5-star freelancers stick strictly to `$250+` projects or selectively dip into `$50–100` quick wins during slow days.
* **Repeat Targeting of Whale Clients:** Detect whether top freelancers systematically follow and bid quickly on projects from high-hiring-rate repeat clients.
* **Bid Pricing Dynamics *(when visible / authenticated)*:** Compare visible bid amounts against stated `budget_mid`—measuring average undercutting %, bid spread (IQR), and whether lowballing correlates with project cancellation.

### D. Required Schema Extension for Supply-Side Capture

Add two normalized tables in `admin_live.db` (queried seamlessly via DuckDB 2.0):

```sql
-- Normalized Freelancer Directory (Public Profile Metadata)
CREATE TABLE freelancers (
    freelancer_id            INTEGER PRIMARY KEY,
    username                 TEXT NOT NULL UNIQUE,
    display_name             TEXT,
    job_title                TEXT,              -- e.g., "مطور تطبيقات موبايل", "مصمم UI/UX"
    star_rating              REAL,              -- e.g., 5.0, 4.8, NULL if unrated
    reviews_count            INTEGER DEFAULT 0,
    is_verified              INTEGER DEFAULT 0, -- Identity / badge indicator
    primary_category         TEXT,
    first_seen_at_utc        TEXT NOT NULL,
    last_seen_at_utc         TEXT NOT NULL
);

-- Individual Bids Observed on Project Pages
CREATE TABLE project_bids (
    bid_id                   INTEGER PRIMARY KEY AUTOINCREMENT,
    project_id               INTEGER NOT NULL,
    freelancer_id            INTEGER NOT NULL,
    bid_submitted_at_utc     TEXT,              -- Parsed relative/exact bid timestamp
    bid_discovered_at_utc    TEXT NOT NULL,
    bid_rank_order           INTEGER,           -- 1st, 2nd, 3rd... applicant observed
    bid_amount_usd           REAL,              -- Nullable (only if visible/authenticated)
    bid_delivery_days        INTEGER,           -- Nullable
    freelancer_rating_at_bid REAL,              -- Point-in-time rating snapshot
    freelancer_title_at_bid  TEXT,              -- Point-in-time job title snapshot
    UNIQUE (project_id, freelancer_id),
    FOREIGN KEY (project_id) REFERENCES projects(project_id),
    FOREIGN KEY (freelancer_id) REFERENCES freelancers(freelancer_id)
);

CREATE INDEX idx_bids_project_time ON project_bids(project_id, bid_submitted_at_utc);
CREATE INDEX idx_bids_freelancer ON project_bids(freelancer_id, bid_submitted_at_utc);
```

### E. Ready-to-Run DuckDB 2.0 Supply-Side Queries

#### 1. Bidder Quality Breakdown by Budget Tier (Are `$1000+` Projects Dominated by 5-Star Pros?)
```sql
SELECT
    p.budget_tier,
    CAST(COUNT(*) AS BIGINT) AS total_bids_observed,
    ROUND(100.0 * COUNT(*) FILTER (WHERE b.freelancer_rating_at_bid = 5.0) / NULLIF(COUNT(*), 0), 1) AS five_star_pct,
    ROUND(100.0 * COUNT(*) FILTER (WHERE b.freelancer_rating_at_bid >= 4.5 AND b.freelancer_rating_at_bid < 5.0) / NULLIF(COUNT(*), 0), 1) AS high_rated_pct,
    ROUND(100.0 * COUNT(*) FILTER (WHERE b.freelancer_rating_at_bid IS NULL OR b.freelancer_rating_at_bid = 0) / NULLIF(COUNT(*), 0), 1) AS unrated_newcomer_pct,
    ROUND(100.0 * COUNT(*) FILTER (WHERE f.is_verified = 1) / NULLIF(COUNT(*), 0), 1) AS verified_bidder_pct,
    -- Top 3 most common freelancer job titles in this budget tier
    LIST(b.freelancer_title_at_bid) FILTER (WHERE b.freelancer_title_at_bid IS NOT NULL) AS raw_titles_sample
FROM live.project_bids b
JOIN live.projects p ON p.project_id = b.project_id
JOIN live.freelancers f ON f.freelancer_id = b.freelancer_id
WHERE p.budget_tier IS NOT NULL
GROUP BY p.budget_tier
ORDER BY MIN(p.budget_min);
```

#### 2. Proposal Inter-Arrival Time ($\Delta t_n$) & Speed-vs-Rating Correlation
```sql
WITH ordered_bids AS (
    SELECT
        b.project_id,
        p.budget_tier,
        b.freelancer_rating_at_bid,
        CAST(p.published_at_utc AS TIMESTAMPTZ) AS pub_ts,
        CAST(b.bid_submitted_at_utc AS TIMESTAMPTZ) AS bid_ts,
        ROW_NUMBER() OVER (PARTITION BY b.project_id ORDER BY CAST(b.bid_submitted_at_utc AS TIMESTAMPTZ)) AS arrival_rank,
        LAG(CAST(b.bid_submitted_at_utc AS TIMESTAMPTZ)) OVER (
            PARTITION BY b.project_id
            ORDER BY CAST(b.bid_submitted_at_utc AS TIMESTAMPTZ)
        ) AS prev_bid_ts
    FROM live.project_bids b
    JOIN live.projects p ON p.project_id = b.project_id
    WHERE b.bid_submitted_at_utc IS NOT NULL
      AND p.published_at_utc IS NOT NULL
)
SELECT
    budget_tier,
    ROUND(MEDIAN(DATE_DIFF('second', pub_ts, bid_ts)) FILTER (WHERE arrival_rank = 1) / 60.0, 2) AS median_min_to_1st_bid,
    ROUND(MEDIAN(DATE_DIFF('second', prev_bid_ts, bid_ts)) FILTER (WHERE arrival_rank BETWEEN 2 AND 5) / 60.0, 2) AS median_gap_bids_2_to_5_min,
    ROUND(MEDIAN(DATE_DIFF('second', prev_bid_ts, bid_ts)) FILTER (WHERE arrival_rank BETWEEN 6 AND 15) / 60.0, 2) AS median_gap_bids_6_to_15_min,
    ROUND(MEDIAN(DATE_DIFF('second', pub_ts, bid_ts)) FILTER (WHERE freelancer_rating_at_bid = 5.0) / 60.0, 2) AS five_star_median_response_min,
    ROUND(MEDIAN(DATE_DIFF('second', pub_ts, bid_ts)) FILTER (WHERE freelancer_rating_at_bid IS NULL) / 60.0, 2) AS unrated_median_response_min
FROM ordered_bids
WHERE budget_tier IS NOT NULL
GROUP BY budget_tier
ORDER BY budget_tier;
```

---

## 5. Client / Owner Intelligence (Demand-Side Analytics)

Leveraging `owners` metadata (`hiring_rate_percent`, `completed_projects_count`, `open_projects_count`, `in_progress_projects_count`, `ongoing_communications_count`, `registered_at`, `rating`):

* **Automated Client Segmentation:**
  * *Whales:* High completed project count, hiring rate $> 70\%$, above-median budgets, repeat cadence.
  * *Serious Newcomers:* Newly registered accounts posting detailed briefs with attachments and realistic budgets.
  * *Window Shoppers (Ghosts):* Multiple concurrent `open_projects_count` ($\ge 3$) combined with `0%` hiring rate.
  * *Brokers / Agencies:* Clients posting weekly across unrelated verticals at compressed budgets.
* **Account Age Cohort Performance:** Compare hiring rates, budgets, and time-to-hire between newly created accounts vs. multi-year accounts.
* **Communication-to-Award Signal:** Track changes in `ongoing_communications_count` across snapshots to measure how quickly clients start interviewing and how strongly interviewing predicts actual hiring.
* **Client Posting Cadence:** Calculate average days between successive projects for repeat clients to anticipate recurring demand.
* **Re-Posted / Duplicate Project Detection:** Detect when the same owner closes a project unfilled and re-posts a near-identical title/brief days later at a revised budget.
* **Client Rating Sensitivity:** Test whether clients rated below $4.5$ receive measurably fewer bids or lower-rated bidders.

---

## 6. Temporal, Seasonality & Anomaly Analytics

Using DuckDB 2.0 native IANA timezone conversion (`AT TIME ZONE 'Africa/Cairo'` and `'Asia/Riyadh'`):

* **Multi-Layer 24×7 Heatmap (Day × Hour):**
  * Layer 1: Posting volume (peak demand hours).
  * Layer 2: Bidder density / response speed (quiet supply hours).
  * Layer 3: Median budget & fill rate (discovering high-value, low-competition windows).
* **Payday & Monthly Billing Cycle Effect:** Compare days `1–5` of the month against days `22–30` for posting volume and budget size.
* **Weekday vs. Weekend Dynamics:** Contrast Sunday–Thursday corporate demand against Friday–Saturday individual demand across budget and bidder quality.
* **Annual & Cultural Seasonality:** Track impact of Ramadan, Eid holidays, academic terms, and Q4 corporate spend per category.
* **Real-Time Z-Score Anomaly Detection:** Flag abnormal hourly/daily spikes or drops in project volume, budget, or bidder inflow ($|Z| > 2.5$).

---

## 7. Brief Forensics, NLP & Attachment Analytics

* **Attachment Conversion Lift:** Compare projects with attachments (`assets`) vs. text-only briefs across fill rate, median budget, and bidder quality—further broken down by file type (`pdf`, `docx`, `xlsx`, `png/figma`, `zip`) and file size.
* **Brief Length & Structural Clarity:** Bucket descriptions (`< 30`, `30–100`, `100–300`, `300+` words) and detect bulleted/numbered specifications vs. one-line briefs.
* **Arabic Intent & Keyword Mining:** Track fill rate, budget, and time-to-hire for signal keywords:
  * *Urgency:* `"عاجل"`, `"فوراً"`, `"اليوم"`, `"خلال ساعات"`
  * *Retention / Long-Term:* `"عمل مستمر"`, `"دوام كامل"`, `"شهري"`, `"فريق"`
  * *Entity Type:* `"شركة"`, `"مؤسسة"`, `"متجر"`, `"تطبيق"`, `"مشروع تخرج"`
  * *Red Flags:* `"تعديل بسيط"`, `"نسبة من الأرباح"`, `"شراكة"`, `"سعر رمزي"`
* **Bilingual Brief Premium:** Compare pure-Arabic briefs against briefs containing technical English terminology (`API`, `Docker`, `CRM`, `SEO`, `UI/UX`) for budget and conversion lift.
* **Semantic Idea Clustering *(Future — DuckDB 2.0 `APPROX NEAREST`)*:** Store lightweight text embeddings to automatically cluster recurring market themes (e.g., *"WhatsApp AI bots"*, *"Salla/Zid store setup"*, *"Delivery mobile apps"*).

---

## 8. Composite Scores & Predictive Intelligence

* **Project Seriousness Score ($0\text{–}100$):** Real-time weighted score calculated on discovery from: client hiring rate + completed count + attachment presence + description quality + daily-rate realism + low open-project clutter.
* **Sniper / Opportunity Score ($0\text{–}100$):** Ranks currently open projects by combining **High Seriousness + Above-Median Budget + Low BCQI (Weak/Few Bidders) + Fresh Publish Age**.
* **Fair Price & Time-to-Hire Estimator:** Input a skill combination + target duration to retrieve historical awarded medians: *"Realistic market budget: $\$X\text{–}\$Y$ (median $\$Z$), typical award time: $N$ hours after $M$ bids."*
* **Fill Probability Estimator:** Empirical percentage likelihood that an open project will hire rather than expire unfilled, derived from historical cohort outcomes of similar projects.

---

## 9. Additional High-Value Signals to Extract from Mostaql Pages

Small additions to `DetailParser` / a dedicated `BidParser` in `MostaqlK.Scraping` multiply analytical depth:

| Signal | Analytical Capability Unlocked |
| :--- | :--- |
| **Average Bid (`متوسط العروض`)** | Compare client's stated budget against real market pricing (undercutting vs. under-budgeting). |
| **Project Category (`التصنيف`)** | Macro sector comparison (Engineering/Dev, Design, Marketing, Writing, Business) beyond granular tags. |
| **Freelancer Bid Cards** | Powers the entire Section 4 Supply-Side pillar (star ratings, job titles, inter-arrival gaps, BCQI). |
| **Client Verification Badges** | Quantify trust/conversion lift of verified vs. unverified client accounts. |
| **Country / Currency / Dialect Cues** | Compare Gulf markets (KSA, UAE, Kuwait) vs. wider MENA on pricing and award speed. |

---

## 10. Admin System & Scraper Operational Telemetry

Powered by DuckDB 2.0's shredded `VARIANT` column (`admin.telemetry.parser_events`):

* **DOM Drift Rate (Per-Field):** Track fallback rate from `StructuralExtractor` to `InferenceEngine` and mismatch frequency per field (`budget`, `hire_rate`, `proposal_count`, `bids`) to alert immediately when Mostaql changes HTML markup.
* **Discovery Latency:** Median and $P_{95}$ delay in seconds between `published_at_utc` and `discovered_at_utc`.
* **Rate-Limit & HTTP Health Envelope:** Plot `200 OK` vs. `403` / `429` / `5xx` rates against active RPM to empirically map Render/Railway's safe throughput ceiling.
* **Lifecycle Re-Poller Health:** Project distribution across `Hot / Active / Cold / Settled / Expired`, queue backlog age, and RPM split across Priority 1/2/3 queues.
* **Storage & Archive Growth:** Monitor `admin_live.db`, `analytics.duckdb`, and `/data/archive/*.parquet` disk usage against the cloud volume quota.

---

## 11. Statistical Integrity Guardrails

To ensure dashboard insights remain trustworthy and decision-grade:

1. **Medians & Quantiles Over Averages:** Always lead with $P_{50}$ (Median) paired with $P_{25}/P_{75}$ or $P_{90}$. Freelance budgets and award durations are heavily right-skewed.
2. **Cohort Maturity Cutoff (No Right-Censoring):** Never include projects published in the last 14 days when computing Fill Rate or Ghost Rate; compute conversion metrics exclusively on matured cohorts.
3. **Minimum Sample Thresholds:** Suppress or badge skill/title metrics with fewer than $N = 10$ projects (or $N = 30$ bids) to prevent small-sample noise.
4. **Point-in-Time Snapshots for Bidders:** Store `freelancer_rating_at_bid` and `freelancer_title_at_bid` on `project_bids` so a freelancer's future rating change does not retroactively distort historical tier analyses.
5. **Privacy & Aggregate Focus:** Keep freelancer/owner views aggregated for market intelligence (avoid exposing raw PII or scraping behind unauthorized private endpoints).

---

## 12. Phased Implementation Roadmap

| Phase | Data Prerequisite | Analytics Unlocked |
| :--- | :--- | :--- |
| **Phase 1 (Day 1)** | Existing `DetailParser` + normalized `admin_live.db` + DuckDB 2.0 | Posted GMV, Budget Tiers, Skill Matrix, Client Segments, 24×7 Heatmap, Brief Forensics, DOM Drift Telemetry. |
| **Phase 2 (Week 1–2)** | Lifecycle Re-Poller (`project_snapshots`) | Time-to-Hire by Tier, Survival Curves, Proposal Velocity, Golden Window, True Fill Rate, Ghost Project Rate. |
| **Phase 3 (Week 2–3)** | New `BidParser` (`project_bids` + `freelancers`) | Bidder Star/Title Mix by Tier, Inter-Arrival Gaps ($\Delta t_n$), Speed-vs-Rating Trade-Off, Sniper Detection, BCQI. |
| **Phase 4 (Month 1+)** | Mature Historical Data + Parquet Archive | Seriousness & Opportunity Scores, Fair Price Estimator, Skill Bundle Lift, Seasonality, Anomaly Alerts, Semantic Clustering. |