"""Design-parity harness: launch one app page in one theme, capture it, compare to the mockup.

For a given page+theme it:
  1. launches MostaqlK.exe with `--default-page=<page> --theme=<theme>`,
  2. waits for the window to render,
  3. captures it (PrintWindow), crops the Windows title-bar chrome and normalizes the canvas to
     the mockup viewport size,
  4. saves it as `tools/temp/<page>/app_<theme>_v<N>.png` (never overwriting history),
  5. runs image_similarity.py globally (`--no-region-report`) and regionally (default 3x3 report),
     writing a heatmap to `tools/temp/<page>/diff_<theme>_v<N>.png`,
  6. prints the overall score and the regional breakdown.

Usage:
  python tools/parity_check.py --page projects --theme light
  python tools/parity_check.py --all
"""

from __future__ import annotations

import argparse
import glob
import os
import re
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from snip_tool import capture_window, find_target_windows, setup_logging  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOLS = os.path.join(ROOT, "tools")
TEMP_ROOT = os.path.join(TOOLS, "temp")
EXE = os.path.join(ROOT, "bin", "Debug", "net10.0-windows10.0.19041.0", "win-x64", "MostaqlK.exe")
PYTHON = os.path.join(TOOLS, ".venv", "Scripts", "python.exe")
# MVP + v3 shipped surfaces, then the v4 wave. A v4 page only means something with the fixture
# seeded and onboarding skipped, which `launch()` now always passes — see that method's note.
PAGES = ["projects", "project-details", "settings", "about", "profile"]
SOURCES = ["mostaql", "nafezly"]
THEMES = ["light", "dark"]

# The mockups have no OS window chrome, so the app's title bar is cropped away before comparing
# (explicitly allowed by the task: the caption/window-button band is not reproducible).
VIEWPORT = (1280, 800)


def next_version(page: str, theme: str) -> int:
    pattern = os.path.join(TEMP_ROOT, page, f"app_{theme}_v*.png")
    versions = []
    for path in glob.glob(pattern):
        match = re.search(r"_v(\d+)\.png$", path)
        if match:
            versions.append(int(match.group(1)))
    return max(versions, default=0) + 1


def launch(page: str, theme: str, project_id: int | None, source: str = "mostaql") -> subprocess.Popen:
    """Start the built app on one page in one theme, for one source.

    The three flags this function used to omit are the reason a tracked capture could not be
    trusted: without `--skip-onboarding` a fresh store answered with the wizard instead of the
    page under test, and without `--seed-design-data` it answered with whatever the last real
    crawl left behind — so the same command scored two different screens depending on the machine.
    `--source-id` matters for the v4 surfaces, whose content is per source by construction (R1.1):
    a profile page captured under the wrong source is not a near-miss, it is a different page.
    """
    args = [
        EXE,
        f"--default-page={page}",
        f"--theme={theme}",
        f"--source-id={source}",
        "--skip-onboarding",
        "--seed-design-data=v3",
    ]
    if project_id:
        args.append(f"--project-id={project_id}")
    return subprocess.Popen(args, cwd=os.path.dirname(EXE))


