import type { LessonActivityStatusOptions } from "../../../lib/pocketbase/generated";

const numberFormatter = new Intl.NumberFormat("ar-EG", { maximumFractionDigits: 0 });
const dateFormatter = new Intl.DateTimeFormat("ar-EG", {
  dateStyle: "medium",
  timeStyle: "short",
});

export function formatArabicNumber(value: number): string {
  return numberFormatter.format(Number.isFinite(value) ? value : 0);
}

export function formatArabicDate(value: string | null | undefined): string {
  if (!value) {
    return "";
  }
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? "" : dateFormatter.format(date);
}

function arabicDigits(value: string): string {
  return value.replace(/\d/g, (digit) => "٠١٢٣٤٥٦٧٨٩"[Number(digit)] ?? digit);
}

export function formatArabicDuration(totalSeconds: number): string {
  const safeSeconds = Math.max(0, Math.floor(totalSeconds));
  const minutes = Math.floor(safeSeconds / 60);
  const seconds = safeSeconds % 60;
  return arabicDigits(`${minutes}:${String(seconds).padStart(2, "0")}`);
}

export function formatArabicPosition(positionSec: number, durationSec: number): string {
  return `${formatArabicDuration(positionSec)} من ${formatArabicDuration(durationSec)}`;
}

export function activityStatusLabel(status: LessonActivityStatusOptions): string {
  switch (status) {
    case "completed":
      return "مكتمل";
    case "in_progress":
      return "قيد التعلّم";
    case "not_started":
      return "لم يبدأ";
  }
}

export function activityStatusVariant(
  status: LessonActivityStatusOptions,
): "positive" | "platform" | "neutral" {
  switch (status) {
    case "completed":
      return "positive";
    case "in_progress":
      return "platform";
    case "not_started":
      return "neutral";
  }
}

export function lessonHref(slug: string): string {
  return /^[a-z0-9-]{3,100}$/.test(slug) ? `/watch/${slug}` : "/lessons";
}
