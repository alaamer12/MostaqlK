import { expect, test } from "@playwright/test";

test("staff signs in and publishes a real lesson through the studio", async ({ page, browser }) => {
  test.setTimeout(120_000);
  const anonymous = await browser.newContext();
  const nonce = Date.now().toString(36);
  const slug = `e2e-lesson-${nonce}`;
  await page.goto("/studio/signin");
  await page.locator('input[name="email"]').fill(process.env.E2E_STAFF_EMAIL ?? "e2e-staff@example.test");
  await page.locator('input[name="password"]').fill(process.env.E2E_STAFF_PASSWORD ?? "E2E-Staff-Password-123!");
  await page.getByRole("button", { name: "دخول لوحة المحرر" }).click();
  await expect(page).toHaveURL(/\/studio$/);

  await page.goto("/studio/lessons/new");
  await page.locator('input[name="title"]').fill(`درس اختبار النشر ${nonce}`);
  await page.locator('input[name="seoTitle"]').fill(`درس اختبار النشر ${nonce} في العمل الحر`);
  await page.locator('input[name="slug"]').fill(slug);
  await page.locator('input[name="durationSec"]').fill("120");
  await page.locator('textarea[name="summary"]').fill("هذا ملخص اختبار طويل بما يكفي للتحقق من حفظ الدرس الجديد ونشره عبر لوحة المحرر.");
  await page.locator('textarea[name="metaDescription"]').fill("وصف اختبار لدرس العمل الحر يتحقق من بيانات النشر والرابط الدائم والمحتوى النصي.");
  await page.locator('textarea[name="content"]').fill(`# درس اختبار\n\n${"محتوى عربي عملي للتحقق من النشر والحفظ. ".repeat(40)}`);
  await page.getByLabel("مجال الاهتمام").selectOption({ label: "كتابة العروض والتواصل" });
  await page.locator('input[name="topics"]').first().check();
  await page.getByRole("button", { name: "حفظ الدرس" }).click();
  await expect(page).toHaveURL(/\/studio\/lessons\/[a-z0-9]+$/);

  const draftResponse = await anonymous.request.get(`/watch/${slug}`);
  expect(draftResponse.status()).toBe(404);

  await page.locator('select[name="status"]').selectOption("published");
  await page.locator('input[name="publishedAt"]').fill("2026-11-28T10:00");
  await page.getByRole("button", { name: "حفظ الدرس" }).click();
  await expect(page.getByText("تم الحفظ")).toBeVisible();

  const publicResponse = await anonymous.request.get(`/watch/${slug}`);
  expect(publicResponse.status()).toBe(200);
  await anonymous.close();
});
