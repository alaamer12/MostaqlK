import type { LessonCatalogItem } from "../../../lib/repositories/lesson.repository";

export const platformCodes = ["mostaql", "nafezly", "upwork", "hareef"] as const;
export type PlatformCode = (typeof platformCodes)[number];

export type LessonPosterFamily =
  | "lesson-presenter-at-laptop"
  | "freelance-workspace-overhead";

export type ProgressStatus = "not_started" | "in_progress" | "completed";

export interface LessonProgressState {
  status: ProgressStatus;
  positionSec: number;
  bookmarked: boolean;
}

const canonicalPosters: Record<string, LessonPosterFamily> = {
  "mostaql-five-second-rule": "lesson-presenter-at-laptop",
  "portfolio-without-clients": "freelance-workspace-overhead",
  "nafezly-supervised-projects": "lesson-presenter-at-laptop",
  "micro-tasks-income": "freelance-workspace-overhead",
  "upwork-cover-letter-connects": "lesson-presenter-at-laptop",
  "hareef-service-packages": "freelance-workspace-overhead",
};

export function isPlatformCode(value: string): value is PlatformCode {
  return (platformCodes as readonly string[]).includes(value);
}

export function lessonPoster(slug: string, lessonTitle?: string): {
  family: LessonPosterFamily;
  alt: string;
} {
  const context = lessonTitle ? ` لدرس «${lessonTitle}»` : "";
  const checksum = Array.from(slug).reduce((total, character) => total + character.charCodeAt(0), 0);
  const family = canonicalPosters[slug]
    ?? (checksum % 2 === 0 ? "lesson-presenter-at-laptop" : "freelance-workspace-overhead");
  if (family === "lesson-presenter-at-laptop") {
    return {
      family,
      alt: `صورة توضيحية لمقدم درس يجلس خلف حاسوب محمولي في مساحة تعليمية${context}`,
    };
  }

  return {
    family,
    alt: `منظر علوي لمكتب عمل حر فيه حاسوب محمولي ودفاتر وكتب${context}`,
  };
}

export function lessonHref(item: Pick<LessonCatalogItem, "slug">): string {
  return `/watch/${encodeURIComponent(item.slug)}`;
}

export function safeHttpsUrl(value: string | undefined): string | null {
  if (!value) return null;
  try {
    const url = new URL(value);
    return url.protocol === "https:" ? url.toString() : null;
  } catch {
    return null;
  }
}

export function clampPosition(value: number, durationSec: number): number {
  if (!Number.isFinite(value)) return 0;
  return Math.max(0, Math.min(durationSec, Math.floor(value)));
}

export function progressStatusLabel(status: ProgressStatus): string {
  switch (status) {
    case "not_started":
      return "لم تبدأ بعد";
    case "in_progress":
      return "قيد التقدم";
    case "completed":
      return "مكتمل";
  }
}

export function arabicCount(value: number): string {
  return new Intl.NumberFormat("ar").format(value);
}
