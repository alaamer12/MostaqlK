"""Build the v4 profile fixture (dev115, plan §11.4 "real fixtures first").

Fetches one real Mostaql /u/ profile with the token bootstrap, then SCRUBS it: every piece of a real
person's identity, free text and dates is replaced, while the DOM structure and the site's own fixed
vocabulary (stat labels, band words, star icons) are kept, because those are exactly what the parser
must prove. Ends by verifying programmatically that nothing identifying survives.

Writes tools/ParserTests/Fixtures/mostaql/profile_u_scrubbed.html + .meta.json
"""

import os
import sys
import json
import hashlib
import re
import argparse
import asyncio
import urllib.request
from datetime import datetime, timezone

_parser = argparse.ArgumentParser(
    description="Regenerate the scrubbed Mostaql /u/ profile fixture (v4 dev115).")
_parser.add_argument(
    "--scraper",
    default=os.environ.get("MOSTAQL_SCRAPER", r"F:\Projects\Languages\Python\WorkingOnIt\mostaql_f_scraper"),
    help="path to the owner's mostaql_f_scraper checkout, used only for its WAF token bootstrap")
_parser.add_argument("--target", default="https://mostaql.com/u/Abanoub046")
_args = _parser.parse_args()

SCRAPER = _args.scraper
sys.path.insert(0, SCRAPER)
sys.stdout.reconfigure(encoding="utf-8", errors="replace")

TARGET = _args.target
UA = ("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
      "(KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36")
OUT_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "ParserTests", "Fixtures", "mostaql")
OUT_HTML = os.path.join(OUT_DIR, "profile_u_scrubbed.html")
OUT_META = OUT_HTML + ".meta.json"


