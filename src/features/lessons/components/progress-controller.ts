import { actions, isActionError } from "astro:actions";
import type { LessonProgressState, ProgressStatus } from "../lib/presentation";
import { clampPosition, progressStatusLabel } from "../lib/presentation";
import {
  emptyProgress,
  localProgressKey,
  parseLocalProgress,
  serializeLocalProgress,
} from "../lib/local-progress";

type Viewer = "learner" | "guest" | "staff";
type FeedbackTone = "info" | "positive" | "warning" | "danger";

const feedbackClasses: Record<FeedbackTone, string> = {
  info: "app-alert app-alert--info",
  positive: "app-alert app-alert--positive",
  warning: "app-alert app-alert--warning",
  danger: "app-alert app-alert--danger",
};

function isViewer(value: string | undefined): value is Viewer {
  return value === "learner" || value === "guest" || value === "staff";
}

function isStatus(value: string | undefined): value is ProgressStatus {
  return value === "not_started" || value === "in_progress" || value === "completed";
}

function initialize(): void {
  const foundRoot = document.querySelector<HTMLElement>("[data-progress-controller]");
  if (!foundRoot) return;
  const root: HTMLElement = foundRoot;
  const viewer = root.dataset.viewer;
  const lessonId = root.dataset.lessonId;
  const durationSec = Number(root.dataset.durationSec);
  const initialStatus = root.dataset.initialStatus;
  if (!isViewer(viewer) || !lessonId || !Number.isFinite(durationSec) || durationSec <= 0 || !isStatus(initialStatus)) {
    return;
  }

  const positionInput = root.querySelector<HTMLInputElement>("[data-position-input]");
  const progressbar = root.querySelector<HTMLElement>("[role='progressbar']");
  const networkStatus = root.querySelector<HTMLElement>("[data-network-status]");
  const unauthorized = root.querySelector<HTMLElement>("[data-unauthorized]");
  const id: string = lessonId;
  const key = localProgressKey(id);
  let storageUnavailable = false;
  let state: LessonProgressState = {
    status: initialStatus,
    positionSec: clampPosition(Number(root.dataset.initialPosition ?? 0), durationSec),
    bookmarked: root.dataset.initialBookmarked === "true",
  };
  if (state.status === "completed") state.positionSec = durationSec;

  function feedback(
    name: string,
    message: string,
    tone: FeedbackTone,
  ): void {
    const region = root.querySelector<HTMLElement>(`[data-feedback="${name}"]`);
    if (!region) return;
    region.textContent = message;
    region.className = feedbackClasses[tone];
    region.setAttribute("role", tone === "danger" ? "alert" : "status");
    region.hidden = false;
  }

  function clearFeedback(name: string): void {
    const region = root.querySelector<HTMLElement>(`[data-feedback="${name}"]`);
    if (!region) return;
    region.textContent = "";
    region.hidden = true;
  }

  function applyState(): void {
    const statusLabel = root.querySelector<HTMLElement>("[data-status-label]");
    const positionLabel = root.querySelector<HTMLElement>("[data-position-label]");
    if (statusLabel) statusLabel.textContent = progressStatusLabel(state.status);
    if (positionLabel) positionLabel.textContent = `${state.positionSec} / ${durationSec} ثانية`;
    if (progressbar) {
      progressbar.setAttribute("aria-valuenow", String(state.positionSec));
      progressbar.setAttribute("aria-valuemax", String(durationSec));
      progressbar.style.setProperty("--progress-value", `${Math.round((state.positionSec / durationSec) * 100)}%`);
    }
    if (positionInput) positionInput.value = String(state.positionSec);

    root.querySelectorAll<HTMLElement>("[data-bookmark-label]").forEach((label) => {
      label.textContent = state.bookmarked ? "إزالة من المحفوظات" : "حفظ الدرس";
    });
    root.querySelectorAll<HTMLElement>("[data-complete-toggle-label]").forEach((label) => {
      label.textContent = state.status === "completed" ? "إعادة فتح الدرس" : "أنهيت الدرس";
    });
    root.querySelectorAll<HTMLElement>("[data-bookmark-control]").forEach((control) => {
      control.setAttribute("aria-pressed", String(state.bookmarked));
    });

    if (!storageUnavailable) {
      root.querySelectorAll<HTMLButtonElement>("[data-guest-control]").forEach((button) => {
        button.disabled = false;
      });
    }
    root.querySelectorAll<HTMLButtonElement>("[data-complete-control]").forEach((button) => {
      button.disabled = state.status === "completed";
    });
    root.querySelectorAll<HTMLButtonElement>("[data-reopen-control]").forEach((button) => {
      button.disabled = state.status !== "completed";
    });
    root.querySelectorAll<HTMLButtonElement>("[data-save-progress-control]").forEach((button) => {
      button.disabled = state.status === "completed";
    });
    if (storageUnavailable) {
      root.querySelectorAll<HTMLButtonElement>("[data-guest-control]").forEach((button) => {
        button.disabled = true;
      });
      if (positionInput) positionInput.disabled = true;
    }
  }

  function updateNetwork(): void {
    if (!networkStatus) return;
    if (navigator.onLine) {
      networkStatus.hidden = true;
      networkStatus.textContent = "";
      return;
    }
    networkStatus.hidden = false;
    networkStatus.textContent = viewer === "learner"
      ? "أنت غير متصل الآن. لن تُرسل تغييرات حسابك حتى عودة الاتصال."
      : "أنت غير متصل. يمكنك متابعة القراءة والحفظ المحلي على هذا الجهاز فقط.";
  }

  function setCloudPending(form: HTMLFormElement, pending: boolean): void {
    form.querySelectorAll<HTMLButtonElement>("button[type='submit']").forEach((button) => {
      button.disabled = pending;
    });
    form.setAttribute("aria-busy", String(pending));
  }

  function showActionError(error: unknown, form: HTMLFormElement): void {
    if (isActionError(error)) {
      if (error.code === "UNAUTHORIZED") {
        feedback("progress", "انتهت جلسة حسابك أو لم تعد صالحة. سجّل الدخول ثم عد إلى الدرس.", "danger");
        if (unauthorized) unauthorized.hidden = false;
        return;
      }
      if (error.code === "FORBIDDEN") {
        feedback("progress", "انتهت صلاحية النموذج. أعد تحميل الصفحة ثم حاول مجدداً.", "danger");
        return;
      }
      if (error.code === "BAD_REQUEST") {
        feedback("progress", "تحقق من موضع المتابعة: يجب أن يكون رقماً صحيحاً بين صفر ومدة الدرس.", "danger");
        if (form.dataset.cloudAction === "progress") positionInput?.focus();
        return;
      }
      feedback(form.dataset.cloudAction === "bookmark" ? "bookmark" : "progress", error.message || "تعذر حفظ التغيير. حاول مرة أخرى.", "danger");
      return;
    }
    feedback(form.dataset.cloudAction === "bookmark" ? "bookmark" : "progress", "تعذر الاتصال بالخادم. لم يتم حفظ التغيير؛ حاول مجدداً عند عودة الشبكة.", "danger");
  }

  function saveLocal(next: LessonProgressState, successMessage: string): void {
    const previous = { ...state };
    try {
      window.localStorage.setItem(key, serializeLocalProgress(id, next));
      state = next;
      applyState();
      feedback("storage", successMessage, "positive");
    } catch {
      state = previous;
      applyState();
      feedback("storage", "تعذر حفظ التغيير في هذا المتصفح. لم يُسجّل الحفظ على هذا الجهاز.", "danger");
    }
  }

  function guestPosition(): number | null {
    if (!positionInput) return null;
    const value = Number(positionInput.value);
    if (!Number.isInteger(value) || value < 0 || value > durationSec) {
      feedback("storage", "أدخل موضعاً صحيحاً بين صفر ومدة الدرس بالثواني.", "danger");
      positionInput.focus();
      return null;
    }
    return value;
  }

  if (viewer === "learner") {
    if (root.dataset.cloudError !== "true") {
      root.querySelectorAll<HTMLFormElement>("[data-cloud-action]").forEach((form) => {
        form.addEventListener("submit", async (event) => {
          event.preventDefault();
          if (!navigator.onLine) {
            feedback(form.dataset.cloudAction === "bookmark" ? "bookmark" : "progress", "أنت غير متصل. لم يُرسل التغيير إلى حسابك.", "warning");
            return;
          }
          const action = form.dataset.cloudAction;
          if (!action) return;
          setCloudPending(form, true);
          clearFeedback(action === "bookmark" ? "bookmark" : "progress");
          try {
            if (action === "bookmark") {
              const result = await actions.learner.toggleBookmark(new FormData(form));
              if (result.error) {
                showActionError(result.error, form);
                return;
              }
              state = { ...state, bookmarked: result.data.bookmarked };
              feedback("bookmark", result.data.bookmarked ? "تم حفظ الدرس في حسابك." : "تمت إزالة الدرس من محفوظاتك.", "positive");
            } else {
              const result = await actions.learner.updateProgress(new FormData(form));
              if (result.error) {
                showActionError(result.error, form);
                return;
              }
              state = {
                ...state,
                status: result.data.status,
                positionSec: clampPosition(result.data.positionSec, durationSec),
              };
              if (state.status === "completed") state.positionSec = durationSec;
              feedback("progress", result.data.status === "completed" ? "تم تسجيل الدرس كمكتمل في حسابك." : "تم حفظ موضع المتابعة في حسابك.", "positive");
            }
            applyState();
          } catch {
            showActionError(new Error("network-error"), form);
          } finally {
            setCloudPending(form, false);
            applyState();
          }
        });
      });
    }
  } else {
    try {
      const raw = window.localStorage.getItem(key);
      if (raw) state = parseLocalProgress(raw, id, durationSec);
      applyState();
    } catch {
      storageUnavailable = true;
      state = emptyProgress();
      applyState();
      feedback("storage", "تعذر قراءة الحفظ المحلي من هذا المتصفح. القراءة متاحة، لكن حفظ التقدم معطل.", "danger");
    }

    root.querySelector<HTMLButtonElement>("[data-guest-save-progress]")?.addEventListener("click", () => {
      const positionSec = guestPosition();
      if (positionSec === null) return;
      saveLocal({ ...state, status: "in_progress", positionSec }, "تم حفظ موضع المتابعة على هذا الجهاز فقط.");
    });

    root.querySelector<HTMLButtonElement>("[data-guest-complete]")?.addEventListener("click", () => {
      const completed = state.status !== "completed";
      saveLocal(
        completed
          ? { ...state, status: "completed", positionSec: durationSec }
          : { ...state, status: "in_progress", positionSec: 0 },
        completed ? "تم تسجيل الدرس كمكتمل على هذا الجهاز فقط." : "تمت إعادة فتح الدرس على هذا الجهاز فقط.",
      );
    });

    root.querySelector<HTMLButtonElement>("[data-guest-bookmark]")?.addEventListener("click", () => {
      saveLocal(
        { ...state, bookmarked: !state.bookmarked },
        state.bookmarked ? "تمت إزالة الدرس من المحفوظات المحلية." : "تم حفظ الدرس على هذا الجهاز فقط.",
      );
    });
  }

  applyState();
  updateNetwork();
  window.addEventListener("online", updateNetwork);
  window.addEventListener("offline", updateNetwork);

  const video = document.querySelector<HTMLVideoElement>("[data-lesson-video]");
  if (video) {
    video.addEventListener("loadedmetadata", () => {
      if (state.status !== "completed" && state.positionSec > 0 && state.positionSec < durationSec) {
        try {
          video.currentTime = state.positionSec;
        } catch {
          return;
        }
      }
    }, { once: true });
    video.addEventListener("timeupdate", () => {
      if (!Number.isFinite(video.currentTime) || state.status === "completed") return;
      state = {
        ...state,
        status: "in_progress",
        positionSec: clampPosition(video.currentTime, durationSec),
      };
      applyState();
    });
    video.addEventListener("ended", () => {
      if (state.status === "completed") return;
      const control = root.querySelector<HTMLButtonElement>(viewer === "learner" ? "[data-complete-control]" : "[data-guest-complete]");
      control?.click();
    });
  }
}

try {
  initialize();
} catch {
  const root = document.querySelector<HTMLElement>("[data-progress-controller]");
  const region = root?.querySelector<HTMLElement>("[data-feedback='storage']");
  if (region) {
    region.textContent = "تعذر تشغيل أدوات الحفظ المحلية. يمكنك متابعة قراءة الدرس دون التأثير على المحتوى.";
      region.className = feedbackClasses.danger;
    region.setAttribute("role", "alert");
    region.hidden = false;
  }
}
