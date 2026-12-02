import { expect, test } from "@playwright/test";

type LayoutShift = PerformanceEntry & { hadRecentInput: boolean; value: number };

const mobileRoutes = ["/", "/lessons", "/download", "/contact", "/signin"];

test("mobile public routes stay within resource and layout-stability budgets", async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.addInitScript(() => {
    const state = { cls: 0 };
    (window as Window & { __layoutAudit?: typeof state }).__layoutAudit = state;
    new PerformanceObserver((list) => {
      for (const entry of list.getEntries() as LayoutShift[]) {
        if (!entry.hadRecentInput) state.cls += entry.value;
      }
    }).observe({ type: "layout-shift", buffered: true });
  });

  for (const route of mobileRoutes) {
    await page.goto(route, { waitUntil: "networkidle" });
    await page.waitForTimeout(250);
    const result = await page.evaluate(() => {
      const resources = performance.getEntriesByType("resource") as PerformanceResourceTiming[];
      const bytes = (pattern: RegExp) => resources
        .filter((entry) => pattern.test(entry.name))
        .reduce((total, entry) => total + entry.encodedBodySize, 0);
      const state = (window as Window & { __layoutAudit?: { cls: number } }).__layoutAudit;
      return {
        cls: state?.cls ?? 0,
        js: bytes(/\.m?js(?:\?|$)/i),
        css: bytes(/\.css(?:\?|$)/i),
        fonts: bytes(/\.woff2?(?:\?|$)/i),
      };
    });
    expect(result.cls, `${route} CLS`).toBeLessThanOrEqual(0.1);
    expect(result.js, `${route} JavaScript bytes`).toBeLessThanOrEqual(25_000);
    expect(result.css, `${route} CSS bytes`).toBeLessThanOrEqual(50_000);
    expect(result.fonts, `${route} font bytes`).toBeLessThanOrEqual(160_000);
  }
});

test("visible mobile content images decode after lazy loading is forced", async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  for (const route of ["/", "/lessons", "/download", "/contact", "/signin"]) {
    await page.goto(route);
    await page.locator("img").evaluateAll((images) => {
      for (const image of images) {
        if (image instanceof HTMLImageElement) image.loading = "eager";
      }
    });
    await page.waitForFunction(() => Array.from(document.images).every((image) => image.complete));
    const broken = await page.locator("img").evaluateAll((images) => images
      .filter((image) => image instanceof HTMLImageElement
        && image.getClientRects().length > 0
        && image.naturalWidth === 0)
      .map((image) => image.getAttribute("src")));
    expect(broken, route).toEqual([]);
  }
});
