from __future__ import annotations

from collections.abc import Sequence
from dataclasses import asdict, dataclass
import json
from pathlib import Path
from typing import Final, Literal

from bs4 import BeautifulSoup, Tag
import requests

TARGET_URL: Final = (
    "https://mostaql.com/project/"
    "1300612-%D8%A5%D8%AF%D8%A7%D8%B1%D8%A9-%D8%B9%D9%85%D8%A7%D8%B1%D8%A9-"
    "%D9%85%D9%86-%D8%AE%D9%84%D8%A7%D9%84-%D8%A8%D8%B1%D9%86%D8%A7%D9%85%D8%AC-"
    "%D8%A5%D9%84%D9%83%D8%AA%D8%B1%D9%88%D9%86%D9%8A"
)
MAX_RESPONSE_BYTES: Final = 5 * 1024 * 1024  # 5 MiB guard
CHUNK_SIZE: Final = 64 * 1024
DEFAULT_HEADERS: Final[dict[str, str]] = {
    "User-Agent": (
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) "
        "AppleWebKit/537.36 (KHTML, like Gecko) "
        "Chrome/131.0.0.0 Safari/537.36"
    ),
    "Accept": "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
    "Accept-Language": "ar,en-US;q=0.9,en;q=0.8",
}

# Candidate selectors: adjust after inspecting the page HTML if any field comes back empty.
TITLE_SELECTORS: Final[tuple[str, ...]] = (
    "h1[data-page-title]",
    ".heada__title h1",
    "main h1",
    "h1",
)
DESCRIPTION_SELECTORS: Final[tuple[str, ...]] = (
    ".project-details .text-wrapper-div",
    "#project-brief-panel .text-wrapper-div",
    "[data-testid='project-description']",
    ".card-body .text-wrapper-div",
)
SKILL_SELECTORS: Final[tuple[str, ...]] = (
    ".skills .label",
    "ul.skills li a",
    "a.tag",
)
META_ROW_SELECTORS: Final[tuple[str, ...]] = (
    "#project-meta-panel table tr",
    ".meta-table tr",
    "table tr",
)


class ScrapeError(RuntimeError):
    """Raised when fetching or validating the target page fails."""


@dataclass(frozen=True, kw_only=True, slots=True)
class ProjectDetails:
    url: str
    title: str | None
    description: str | None
    metadata: dict[str, str]
    skills: tuple[str, ...]


def fetch_html(url: str, *, timeout: tuple[float, float] = (10.0, 30.0)) -> bytes:
    """Fetch raw HTML bytes with a strict size limit and challenge detection."""
    try:
        with requests.Session() as session:
            session.headers.update(DEFAULT_HEADERS)
            with session.get(url, timeout=timeout, stream=True) as response:
                if response.status_code in {403, 429, 503}:
                    raise ScrapeError(
                        f"Blocked or rate-limited (HTTP {response.status_code}). "
                        "Save the page from your browser as project.html and re-run."
                    )
                response.raise_for_status()

                buf = bytearray()
                for chunk in response.iter_content(chunk_size=CHUNK_SIZE):
                    if not chunk:
                        continue
                    if len(buf) + len(chunk) > MAX_RESPONSE_BYTES:
                        raise ScrapeError(
                            f"Response exceeded {MAX_RESPONSE_BYTES} bytes limit."
                        )
                    buf.extend(chunk)
    except requests.RequestException as exc:
        raise ScrapeError(f"Request failed for {url}: {exc}") from exc

    raw = bytes(buf)
    if b"cf-challenge" in raw or b"__cf_chl_" in raw or b"Just a moment..." in raw:
        raise ScrapeError(
            "Received a Cloudflare/anti-bot challenge page instead of project HTML. "
            "Save the rendered HTML from your browser as project.html and re-run."
        )
    return raw


def _clean_text(node: Tag | None) -> str | None:
    if node is None:
        return None
    text = " ".join(node.get_text(" ", strip=True).split())
    return text or None


def _first_text(soup: BeautifulSoup, selectors: Sequence[str]) -> str | None:
    for selector in selectors:
        found = _clean_text(soup.select_one(selector))
        if found is not None:
            return found
    return None


def _meta_content(
    soup: BeautifulSoup,
    *,
    attr: Literal["property", "name"],
    key: str,
) -> str | None:
    tag = soup.find("meta", attrs={attr: key})
    if not isinstance(tag, Tag):
        return None
    value = tag.get("content")
    if not isinstance(value, str):
        return None
    cleaned = " ".join(value.split())
    return cleaned or None


def _extract_metadata(soup: BeautifulSoup) -> dict[str, str]:
    pairs: dict[str, str] = {}
    for row_selector in META_ROW_SELECTORS:
        for row in soup.select(row_selector):
            cells = row.find_all(["th", "td"])
            if len(cells) < 2:
                continue
            key = _clean_text(cells[0])
            value = _clean_text(cells[1])
            if key is not None and value is not None:
                pairs[key] = value
        if pairs:
            break
    return pairs


def _extract_skills(soup: BeautifulSoup) -> tuple[str, ...]:
    for selector in SKILL_SELECTORS:
        unique = tuple(
            dict.fromkeys(
                text
                for tag in soup.select(selector)
                if (text := _clean_text(tag)) is not None
            )
        )
        if unique:
            return unique
    return ()


def parse_project_html(raw_html: bytes, *, url: str) -> ProjectDetails:
    """Parse UTF-8 HTML bytes into structured project details."""
    html_text = raw_html.decode("utf-8", errors="replace")
    soup = BeautifulSoup(html_text, "html.parser")
    del html_text

    title = _first_text(soup, TITLE_SELECTORS) or _meta_content(
        soup, attr="property", key="og:title"
    )
    description = (
        _first_text(soup, DESCRIPTION_SELECTORS)
        or _meta_content(soup, attr="name", key="description")
        or _meta_content(soup, attr="property", key="og:description")
    )
    return ProjectDetails(
        url=url,
        title=title,
        description=description,
        metadata=_extract_metadata(soup),
        skills=_extract_skills(soup),
    )


def main() -> None:
    local_snapshot = Path("project.html")
    raw_html = (
        local_snapshot.read_bytes()
        if local_snapshot.is_file()
        else fetch_html(TARGET_URL)
    )
    project = parse_project_html(raw_html, url=TARGET_URL)
    del raw_html

    output = json.dumps(asdict(project), ensure_ascii=False, indent=2)
    Path("project.json").write_text(output, encoding="utf-8")
    print(output)


if __name__ == "__main__":
    main()