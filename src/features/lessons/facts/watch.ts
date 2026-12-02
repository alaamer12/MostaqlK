import type { TypedPocketBase } from "../../../lib/pocketbase/generated";
import type { LessonActivityResponse } from "../../../lib/pocketbase/generated";
import type { SessionIdentity } from "../../../lib/session/session";
import { AppError, normalizePocketBaseError } from "../../../lib/errors";
import { renderMarkdown } from "../../../lib/content/markdown";
import type {
  LessonCatalogItem,
  LessonExpanded,
} from "../../../lib/repositories/lesson.repository";
import { LessonRepository, toCatalogItem } from "../../../lib/repositories/lesson.repository";
import { LearnerRepository } from "../../../lib/repositories/learner.repository";
import { clampPosition, safeHttpsUrl } from "../lib/presentation";

export interface WatchChapter {
  id: string;
  title: string;
  startSec: number;
  html: string;
}

export type WatchMedia =
  | { kind: "none" }
  | { kind: "upload"; src: string; posterUrl?: string }
  | { kind: "external"; href: string; directVideo: boolean }
  | { kind: "unavailable"; message: string };

export interface WatchProgressFact {
  viewer: "learner" | "guest" | "staff";
  activity: LessonActivityResponse | null;
  bookmarked: boolean;
  cloudError: boolean;
}

export interface WatchFactSuccess {
  branch: "success";
  lesson: LessonExpanded;
  contentHtml: string;
  transcriptHtml?: string;
  chapters: WatchChapter[];
  chaptersAvailable: boolean;
  related: LessonCatalogItem[];
  relatedAvailable: boolean;
  media: WatchMedia;
  progress: WatchProgressFact;
}

export interface WatchFactNotFound {
  branch: "not_found";
}

export interface WatchFactError {
  branch: "error";
  message: string;
}

export type WatchFact = WatchFactSuccess | WatchFactNotFound | WatchFactError;

function mediaDescriptor(client: TypedPocketBase, lesson: LessonExpanded): WatchMedia {
  if (lesson.mediaKind === "none") return { kind: "none" };

  if (lesson.mediaKind === "upload") {
    if (!lesson.mediaFile) {
      return { kind: "unavailable", message: "ملف الفيديو غير متاح حالياً. المحتوى النصي والفصول كاملان." };
    }
    const media: WatchMedia = {
      kind: "upload",
      src: client.files.getUrl(lesson, lesson.mediaFile),
    };
    if (lesson.poster) {
      media.posterUrl = client.files.getUrl(lesson, lesson.poster);
    }
    return media;
  }

  const href = safeHttpsUrl(lesson.mediaUrl);
  if (!href) {
    return { kind: "unavailable", message: "رابط الوسيط الخارجي غير صالح. يمكنك متابعة الدرس من المحتوى النصي." };
  }
  const pathname = new URL(href).pathname;
  return {
    kind: "external",
    href,
    directVideo: /\.(?:mp4|webm|ogg)$/i.test(pathname),
  };
}

async function progressFact(
  client: TypedPocketBase,
  identity: SessionIdentity | null,
  lessonId: string,
  durationSec: number,
): Promise<WatchProgressFact> {
  if (identity?.collection === "staff") {
    return { viewer: "staff", activity: null, bookmarked: false, cloudError: false };
  }
  if (identity?.collection !== "users") {
    return { viewer: "guest", activity: null, bookmarked: false, cloudError: false };
  }

  const repository = new LearnerRepository(client);
  const [activity, bookmark] = await Promise.allSettled([
    repository.getActivity(identity.userId, lessonId),
    repository.getBookmark(identity.userId, lessonId),
  ]);

  if (activity.status === "rejected" || bookmark.status === "rejected") {
    return { viewer: "learner", activity: null, bookmarked: false, cloudError: true };
  }

  const savedActivity = activity.value;
  return {
    viewer: "learner",
    activity: savedActivity
      ? {
          ...savedActivity,
          positionSec: clampPosition(savedActivity.positionSec, durationSec),
        }
      : null,
    bookmarked: Boolean(bookmark.value),
    cloudError: false,
  };
}

