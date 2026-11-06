"""Capture mockups in both light and dark theme states.

The page list and the served folder must agree, and for a while they could not: the v4 wave's
mockups live in `.repertoire/design/postmvp/v4-analysis/`, not in the MVP folder this script
assumed. `--design-root` makes the pairing explicit instead of implicit, and the v4 surfaces are
now first-class pages here.

Each capture lands in `tools/temp/<page>/design_<theme>.png` at a fixed viewport so the app
captures can be compared against it directly.

Usage:
  python tools/capture_designs.py
  python tools/capture_designs.py --design-root .repertoire/design/postmvp/v4-analysis --pages profile bidders
  python tools/capture_designs.py --pages projects --themes dark
"""

from __future__ import annotations

import argparse
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from design_screenshot import capture  # noqa: E402

# MVP + the v3 shipped set + the v4 wave. A page that the served root does not contain fails loudly
# (the capture reports it) rather than producing an empty frame that scores as a mismatch.
PAGES = [
    "projects", "project-details", "settings", "about",
    "profile", "bidders", "performer-profile",
]
THEMES = ["light", "dark"]
SOURCES = ["mostaql", "nafezly"]
DEFAULT_DESIGN_ROOT = os.path.join(".repertoire", "design", "mvp")
TEMP_ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "temp")


def main():
    parser = argparse.ArgumentParser(description="Capture design mockups in both themes.")
    parser.add_argument("--base-url", default="http://localhost:8123")
    parser.add_argument("--design-root", default=DEFAULT_DESIGN_ROOT,
                        help="the folder being served at --base-url; named so a v4 page cannot be "
                             "captured against the MVP root by accident")
    parser.add_argument("--pages", nargs="*", default=PAGES, choices=PAGES)
    parser.add_argument("--themes", nargs="*", default=THEMES, choices=THEMES)
    parser.add_argument("--sources", nargs="*", default=["mostaql"], choices=SOURCES,
                        help="the mockups switch platform with ?source=; pass both to capture each "
                             "source's own reference frame")
    parser.add_argument("--width", type=int, default=1280)
    parser.add_argument("--height", type=int, default=800)
    args = parser.parse_args()

    root = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), args.design_root)
    missing = [p for p in args.pages if not os.path.exists(os.path.join(root, p + ".html"))]
    if missing:
        # Serving the wrong folder is the failure mode this whole flag exists to catch.
        print(f"ERROR: --design-root {args.design_root} has no: {', '.join(missing)}")
        return 1

    for page in args.pages:
        for theme in args.themes:
            for source in args.sources:
                folder = page if len(args.sources) == 1 else f"{page}_{source}"
                out = os.path.join(TEMP_ROOT, folder, f"design_{theme}.png")
                capture(
                    url=f"{args.base_url}/{page}.html?theme={theme}&source={source}",
                    output=out,
                    width=args.width,
                    height=args.height,
                    full_page=False,
                    wait_ms=500,
                    theme=theme,
                )
    return 0


if __name__ == "__main__":
    sys.exit(main())
