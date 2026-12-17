import { ClientResponseError } from "pocketbase";

export type AppErrorCode =
  | "validation"
  | "unauthorized"
  | "forbidden"
  | "not_found"
  | "conflict"
  | "rate_limited"
  | "backend"
  | "not_configured";

export class AppError extends Error {
  readonly code: AppErrorCode;
  readonly status: number;
  readonly fieldErrors: Readonly<Record<string, string>>;
  readonly upstreamStatus: number | null;

  constructor(
    code: AppErrorCode,
    messageAr: string,
    options: {
      status?: number;
      fieldErrors?: Record<string, string>;
      upstreamStatus?: number | null;
    } = {},
  ) {
    super(messageAr);
    this.name = "AppError";
    this.code = code;
    this.status = options.status ?? 500;
    this.fieldErrors = Object.freeze({ ...options.fieldErrors });
    this.upstreamStatus = options.upstreamStatus ?? null;
  }
}

const messages: Record<AppErrorCode, string> = {
  validation: "تحقق من الحقول المدخلة وحاول مرة أخرى.",
  unauthorized: "يلزم تسجيل الدخول للمتابعة.",
  forbidden: "ليس لديك صلاحية لتنفيذ هذا الإجراء.",
  not_found: "المحتوى المطلوب غير متاح.",
  conflict: "هذا السجل موجود بالفعل أو تعذر حفظ التغيير.",
  rate_limited: "تم إجراء محاولات كثيرة. انتظر قليلاً ثم حاول مجدداً.",
  backend: "تعذر إكمال العملية الآن. حاول مرة أخرى لاحقاً.",
  not_configured: "هذه الخدمة غير مهيأة على الخادم.",
};

export function normalizePocketBaseError(error: unknown): AppError {
  if (error instanceof AppError) {
    return error;
  }

  if (!(error instanceof ClientResponseError)) {
    return new AppError("backend", messages.backend);
  }

  const status = error.status;
  const code: AppErrorCode =
    status === 400 || status === 422
      ? "validation"
      : status === 401
        ? "unauthorized"
        : status === 403
          ? "forbidden"
          : status === 404
            ? "not_found"
            : status === 409
              ? "conflict"
              : status === 429
                ? "rate_limited"
                : "backend";

  const fieldErrors: Record<string, string> = {};
  const data = error.response?.data;
  if (data && typeof data === "object" && !Array.isArray(data)) {
    for (const [field, value] of Object.entries(data)) {
      if (typeof value === "string" && field.length <= 80) {
        fieldErrors[field] = value;
      }
    }
  }

  return new AppError(code, messages[code], {
    status,
    fieldErrors,
    upstreamStatus: status,
  });
}

export const normalizeRepositoryError = normalizePocketBaseError;