def detect_chrome_height(img, max_scan: int = 80) -> int:
    """Height of the leading title-bar band, found by locating the first row that differs from
    the title bar's own background run. The band is a flat colour, so the first row whose sampled
    pixels stop matching row 0's dominant colour is where the app content starts."""
    width, height = img.size
    px = img.load()
    step = max(1, width // 60)

    def row_colors(y):
        return [px[x, y][:3] for x in range(0, width, step)]

    base = row_colors(0)
    reference = max(set(base), key=base.count)
    last_flat = 0
    for y in range(1, min(max_scan, height // 4)):
        colors = row_colors(y)
        matching = sum(1 for c in colors if _close(c, reference))
        if matching / len(colors) >= 0.6:
            last_flat = y
        elif last_flat:
            break
    return last_flat + 1 if last_flat else 0


def _close(a, b, tol: int = 12) -> bool:
    return all(abs(int(x) - int(y)) <= tol for x, y in zip(a, b))


def normalize(img, fill):
    from PIL import Image as PILImage

    chrome = detect_chrome_height(img)
    if chrome:
        img = img.crop((0, chrome, img.width, img.height))
    if img.size == VIEWPORT:
        return img, chrome
    canvas = PILImage.new("RGB", VIEWPORT, fill)
    canvas.paste(img.crop((0, 0, min(img.width, VIEWPORT[0]), min(img.height, VIEWPORT[1]))), (0, 0))
    return canvas, chrome


def best_fit_shift(design: str, app: str, max_dy: int = 160, max_dx: int = 32):
    """Find the offset that best aligns the app capture with the mockup, coarse to fine.

    This exists because a similarity score cannot tell a wrong component apart from a correct component
    drawn 34px lower — and the profile page spent three commits being "fixed" for the second one. The
    app draws its own title bar (the mockups have no window chrome at all), so a constant vertical offset
    is normal; the point is to MEASURE it and score the aligned pair, so the number left in the report is
    about the design, not about the chrome.

    Returns (dy, dx, mad_raw, mad_shifted), or None when numpy/PIL are unavailable.
    """
    try:
        import numpy as np
        from PIL import Image
    except ImportError:
        return None

    d = np.asarray(Image.open(design).convert("L"), dtype=np.int16)
    a = np.asarray(Image.open(app).convert("L"), dtype=np.int16)
    h = min(d.shape[0], a.shape[0])
    w = min(d.shape[1], a.shape[1])
    d, a = d[:h, :w], a[:h, :w]

    def mad(dy: int, dx: int) -> float:
        # dy > 0 means the app's content sits BELOW the mockup's, so the design's rows [dy..h] are the
        # ones with a counterpart. Only the overlap is compared, so a shift never scores free points
        # for cropping the pair down.
        top, bottom = max(0, dy), min(h, h + dy)
        left, right = max(0, dx), min(w, w + dx)
        if bottom - top < h // 2 or right - left < w // 2:
            return float("inf")
        return float(np.abs(d[top:bottom, left:right] - a[top - dy:bottom - dy, left - dx:right - dx]).mean())

    best = (mad(0, 0), 0, 0)
    for step in (8, 2, 1):
        cy, cx = best[1], best[2]
        for dy in range(cy - 2 * step, cy + 2 * step + 1, step):
            if abs(dy) > max_dy:
                continue
            for dx in range(cx - 2 * step, cx + 2 * step + 1, step):
                if abs(dx) > max_dx:
                    continue
                score = mad(dy, dx)
                if score < best[0]:
                    best = (score, dy, dx)

    return best[1], best[2], mad(0, 0), best[0]


def shift_copy(app: str, dy: int, dx: int, out: str, fill=(241, 245, 249)) -> str:
    """Write the app capture moved onto the mockup's grid, so the scorer compares like with like.

    The convention is the search's: a found (dy, dx) means design row t matches the app's row t-dy, so the
    app is pasted AT (dy, dx) — pasting at the negation moves the page twice as far off, which is what the
    first version of this function did, and it is why an "aligned" score came out lower than the raw one.
    The band the app vacates is filled with the page's own background, never black, so the correction is
    not itself scored as a difference.
    """
    from PIL import Image

    img = Image.open(app).convert("RGB")
    canvas = Image.new("RGB", img.size, fill)
    canvas.paste(img, (dx, dy))
    canvas.save(out)
    return out


def compare(design: str, app: str, heatmap: str):
    common = [PYTHON, os.path.join(TOOLS, "image_similarity.py"), design, app, "--resize-mode", "pad"]
    overall = subprocess.run(common + ["--no-region-report", "--heatmap-out", heatmap],
                             capture_output=True, text=True)
    regional = subprocess.run(common + ["--regional-score", "6", "--palette", "8"],
                              capture_output=True, text=True)
    return overall.stdout + overall.stderr, regional.stdout + regional.stderr


def design_frame(out_dir: str, page: str, theme: str, source: str) -> str:
    """The design side of one comparison, chosen by the source the app was launched on.

    The v4 surfaces are per-source by construction (R1.1: a Mostaql file and a Nafezly file are two
    profiles, two reference sets, two feeds), and `capture_designs.py` writes one frame per source as
    `<page>_<source>/`. This tool used to read `<page>/design_<theme>.png` regardless of source, so a
    Nafezly capture was scored against a Mostaql frame and the number meant nothing. The per-source frame
    wins when it exists; falling back is still allowed, but it says so out loud, because a silent fallback
    is how a wrong comparison starts looking like a real regression.
    """
    per_source = os.path.join(TEMP_ROOT, f"{page}_{source}", f"design_{theme}.png")
    if os.path.exists(per_source):
        return per_source

    shared = os.path.join(out_dir, f"design_{theme}.png")
    if source != "mostaql" or not os.path.exists(shared):
        print(f"WARN: no design frame for {page}/{source} ({per_source}); "
              f"scoring against {shared}, which was drawn for another source")
    return shared


def run_one(page: str, theme: str, wait: float, project_id: int | None, keep_open: bool, source: str = "mostaql"):
    out_dir = os.path.join(TEMP_ROOT, page)
    os.makedirs(out_dir, exist_ok=True)
    version = next_version(page, theme)
    app_png = os.path.join(out_dir, f"app_{theme}_v{version}.png")
    heatmap = os.path.join(out_dir, f"diff_{theme}_v{version}.png")
    design = design_frame(out_dir, page, theme, source)

    proc = launch(page, theme, project_id, source)
    try:
        deadline = time.time() + wait
        candidates = []
        while time.time() < deadline:
            time.sleep(1.0)
            candidates = find_target_windows(name="MostaqlK.exe")
            if candidates and candidates[0]["area"] > 200_000:
                break
        # Extra settle time so async SQLite loads and shimmer placeholders finish.
        time.sleep(3.0)
        candidates = find_target_windows(name="MostaqlK.exe")
        if not candidates:
            print("ERROR: no MostaqlK window found", file=sys.stderr)
            return None
        img = capture_window(candidates[0]["hwnd"])
        fill = (15, 23, 42) if theme == "dark" else (241, 245, 249)
        img, chrome = normalize(img, fill)
        img.save(app_png)
        print(f"Saved: {app_png} (cropped {chrome}px chrome)")
    finally:
        if not keep_open:
            _kill(proc)

    overall, regional = compare(design, app_png, heatmap)
    print(f"--- {page} / {theme} / v{version} ---")
    print(overall.strip())
    print(regional.strip())
    print(f"heatmap: {heatmap}")

    # Alignment, reported rather than absorbed. Without this line a 34px window-chrome offset reads as
    # "the components are wrong", which is how the profile page lost two commits to a measurement
    # artifact. The aligned score is the one that describes the design; the raw one stays printed so
    # nobody can hide a real offset inside the correction.
    shift = best_fit_shift(design, app_png)
    if shift is not None:
        dy, dx, mad_raw, mad_shifted = shift
        aligned = os.path.join(out_dir, f"app_{theme}_v{version}_aligned.png")
        shift_copy(app_png, dy, dx, aligned, fill)
        # Read the sign as a direction, not a number: dy<0 means the app's content sits |dy| px BELOW
        # the mockup's, which is the app's own title bar and header (the mockups have no window chrome).
        where = "below" if dy < 0 else "above"
        side = "left of" if dx < 0 else "right of"
        print(f"\n=== alignment: app content is {abs(dy)}px {where} and {abs(dx)}px {side} the mockup "
              f"(mean abs diff {mad_raw:.2f} raw -> {mad_shifted:.2f} aligned)")
        if abs(dy) >= 8 or abs(dx) >= 4:
            print("    that part is chrome or a band height, not a component — score the aligned pair")
        a_overall, a_regional = compare(design, aligned, os.path.join(out_dir, f"diff_{theme}_v{version}_aligned.png"))
        print("--- aligned score ---")
        print(a_overall.strip())
        print(a_regional.strip())

    return app_png


def _kill(proc: subprocess.Popen):
    subprocess.run(["taskkill", "/PID", str(proc.pid), "/T", "/F"],
                   capture_output=True, text=True)
    for _ in range(10):
        if not find_target_windows(name="MostaqlK.exe"):
            return
        time.sleep(0.5)
    subprocess.run(["taskkill", "/IM", "MostaqlK.exe", "/F"], capture_output=True, text=True)


def main():
    parser = argparse.ArgumentParser(description="Capture + compare one app page against its mockup.")
    parser.add_argument("--page", choices=PAGES)
    parser.add_argument("--theme", choices=THEMES)
    parser.add_argument("--all", action="store_true", help="run every page/theme combination")
    parser.add_argument("--wait", type=float, default=25.0, help="max seconds to wait for the window")
    parser.add_argument("--project-id", type=int, default=None)
    parser.add_argument("--keep-open", action="store_true", help="leave the app running after capture")
    parser.add_argument("--source", choices=SOURCES, default="mostaql",
                        help="which platform the app is projected onto; v4 surfaces are per source (R1.1), "
                             "so this changes the page rather than only its colours")
    parser.add_argument("--debug", action="store_true")
    args = parser.parse_args()
    setup_logging(debug=args.debug)

    combos = ([(p, t) for p in PAGES for t in THEMES] if args.all
              else [(args.page or "projects", args.theme or "light")])
    for page, theme in combos:
        run_one(page, theme, args.wait, args.project_id, args.keep_open, args.source)


if __name__ == "__main__":
    main()
