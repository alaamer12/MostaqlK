import { z } from "zod";

const dateTimeSchema = z.union([
  z.iso.datetime({ offset: true }),
  z.iso.datetime({ local: true }),
]).transform((value) => {
  const hasOffset = /(?:Z|[+-]\d{2}:\d{2})$/i.test(value);
  const withSeconds = value.length === 16 ? `${value}:00` : value;
  return new Date(hasOffset ? value : `${withSeconds}Z`).toISOString();
});
const email = z.email().max(254).toLowerCase();
const password = z.string().min(8, "كلمة المرور يجب أن تكون 8 أحرف على الأقل.").max(72);
export const recordIdSchema = z.string().regex(/^[a-z0-9]{15}$/, "المعرّف غير صالح.");
const recordId = recordIdSchema;
const slug = z.string().trim().regex(/^[a-z0-9-]{3,100}$/, "استخدم رابطاً لاتينياً قصيراً.");
const arabicText = (min: number, max: number) => z.string().trim().min(min).max(max);
const singleLineText = (min: number, max: number) => arabicText(min, max).refine(
  (value) => !/[\u0000-\u001f\u007f]/.test(value),
  "استخدم سطراً واحداً دون محارف تحكم.",
);

export const csrfSchema = z.string().min(32).max(128);
export const returnToSchema = z.string().max(2048).nullish();

export const signInSchema = z.strictObject({
  email,
  password,
});

export const signUpSchema = z.strictObject({
  displayName: singleLineText(2, 80),
  email,
  password,
});

export const staffSignInSchema = signInSchema;

export const profileSchema = z.strictObject({
  displayName: singleLineText(2, 80),
});

export const passwordChangeSchema = z.strictObject({
  currentPassword: password,
  newPassword: password,
});

export const accountDeleteSchema = z.strictObject({
  email,
  password,
});

export const contactSchema = z.strictObject({
  name: singleLineText(2, 80),
  email,
  reason: z.enum(["general", "support", "password-recovery", "feedback", "content"]),
  subject: singleLineText(3, 120),
  message: arabicText(20, 5000),
  website: z.string().max(200).nullish(),
});

export const onboardingSchema = z.strictObject({
  platforms: z.array(recordId).min(1).max(4),
  interests: z.array(recordId).min(1).max(5),
  topics: z.array(recordId).max(6).optional().default([]),
  level: recordId.nullish(),
});

export const progressSchema = z.strictObject({
  lessonId: recordId,
  positionSec: z.number().int().min(0).max(7200),
  status: z.enum(["not_started", "in_progress", "completed"]),
});

export const bookmarkSchema = z.strictObject({
  lessonId: recordId,
});

export const lessonSchema = z.strictObject({
  title: singleLineText(10, 80),
  seoTitle: singleLineText(30, 60),
  headline: singleLineText(1, 160).nullish(),
  slug,
  summary: singleLineText(40, 240),
  metaDescription: singleLineText(30, 160),
  content: arabicText(500, 50000),
  durationSec: z.number().int().min(30).max(7200),
  status: z.enum(["draft", "published"]),
  platform: recordId,
  interest: recordId,
  topics: z.array(recordId).min(1).max(6),
  level: recordId,
  mediaKind: z.enum(["none", "upload", "external"]),
  mediaUrl: z.url({ protocol: /^https$/ }).nullish(),
  transcript: arabicText(1, 50000).nullish(),
  publishedAt: dateTimeSchema.nullish(),
  sort: z.number().int().min(0),
});

export const chapterSchema = z.strictObject({
  lesson: recordId,
  title: singleLineText(2, 120),
  body: arabicText(20, 50000),
  startSec: z.number().int().min(0).max(7200),
  sort: z.number().int().min(0),
});

export const releaseSchema = z.strictObject({
  version: z.string().regex(/^[0-9]+\.[0-9]+\.[0-9]+$/),
  slug,
  status: z.enum(["draft", "published"]),
  notesAr: arabicText(40, 5000),
  publishedAt: dateTimeSchema.nullish(),
  windowsSupported: z.boolean(),
  sort: z.number().int().min(0),
});

export const releaseArtifactSchema = z.strictObject({
  release: recordId,
  kind: z.enum(["windows-x64-portable-exe", "windows-x64-portable-zip"]),
  fileName: singleLineText(5, 180),
  url: z.url({ protocol: /^https$/ }),
  sizeBytes: z.number().int().positive(),
  sha256: z.hash("sha256"),
  sort: z.number().int().min(0),
});

export const platformSchema = z.strictObject({
  code: z.enum(["mostaql", "nafezly", "upwork", "hareef"]),
  nameAr: singleLineText(2, 40),
  slug,
  descriptionAr: arabicText(1, 240).nullish(),
  sort: z.number().int().min(0),
  active: z.boolean(),
});

export const interestSchema = z.strictObject({
  nameAr: singleLineText(2, 60),
  slug,
  descriptionAr: arabicText(1, 240).nullish(),
  sort: z.number().int().min(0),
  active: z.boolean(),
});

export const lessonTopicSchema = z.strictObject({
  interest: recordId,
  nameAr: singleLineText(2, 60),
  slug,
  sort: z.number().int().min(0),
  active: z.boolean(),
});

export const experienceLevelSchema = z.strictObject({
  code: z.enum(["beginner", "developing", "professional"]),
  nameAr: singleLineText(2, 40),
  sort: z.number().int().min(0),
  active: z.boolean(),
});

export type SignInInput = z.infer<typeof signInSchema>;
export type SignUpInput = z.infer<typeof signUpSchema>;
export type ContactInput = z.infer<typeof contactSchema>;
export type OnboardingInput = z.infer<typeof onboardingSchema>;
export type ProgressInput = z.infer<typeof progressSchema>;
export type LessonInput = z.infer<typeof lessonSchema>;
export type ChapterInput = z.infer<typeof chapterSchema>;
export type ReleaseInput = z.infer<typeof releaseSchema>;
export type ReleaseArtifactInput = z.infer<typeof releaseArtifactSchema>;
export type PlatformInput = z.infer<typeof platformSchema>;
export type InterestInput = z.infer<typeof interestSchema>;
export type LessonTopicInput = z.infer<typeof lessonTopicSchema>;
export type ExperienceLevelInput = z.infer<typeof experienceLevelSchema>;
