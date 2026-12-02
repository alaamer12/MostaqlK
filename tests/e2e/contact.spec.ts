import { readFile } from "node:fs/promises";
import path from "node:path";
import { expect, test } from "@playwright/test";

const smtpLog = path.resolve("artifacts/e2e-smtp.jsonl");

test("contact form persists and delivers through the isolated SMTP catcher", async ({ page }) => {
  const pageErrors: string[] = [];
  page.on("pageerror", (error) => pageErrors.push(error.message));
  await page.goto("/contact");
  await page.locator('input[name="name"]').fill("زائر اختبار");
  await page.locator('input[name="email"]').fill("visitor@example.test");
  await page.locator('select[name="reason"]').selectOption("support");
  await page.locator('input[name="subject"]').fill("اختبار تسليم رسالة الدعم");
  await page.locator('textarea[name="message"]').fill("هذه رسالة اختبار معزولة للتحقق من حفظ طلب الدعم وتسليمه إلى خادم SMTP المحلي دون استخدام بيانات حقيقية.");
  await page.locator('button[type="submit"]').click();
  await expect(page.getByRole("heading", { name: "تم إرسال رسالتك" })).toBeVisible();

  await expect.poll(async () => {
    try {
      const lines = (await readFile(smtpLog, "utf8")).trim().split("\n").filter(Boolean);
      return lines.length;
    } catch {
      return 0;
    }
  }).toBeGreaterThan(0);

  const lines = (await readFile(smtpLog, "utf8")).trim().split("\n").filter(Boolean);
  const delivery = JSON.parse(lines.at(-1) ?? "{}") as {
    envelope?: { rcptTo?: Array<{ address: string }> };
    message?: string;
  };
  const recipients = delivery.envelope?.rcptTo?.map((recipient) => recipient.address) ?? [];
  const rawMessage = delivery.message ?? "";
  const encodedBody = rawMessage.split("\r\n\r\n")[1] ?? "";
  const body = Buffer.from(encodedBody, "base64").toString("utf8");
  expect(recipients).toContain("support@example.test");
  expect(body).toContain("هذه رسالة اختبار معزولة");
  expect(body).toContain("visitor@example.test");
  expect(pageErrors).toEqual([]);
});
