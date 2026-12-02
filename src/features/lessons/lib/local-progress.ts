import type { LessonProgressState, ProgressStatus } from "./presentation";
import { clampPosition } from "./presentation";

export const localProgressKey = (lessonId: string): string => `mostaqlk.lesson-progress.v1:${lessonId}`;

export function emptyProgress(): LessonProgressState {
  return { status: "not_started", positionSec: 0, bookmarked: false };
}

function isProgressStatus(value: unknown): value is ProgressStatus {
  return value === "not_started" || value === "in_progress" || value === "completed";
}

export function parseLocalProgress(
  raw: string,
  lessonId: string,
  durationSec: number,
): LessonProgressState {
  const value: unknown = JSON.parse(raw);
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("invalid-local-progress");
  }
  const record = value as Record<string, unknown>;
  if (record.lessonId !== lessonId || !isProgressStatus(record.status)) {
    throw new Error("invalid-local-progress");
  }
  if (typeof record.positionSec !== "number" || typeof record.bookmarked !== "boolean") {
    throw new Error("invalid-local-progress");
  }
  const positionSec = clampPosition(record.positionSec, durationSec);
  return {
    status: record.status === "completed" ? "completed" : record.status,
    positionSec: record.status === "completed" ? durationSec : positionSec,
    bookmarked: record.bookmarked,
  };
}

export function serializeLocalProgress(
  lessonId: string,
  state: LessonProgressState,
): string {
  return JSON.stringify({ lessonId, ...state });
}