export async function getWatchFact(
  client: TypedPocketBase,
  slug: string,
  identity: SessionIdentity | null,
): Promise<WatchFact> {
  if (!/^[a-z0-9-]{3,100}$/.test(slug)) return { branch: "not_found" };

  const repository = new LessonRepository(client);
  let lesson: LessonExpanded;
  try {
    lesson = await repository.getBySlug(slug);
  } catch (error) {
    const normalized = normalizePocketBaseError(error);
    if (normalized instanceof AppError && normalized.code === "not_found") {
      return { branch: "not_found" };
    }
    return {
      branch: "error",
      message: normalized instanceof AppError ? normalized.message : "تعذر تحميل الدرس الآن.",
    };
  }

  const [contentResult, transcriptResult, chaptersResult, relatedResult, progressResult] = await Promise.allSettled([
    renderMarkdown(lesson.content, { stripFirstH1: true }),
    lesson.transcript ? renderMarkdown(lesson.transcript, { stripFirstH1: true }) : Promise.resolve(undefined),
    repository.getChapters(lesson.id),
    repository.list({
      page: 1,
      perPage: 12,
      sort: "recommended",
    }),
    progressFact(client, identity, lesson.id, lesson.durationSec),
  ]);

  if (contentResult.status === "rejected") {
    const normalized = normalizePocketBaseError(contentResult.reason);
    return {
      branch: "error",
      message: normalized instanceof AppError ? normalized.message : "تعذر تحميل الدرس الآن.",
    };
  }
  if (progressResult.status === "rejected") {
    const normalized = normalizePocketBaseError(progressResult.reason);
    return {
      branch: "error",
      message: normalized instanceof AppError ? normalized.message : "تعذر تحميل الدرس الآن.",
    };
  }

  const contentHtml = contentResult.value;
  const transcriptHtml = transcriptResult.status === "fulfilled" ? transcriptResult.value : undefined;
  let chapters: WatchChapter[] = [];
  let chaptersAvailable = true;
  if (chaptersResult.status === "fulfilled") {
    const renderedChapters = await Promise.allSettled(
      chaptersResult.value.map(async (chapter) => ({
        id: chapter.id,
        title: chapter.title,
        startSec: chapter.startSec,
        html: await renderMarkdown(chapter.body, { stripFirstH1: true }),
      })),
    );
    chapters = renderedChapters.flatMap((chapter) => chapter.status === "fulfilled" ? [chapter.value] : []);
    chaptersAvailable = renderedChapters.every((chapter) => chapter.status === "fulfilled");
  } else {
    chaptersAvailable = false;
  }

  let related: LessonCatalogItem[] = [];
  let relatedAvailable = true;
  if (relatedResult.status === "fulfilled") {
    related = relatedResult.value.items
      .filter((item) => item.id !== lesson.id)
      .sort((first, second) => Number(second.expand.platform.id === lesson.expand.platform.id) - Number(first.expand.platform.id === lesson.expand.platform.id))
      .slice(0, 3)
      .map(toCatalogItem);
  } else {
    relatedAvailable = false;
  }

  let media: WatchMedia;
  try {
    media = mediaDescriptor(client, lesson);
  } catch {
    media = { kind: "unavailable", message: "تعذر تجهيز الوسيط الآن. المحتوى النصي والفصول متاحان." };
  }

  const fact: WatchFactSuccess = {
    branch: "success",
    lesson,
    contentHtml,
    chapters,
    chaptersAvailable,
    related,
    relatedAvailable,
    media,
    progress: progressResult.value,
  };
  if (transcriptHtml) fact.transcriptHtml = transcriptHtml;
  return fact;
}
