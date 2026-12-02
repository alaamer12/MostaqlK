import { ActionError } from "astro:actions";
import type { ActionAPIContext, ActionErrorCode } from "astro:actions";
import { normalizePocketBaseError } from "../lib/errors";
import type { AppErrorCode } from "../lib/errors";
import { assertCsrf } from "../lib/session/session";
import type { SessionIdentity } from "../lib/session/session";
import { consumeRateLimit } from "../lib/security/rate-limit";

const actionCodes: Record<AppErrorCode, ActionErrorCode> = {
  validation: "BAD_REQUEST",
  unauthorized: "UNAUTHORIZED",
  forbidden: "FORBIDDEN",
  not_found: "NOT_FOUND",
  conflict: "CONFLICT",
  rate_limited: "TOO_MANY_REQUESTS",
  backend: "INTERNAL_SERVER_ERROR",
  not_configured: "SERVICE_UNAVAILABLE",
};

export function throwActionError(error: unknown): never {
  if (error instanceof ActionError) {
    throw error;
  }
  const normalized = normalizePocketBaseError(error);
  if (normalized.status >= 500) {
    console.error("[action:error]", JSON.stringify({
      code: normalized.code,
      status: normalized.status,
      upstreamStatus: normalized.upstreamStatus,
    }));
  }
  throw new ActionError({
    code: actionCodes[normalized.code],
    message: normalized.message,
  });
}

export function requireIdentity(
  context: ActionAPIContext,
  collection: "users" | "staff",
): SessionIdentity {
  const identity = context.locals.session.identity;
  if (!identity) {
    throw new ActionError({ code: "UNAUTHORIZED", message: "يلزم تسجيل الدخول للمتابعة." });
  }
  if (identity.collection !== collection) {
    throw new ActionError({ code: "FORBIDDEN", message: "ليس لديك صلاحية لتنفيذ هذا الإجراء." });
  }
  return identity;
}

export function checkRateLimit(
  context: ActionAPIContext,
  bucket: string,
  limit: number,
  windowMs: number,
): void {
  const result = consumeRateLimit(`${context.clientAddress}:${bucket}`, limit, windowMs);
  if (!result.allowed) {
    throw new ActionError({
      code: "TOO_MANY_REQUESTS",
      message: `تم إجراء محاولات كثيرة. انتظر ${result.retryAfterSec} ثانية ثم حاول مجدداً.`,
    });
  }
}

export function checkCsrf(context: ActionAPIContext, received: string): void {
  try {
    assertCsrf(context.locals.session.csrf, received);
  } catch (error) {
    throwActionError(error);
  }
}
