import { expect, test } from "@playwright/test";

test("learner signs in, receives an HttpOnly session, and saves onboarding", async ({ page, context }) => {
  const pageErrors: string[] = [];
  page.on("pageerror", (error) => pageErrors.push(error.message));
  await page.goto("/signin");
  await page.locator('input[name="email"]').fill(process.env.E2E_LEARNER_EMAIL ?? "e2e-learner@example.test");
  await page.locator('input[name="password"]').fill(process.env.E2E_LEARNER_PASSWORD ?? "E2E-Learner-Password-123!");
  await page.getByRole("button", { name: "تسجيل الدخول" }).click();
  await expect(page).toHaveURL(/\/profile$/);

  const cookies = await context.cookies();
  const session = cookies.find((cookie) => cookie.name === "mostaqlk_session");
  expect(session?.httpOnly).toBe(true);
  expect(session?.sameSite).toBe("Lax");
  const storedTokens = await page.evaluate(() => ({
    local: Object.keys(localStorage),
    session: Object.keys(sessionStorage),
  }));
  expect(storedTokens.local.some((key) => /token|auth/i.test(key))).toBe(false);
  expect(storedTokens.session.some((key) => /token|auth/i.test(key))).toBe(false);

  await page.goto("/onboarding");
  await page.locator('input[name="platforms"]').first().check();
  await page.getByRole("button", { name: "التالي" }).click();
  await page.locator('input[name="interests"]').first().check();
  await page.getByRole("button", { name: "التالي" }).click();
  await page.getByRole("button", { name: /حفظ/ }).click();
  await expect(page).toHaveURL(/\/profile$/);
  await expect(page.getByText(/اكتمل التخصيص/)).toBeVisible();
  expect(pageErrors).toEqual([]);
});

test("learner cloud progress and bookmarks persist across reloads", async ({ page }) => {
  await page.goto("/signin");
  await page.locator('input[name="email"]').fill("e2e-learner@example.test");
  await page.locator('input[name="password"]').fill("E2E-Learner-Password-123!");
  await page.getByRole("button", { name: "تسجيل الدخول" }).click();
  await expect(page).toHaveURL(/\/profile$/);

  await page.goto("/watch/mostaql-five-second-rule");
  await page.getByRole("button", { name: "حفظ الدرس" }).click();
  await expect(page.getByText("تم حفظ الدرس في حسابك.")).toBeVisible();
  await page.reload();
  await expect(page.getByRole("button", { name: "إزالة من المحفوظات" })).toBeVisible();

  await page.getByRole("button", { name: "أنهيت الدرس" }).click();
  await expect(page.getByText("تم تسجيل الدرس كمكتمل في حسابك.")).toBeVisible();
  await page.reload();
  await expect(page.getByRole("button", { name: "إعادة فتح الدرس" })).toBeEnabled();
  await expect(page.getByRole("button", { name: "أنهيت الدرس" })).toBeDisabled();
});

test("guest progress and bookmarks persist locally", async ({ page }) => {
  await page.goto("/watch/portfolio-without-clients");
  await page.locator("[data-position-input]").fill("42");
  await page.getByRole("button", { name: "حفظ موضع المتابعة" }).click();
  await expect(page.getByText("تم حفظ موضع المتابعة على هذا الجهاز فقط.")).toBeVisible();
  await page.getByRole("button", { name: "حفظ الدرس" }).click();
  await expect(page.getByText("تم حفظ الدرس على هذا الجهاز فقط.")).toBeVisible();
  await page.reload();
  await expect(page.locator("[data-position-input]")).toHaveValue("42");
  await expect(page.getByRole("button", { name: "إزالة من المحفوظات" })).toBeVisible();
});

test("learner can delete an account after reauthentication", async ({ page }) => {
  const nonce = Date.now().toString(36);
  const email = `delete-${nonce}@example.test`;
  const password = "Delete-password-123!";
  await page.goto("/signup");
  await page.locator('input[name="displayName"]').fill("حساب حذف");
  await page.locator('input[name="email"]').fill(email);
  await page.locator('input[name="password"]').fill(password);
  await page.getByRole("button", { name: /إنشاء|تسجيل/ }).click();
  await expect(page).toHaveURL(/\/onboarding$/);

  await page.goto("/account/delete?confirm=yes");
  await page.locator('input[name="email"]').fill(email);
  await page.locator('input[name="password"]').fill(password);
  await page.getByRole("button", { name: "حذف حسابي نهائياً" }).click();
  await expect(page).toHaveURL(/\/$/);

  await page.goto("/signin");
  await page.locator('input[name="email"]').fill(email);
  await page.locator('input[name="password"]').fill(password);
  await page.getByRole("button", { name: "تسجيل الدخول" }).click();
  await expect(page.getByText("تعذر إكمال العملية")).toBeVisible();
});

test("learner can create a new account and reach onboarding", async ({ page }) => {
  const nonce = Date.now().toString(36);
  await page.goto("/signup");
  await page.locator('input[name="displayName"]').fill(`متعلّم ${nonce}`);
  await page.locator('input[name="email"]').fill(`learner-${nonce}@example.test`);
  await page.locator('input[name="password"]').fill("Test-password-123!");
  await page.getByRole("button", { name: /إنشاء|تسجيل/ }).click();
  await expect(page).toHaveURL(/\/onboarding$/);
  await expect(page.locator("h1")).toHaveCount(1);
});