async def main():
    from src.services.waf import WafTokenProvider
    from bs4 import BeautifulSoup, NavigableString

    p = WafTokenProvider()
    cookies = await p.ensure_cookies(force_refresh=True, target_url=TARGET)
    token = cookies.get("aws-waf-token")
    req = urllib.request.Request(TARGET, headers={
        "User-Agent": UA,
        "Accept": "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
        "Accept-Language": "ar,en-US;q=0.9,en;q=0.8",
        "Cookie": f"aws-waf-token={token}",
    })
    with urllib.request.urlopen(req, timeout=40) as resp:
        raw = resp.read()
        status = resp.status
    html = raw.decode("utf-8", errors="replace")
    real_slug = TARGET.rsplit("/", 1)[-1]
    print(f"[fetch] HTTP {status}, {len(raw)} bytes, token len={len(token or '')}")

    soup = BeautifulSoup(html, "html.parser")

    # --- 0. learn the identity strings FROM the page, so they can be purged everywhere.
    # The slug alone is not enough: the display name also appears in <title> and in og:/twitter:
    # meta content, none of which is an <h1> or an <img> attribute.
    h1el = soup.select_one("h1.profile-name") or soup.select_one("h1 bdi") or soup.select_one("h1")
    real_name = h1el.get_text(strip=True) if h1el else ""
    print(f"[identity] slug={real_slug!r} name_length={len(real_name)}")

    # --- 0b. head metadata: title and every social/OG tag ------------------
    if soup.title:
        soup.title.string = "[profile-name] | مستقل"
    for meta in soup.find_all("meta"):
        for attr in ("content", "property", "name"):
            if meta.has_attr(attr) and any(k in (meta.get("property") or "") + (meta.get("name") or "")
                                           for k in ("og:", "twitter:", "description", "title")):
                meta[attr] = "[meta-redacted]"

    # --- 1. identity: the display name -------------------------------------
    for sel in ("h1.profile-name", "h1 bdi", "h1"):
        h1 = soup.select_one(sel)
        if h1:
            for leaf in ([h1] + h1.find_all(True)):
                if leaf.find() is None and leaf.string:
                    leaf.string = "[profile-name]"
            break

    # --- 2. every /u/<slug> link and any mention of the real slug ----------
    for a in soup.find_all("a", href=True):
        a["href"] = re.sub(r"/u/" + re.escape(real_slug), "/u/fixture-user-A", a["href"])
    for tag in soup.find_all(True, attrs={"data-user-id": True}):
        tag["data-user-id"] = "000000"

    # --- 3. avatar CDN ------------------------------------------------------
    src_attrs = ("src", "data-src", "data-lazy-src", "srcset")
    for img in soup.find_all("img"):
        for attr in src_attrs:
            if img.has_attr(attr):
                img[attr] = "https://avatars.invalid/fixture-user-A.png"
        for attr in ("alt", "title"):
            if img.has_attr(attr):
                img[attr] = "[profile-name]"

    # --- 4. free text: bio --------------------------------------------------
    bio = soup.select_one("#about_content")
    if bio:
        bio.clear()
        bio.append(NavigableString("[bio-redacted]"))

    # --- 5. dates and relative times ---------------------------------------
    for t in soup.find_all("time"):
        if t.get("datetime"):
            t["datetime"] = "شهرين"
        t.replace_with("[relative-time]")
    for el in soup.select("#user-stats tr"):
        tds = el.select("td")
        if len(tds) > 1:
            label = tds[0].get_text(" ", strip=True)
            if any(k in label for k in ("تاريخ التسجيل", "آخر تواجد")):
                for leaf in tds[1].find_all(string=True):
                    if leaf.strip():
                        leaf.replace_with("[registered-month] [registered-year]" if "تاريخ" in label else "[relative-time]")

    # --- 6. skills chip names (kept as a list of placeholders) --------------
    chips = soup.select("#user_skills li")
    for i, chip in enumerate(chips, start=1):
        for leaf in chip.find_all(string=True):
            if leaf.strip():
                leaf.replace_with(f"[skill-{i}]")

    # --- 7. reviews / projects free text ------------------------------------
    for sec in ("#reviews", "#projects", "#portfolio"):
        node = soup.select_one(sec)
        if node is None:
            continue
        for leaf in node.find_all(string=True):
            text = str(leaf)
            if text.strip() and not re.search(r"[\d%]", text) and len(text.strip()) > 12:
                leaf.replace_with("[review-text-redacted]")

    # --- 8. emails, phones, names anywhere in attributes --------------------
    # Inline <script> is where a /u/ page hides personal data (the SPA's bootstrap state carries
    # avatar URLs and slugs as JS strings, not HTML attributes). The page's stats are server-rendered —
    # the shape probe read them straight out of the HTML — so script bodies are not needed to prove
    # the parser and are removed rather than pattern-matched.
    for script in soup.find_all(["script", "noscript"]):
        script.clear()
    for style in soup.find_all("style"):
        style.clear()

    out = str(soup)
    out = re.sub(r"mailto:[^\"'\s>]+", 'mailto:"[email-redacted]"', out)
    out = re.sub(r"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", "[email-redacted]", out)
    out = re.sub(r"https?://[^\s\"')>]*hsoubcdn[^\s\"')>]*", "https://avatars.invalid/fixture-user-A.png", out)
    # Protocol-relative asset hosts (//static.hsoubcdn.com/... in <link href> and <script src>) are the
    # site's own CSS/JS, not personal data — but they are still an external host baked into a fixture,
    # so a browser that ever opens this file would reach out. Neutralised.
    out = out.replace("hsoubcdn.com", "cdn.invalid")
    out = out.replace(real_slug, "fixture-user-A")
    if real_name:
        out = re.sub(re.escape(real_name), "[profile-name]", out, flags=re.IGNORECASE)

    # --- VERIFY: nothing identifying survives -------------------------------
    for m in list(re.finditer("hsoubcdn", out))[:4]:
        print(f"[leak-context] ...{out[max(0, m.start()-90):m.end()+40]!r}...")
    checks = {
        "real slug absent": real_slug.lower() not in out.lower(),
        "real name absent": (not real_name) or (real_name.lower() not in out.lower()),
        "avatar CDN absent": "hsoubcdn" not in out,
        "no emails": not re.search(r"[A-Za-z0-9._%+-]{3,}@[A-Za-z0-9-]+\.(com|net|org)", out),
        "no tel links": "tel:" not in out,
    }
    print("[verify] " + ", ".join(f"{k}={v}" for k, v in checks.items()))
    if not all(checks.values()):
        raise SystemExit("REFUSING TO WRITE: scrubbing incomplete")

    # --- keep the field vocabulary the parser proves ------------------------
    keep = {
        "user-stats rows": len(re.findall(r"<tr", out)),
        "stat labels seen": sorted(set(re.findall(r"(التقييمات|إكمال المشاريع|التسليم بالموعد|إعادة التوظيف|نجاح التواصلات|متوسط سرعة الرد|تاريخ التسجيل|آخر تواجد)", out))),
        "band classes": sorted(set(re.findall(r"label-rating-\w+", out))),
        "skill chips": len(re.findall(r"skills__item", out)),
        "star icons": len(re.findall(r"fa-star", out)),
    }
    print("[shape] " + json.dumps(keep, ensure_ascii=False))

    payload = out.encode("utf-8")
    with open(OUT_HTML, "wb") as f:
        f.write(payload)

    meta = {
        "url": "https://mostaql.com/u/{slug}",
        "method": "HTTPS GET with a minted aws-waf-token (the D53 bootstrap, WebView2-equivalent), browser UA + Accept/Accept-Language",
        "captured_utc": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "http_status": status,
        "byte_size": len(raw),
        "scrubbed_byte_size": len(payload),
        "sha256": hashlib.sha256(payload).hexdigest(),
        "fixture_kind": "scrubbed full /u/ profile page (structure and site vocabulary verbatim, personal content removed)",
        "provenance": (
            "Captured from one real mostaql.com /u/ profile after the WAF token bootstrap. "
            "The page is served full (HTTP 200) only when the token is carried: without it the same route "
            "answers 202, which is why this fixture cannot be captured anonymously and why it is the "
            "counterpart to catalog_freelancers_excerpt.html."
        ),
        "scrubbing": (
            "h1 display name -> [profile-name]; /u/<slug> hrefs and the slug anywhere -> fixture-user-A; "
            "data-user-id -> 000000; avatar src -> avatars.invalid/fixture-user-A.png, alt/title -> [profile-name]; "
            "#about_content bio -> [bio-redacted]; every <time> -> [relative-time]; registration-date and "
            "last-seen stat cells -> [registered-month]/[relative-time]; skill chip names -> [skill-N]; "
            "review/project/portfolio free text -> [review-text-redacted]; mailto and email patterns removed. "
            "KEPT deliberately because they are the site's own fixed vocabulary, not personal data: the eight "
            "#user-stats row labels (التقييمات، إكمال المشاريع، التسليم بالموعد، إعادة التوظيف، نجاح التواصلات، "
            "متوسط سرعة الرد، تاريخ التسجيل، آخر تواجد), the label-rating-* band classes, the fa-star / "
            "fa-star-o icon counts, li.skills__item, #profile-stats and #stats-sidebar. "
            "Verified programmatically before writing: 0 real slugs, 0 hsoubcdn URLs, 0 emails, 0 tel links."
        ),
        "selector_targets": [
            "#user-stats table.table-meta tr td (label -> value)",
            "label.label-rating-good",
            "span.rating i.fa-star-o",
            "h1.profile-name",
            "li.profile-title a",
            "img.profile-avatar / img.uavatar",
            "#user_skills li.skills__item",
            "#about_content",
            "#profile-stats",
            "<time datetime>",
        ],
        "measured_notes": [
            "The four rate rows (إكمال المشاريع / التسليم بالموعد / إعادة التوظيف / نجاح التواصلات) carry a qualitative label-rating-* band word, NOT a percentage. 11-char text, no digits.",
            "التقييمات renders as five i.fa-star-o icons in span.rating, not a number.",
            "تاريخ التسجيل and آخر تواجد render inside <time>; last-seen is relative ('شهرين'), never absolute.",
        ],
    }
    with open(OUT_META, "w", encoding="utf-8") as f:
        json.dump(meta, f, ensure_ascii=False, indent=2)
    print(f"[write] {OUT_HTML} ({len(payload)} bytes) + meta")


asyncio.run(main())
