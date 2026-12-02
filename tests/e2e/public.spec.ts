import { expect, test } from "@playwright/test";

const publicRoutes = ["/", "/about", "/lessons", "/download", "/contact", "/faq", "/privacy", "/terms", "/cookies"];
const lessonSlugs = [
  "mostaql-five-second-rule",
  "portfolio-without-clients",
  "nafezly-supervised-projects",
  "micro-tasks-income",
  "upwork-cover-letter-connects",
  "hareef-service-packages",
];

test.describe("public experience", () => {
  for (const route of publicRoutes) {
    test(`${route} renders semantic HTML without console errors`, async ({ page }) => {
      const errors: string[] = [];
      page.on("console", (message) => {
        if (message.type() === "error") errors.push(message.text());
      });
      page.on("pageerror", (error) => errors.push(error.message));
      const response = await page.goto(route);
      expect(response?.status()).toBe(200);
      await expect(page.locator("h1")).toHaveCount(1);
      expect((await page.title()).length).toBeGreaterThan(10);
      await expect(page.locator('link[rel="canonical"]')).toHaveCount(1);
      expect(errors).toEqual([]);
    });
  }

  for (const slug of lessonSlugs) {
    test(`watch ${slug} renders server-side lesson content`, async ({ page }) => {
      const response = await page.goto(`/watch/${slug}`);
      expect(response?.status()).toBe(200);
      await expect(page.locator("h1")).toHaveCount(1);
      await expect(page.locator("main")).toContainText("قائمة إتمام الدرس");
    });
  }

  test("processed client enhancements execute without runtime errors", async ({ page, context }) => {
    const pageErrors: string[] = [];
    page.on("pageerror", (error) => pageErrors.push(error.message));

    await page.goto("/");
    await page.locator('[data-platform-option="upwork"]').click();
    await expect(page.locator("html")).toHaveAttribute("data-platform", "upwork");
    await expect(page.locator('[data-platform-option="upwork"]')).toHaveAttribute("aria-pressed", "true");

    await page.goto("/signin");
    const passwordToggle = page.getByRole("button", { name: "إظهار كلمة المرور" });
    await expect(passwordToggle).toBeVisible();
    await passwordToggle.click();
    await expect(page.locator('input[name="password"]')).toHaveAttribute("type", "text");

    await context.grantPermissions(["clipboard-read", "clipboard-write"]);
    await page.goto("/download");
    const copyChecksum = page.locator("[data-copy-checksum]").first();
    await expect(copyChecksum).toBeVisible();
    await copyChecksum.click();
    await expect(page.locator("[data-checksum-status]").first()).toHaveText("تم نسخ بصمة SHA-256.");
    expect(pageErrors).toEqual([]);
  });

  test("no-JavaScript fallbacks preserve content and hide enhancement-only controls", async ({ browser }) => {
    const context = await browser.newContext({ javaScriptEnabled: false });
    const page = await context.newPage();
    await page.goto("/signin");
    await expect(page.locator("h1")).toHaveCount(1);
    await expect(page.getByRole("button", { name: "إظهار كلمة المرور" })).toHaveCount(0);
    await expect(page.locator('form[data-native-form]')).toBeVisible();

    await page.goto("/download");
    await expect(page.locator("h1")).toHaveCount(1);
    await expect(page.getByRole("button", { name: "نسخ بصمة SHA-256" })).toHaveCount(0);
    await expect(page.locator("code").first()).toBeVisible();

    await page.goto("/offline");
    await expect(page.locator("h1")).toHaveCount(1);
    await expect(page.getByText("لا يوجد اتصال متاح")).toBeVisible();
    await context.close();
  });

  test("mobile pages do not overflow horizontally", async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    for (const route of ["/", "/lessons", "/download", "/contact", "/faq"]) {
      await page.goto(route);
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth + 1);
      expect(overflow, route).toBe(false);
    }
  });

  test("all content images decode", async ({ page }) => {
    for (const route of ["/", "/about", "/lessons", "/watch/mostaql-five-second-rule", "/privacy", "/terms", "/cookies", "/signin"]) {
      await page.goto(route);
      await page.locator("img").evaluateAll((images) => images.forEach((image) => {
        if (image instanceof HTMLImageElement) image.loading = "eager";
      }));
      await page.waitForFunction(() => Array.from(document.images).every((image) => image.complete));
      const broken = await page.locator("img").evaluateAll((images) => images
        .filter((image) => image instanceof HTMLImageElement && image.naturalWidth === 0)
        .map((image) => image.getAttribute("src")));
      expect(broken, route).toEqual([]);
    }
  });

  test("private routes redirect anonymous visitors", async ({ page }) => {
    const response = await page.request.get("/profile", { maxRedirects: 0 });
    expect(response.status()).toBe(302);
    await page.goto("/profile");
    await expect(page).toHaveURL(/\/signin\?returnTo=/);
  });

  test("unknown routes return the custom 404", async ({ page }) => {
    const response = await page.goto("/this-route-does-not-exist");
    expect(response?.status()).toBe(404);
    await expect(page.locator("h1")).toHaveCount(1);
  });

  test("public internal links resolve without server errors", async ({ page, request }) => {
    const links = new Set<string>();
    for (const route of ["/", "/lessons", "/download", "/about", "/contact", "/faq"]) {
      await page.goto(route);
      const hrefs = await page.locator('a[href^="/"]').evaluateAll((anchors) =>
        anchors.map((anchor) => anchor.getAttribute("href") ?? ""),
      );
      for (const href of hrefs) links.add(href);
    }
    for (const href of links) {
      const response = await request.get(href, { maxRedirects: 0 });
      expect(response.status(), href).toBeLessThan(400);
    }
  });

  test("health sitemap robots and manifest endpoints are valid", async ({ request }) => {
    const health = await request.get("/api/health");
    expect(health.status()).toBe(200);
    expect((await health.json()).status).toBe("ok");

    const sitemap = await request.get("/sitemap.xml");
    expect(sitemap.status()).toBe(200);
    const sitemapText = await sitemap.text();
    expect(sitemapText.match(/<url>/g)).toHaveLength(15);
    for (const slug of lessonSlugs) expect(sitemapText).toContain(`/watch/${slug}</loc>`);
    const sitemapPaths = new Set(
      [...sitemapText.matchAll(/<loc>(.*?)<\/loc>/g)].map((match) => new URL(match[1] ?? "").pathname),
    );
    for (const route of ["/profile", "/studio", "/account", "/onboarding", "/signin"]) {
      expect(sitemapPaths.has(route), route).toBe(false);
    }

    const robots = await request.get("/robots.txt");
    expect(robots.status()).toBe(200);
    expect(await robots.text()).toContain("Sitemap:");

    const manifest = await request.get("/manifest.webmanifest");
    expect(manifest.status()).toBe(200);
    expect((await manifest.json()).icons).toHaveLength(2);
  });

  test("system pages keep correct status, semantics, and noindex behavior", async ({ page }) => {
    const routes = [
      ["/401", 401],
      ["/403", 403],
      ["/404", 404],
      ["/500", 500],
      ["/session-expired", 401],
      ["/offline", 200],
      ["/maintenance", 503],
    ] as const;
    for (const [route, status] of routes) {
      const pageErrors: string[] = [];
      page.on("pageerror", (error) => pageErrors.push(error.message));
      const response = await page.goto(route);
      expect(response?.status(), route).toBe(status);
      await expect(page.locator("h1"), route).toHaveCount(1);
      await expect(page.locator('meta[name="robots"]'), route).toHaveAttribute("content", "noindex, nofollow");
      expect(pageErrors, route).toEqual([]);
    }
  });

  test("private pages emit noindex metadata", async ({ page }) => {
    const response = await page.goto("/signin");
    expect(response?.status()).toBe(200);
    await expect(page.locator('meta[name="robots"]')).toHaveAttribute("content", "noindex, nofollow");
  });
});
