import { mkdir } from "node:fs/promises";
import path from "node:path";
import { expect, test } from "@playwright/test";

const output = path.resolve("artifacts/visual");

async function capture(page: import("@playwright/test").Page, name: string, width: number) {
  await page.setViewportSize({ width, height: width < 600 ? 844 : 1000 });
  const route = name === "home" ? "/" : name === "watch" ? "/watch/mostaql-five-second-rule" : `/${name}`;
  await page.goto(route);
  await expect(page.locator("h1")).toHaveCount(1);
  await page.screenshot({ path: path.join(output, `${name}-${width}.png`), fullPage: true });
}

test.describe("visual evidence", () => {
  test.beforeAll(async () => {
    await mkdir(output, { recursive: true });
  });

  for (const name of ["home", "lessons", "watch", "download", "contact", "signin"]) {
    for (const width of [390, 1440]) {
      test(`${name} at ${width}px`, async ({ page }) => {
        await capture(page, name, width);
      });
    }
  }

  test("authenticated profile and studio at desktop width", async ({ page }) => {
    await page.goto("/signin");
    await page.locator('input[name="email"]').fill("e2e-learner@example.test");
    await page.locator('input[name="password"]').fill("E2E-Learner-Password-123!");
    await page.getByRole("button", { name: "تسجيل الدخول" }).click();
    await expect(page).toHaveURL(/\/profile$/);
    await capture(page, "profile", 1440);

    await page.goto("/studio/signin");
    await page.locator('input[name="email"]').fill("e2e-staff@example.test");
    await page.locator('input[name="password"]').fill("E2E-Staff-Password-123!");
    await page.getByRole("button", { name: "دخول لوحة المحرر" }).click();
    await expect(page).toHaveURL(/\/studio$/);
    await capture(page, "studio", 1440);
  });
});
