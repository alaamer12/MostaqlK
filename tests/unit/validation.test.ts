import { describe, expect, it } from "vitest";
import {
  contactSchema,
  lessonSchema,
  onboardingSchema,
  signInSchema,
  signUpSchema,
} from "../../src/lib/validation/schemas";

describe("boundary schemas", () => {
  it("accepts a valid learner sign-up", () => {
    expect(signUpSchema.safeParse({ displayName: "متعلّم", email: "LEARNER@EXAMPLE.TEST", password: "long-password" }).success).toBe(true);
  });

  it("rejects invalid credentials and unknown fields", () => {
    expect(signInSchema.safeParse({ email: "invalid", password: "short", role: "staff" }).success).toBe(false);
  });

  it("accepts contact honeypot input without treating it as content", () => {
    const parsed = contactSchema.parse({
      name: "زائر",
      email: "visitor@example.test",
      reason: "support",
      subject: "طلب مساعدة",
      message: "هذه رسالة اختبار طويلة بما يكفي للتحقق من الحفظ.",
      website: "",
    });
    expect(parsed.website).toBe("");
  });

  it("rejects control characters in single-line boundary fields", () => {
    expect(contactSchema.safeParse({
      name: "زائر",
      email: "visitor@example.test",
      reason: "support",
      subject: "طلب مساعدة\nBcc: injected@example.test",
      message: "هذه رسالة اختبار طويلة بما يكفي للتحقق من الحفظ.",
    }).success).toBe(false);
    expect(signUpSchema.safeParse({
      displayName: "متعلّم\nمزروع",
      email: "learner@example.test",
      password: "long-password",
    }).success).toBe(false);
  });

  it("requires at least one platform and interest for onboarding", () => {
    const valid = { platforms: ["abcdefghijklmno"], interests: ["pqrstuvwxyzabcd"], topics: [], level: null };
    expect(onboardingSchema.safeParse(valid).success).toBe(true);
    expect(onboardingSchema.safeParse({ ...valid, platforms: [] }).success).toBe(false);
  });

  it("enforces lesson metadata bounds and closed status", () => {
    const lesson = {
      title: "عنوان درس عملي للعمل الحر",
      seoTitle: "عنوان درس عملي للعمل الحر مع كلمة مفتاحية",
      slug: "valid-lesson",
      summary: "ملخص قصير وكافي لشرح موضوع الدرس والهدف العملي الذي يحققه المتعلم.",
      metaDescription: "وصف قصير يبدأ بالكلمة المفتاحية ويشرح فائدة الدرس للمتعلم.",
      content: "نص".repeat(300),
      durationSec: 120,
      status: "draft",
      platform: "abcdefghijklmno",
      interest: "pqrstuvwxyzabcd",
      topics: ["efghijklmnopqrs"],
      level: "tuvwxyzabcdefgh",
      mediaKind: "none",
      sort: 0,
    };
    expect(lessonSchema.safeParse(lesson).success).toBe(true);
    expect(lessonSchema.safeParse({ ...lesson, status: "live" }).success).toBe(false);
    expect(lessonSchema.safeParse({ ...lesson, durationSec: 0 }).success).toBe(false);
    expect(lessonSchema.safeParse({ ...lesson, seoTitle: "د".repeat(61) }).success).toBe(false);
    expect(lessonSchema.safeParse({ ...lesson, metaDescription: "د".repeat(161) }).success).toBe(false);
    expect(lessonSchema.safeParse({ ...lesson, title: "عنوان\nم injected" }).success).toBe(false);
  });
});
