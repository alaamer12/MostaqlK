import { createHmac, randomBytes, timingSafeEqual } from "node:crypto";
import { z } from "zod";
import type { APIContext } from "astro";
import {
  APP_CHANNEL,
  SESSION_COOKIE_NAME,
  SESSION_COOKIE_SECURE,
  SESSION_SECRET,
} from "../env/server";
import { isProductionBehavior } from "../env/mode";
import { Collections, type StaffResponse, type UsersResponse } from "../pocketbase/generated";
import { createPocketBaseClient } from "../pocketbase/client";
import type { TypedPocketBase } from "../pocketbase/generated";
import { AppError, normalizePocketBaseError } from "../errors";

const payloadSchema = z.strictObject({
  v: z.literal(1),
  mode: z.enum(["anonymous", "users", "staff"]),
  csrf: z.string().min(32).max(128),
  exp: z.number().int().positive(),
  token: z.string().min(20).max(4096).optional(),
  userId: z.string().regex(/^[a-z0-9]{15}$/).optional(),
});

type SessionPayload = z.infer<typeof payloadSchema>;

/**
 * Channel-isolated cookie name: a canary deployment gets its own session
 * cookie so stable and canary builds on the same host never share or clobber
 * each other's session state. `__Host-` prefixes stay valid — the suffix is
 * appended after the configured name.
 */
const EFFECTIVE_COOKIE_NAME = `${SESSION_COOKIE_NAME}${
  APP_CHANNEL?.trim().toLowerCase() === "canary" ? "_canary" : ""
}`;

export interface SessionIdentity {
  collection: "users" | "staff";
  userId: string;
  displayName: string;
  email: string;
}

export interface SessionFact {
  identity: SessionIdentity | null;
  csrf: string;
  expired: boolean;
  setCookie: string | null;
}

export interface RequestSession {
  fact: SessionFact;
  client: TypedPocketBase;
}

const developmentSecret = randomBytes(32);
const anonymousLifetimeSec = 60 * 60 * 12;
const authLifetimeSec = 60 * 60 * 24 * 7;

function secret(): Buffer {
  if (SESSION_SECRET) {
    return Buffer.from(SESSION_SECRET, "utf8");
  }
  if (isProductionBehavior()) {
    throw new AppError("not_configured", "إعداد الجلسة الآمنة مفقود على الخادم.", { status: 503 });
  }
  return developmentSecret;
}

function sign(payload: string): string {
  return createHmac("sha256", secret()).update(payload).digest("base64url");
}

function serializeCookie(value: string, maxAgeSec: number): string {
  const secure = SESSION_COOKIE_SECURE ? "; Secure" : "";
  return `${EFFECTIVE_COOKIE_NAME}=${value}; Path=/; HttpOnly; SameSite=Lax; Max-Age=${maxAgeSec}${secure}`;
}

function encode(payload: SessionPayload): string {
  const body = Buffer.from(JSON.stringify(payload), "utf8").toString("base64url");
  return `v1.${body}.${sign(body)}`;
}

function decode(value: string): SessionPayload | null {
  const parts = value.split(".");
  if (parts.length !== 3 || parts[0] !== "v1") {
    return null;
  }
  const body = parts[1];
  const signature = parts[2];
  if (!body || !signature) {
    return null;
  }
  const expected = Buffer.from(sign(body), "utf8");
  const received = Buffer.from(signature, "utf8");
  if (expected.length !== received.length || !timingSafeEqual(expected, received)) {
    return null;
  }
  try {
    const parsed = payloadSchema.safeParse(JSON.parse(Buffer.from(body, "base64url").toString("utf8")));
    return parsed.success ? parsed.data : null;
  } catch {
    return null;
  }
}

function anonymousFact(): SessionFact {
  const payload: SessionPayload = {
    v: 1,
    mode: "anonymous",
    csrf: randomBytes(32).toString("base64url"),
    exp: Math.floor(Date.now() / 1000) + anonymousLifetimeSec,
  };
  return {
    identity: null,
    csrf: payload.csrf,
    expired: false,
    setCookie: serializeCookie(encode(payload), anonymousLifetimeSec),
  };
}

export function readSessionCookie(request: Request): string | null {
  const header = request.headers.get("cookie");
  if (!header) {
    return null;
  }
  for (const part of header.split(";")) {
    const separator = part.indexOf("=");
    if (separator === -1) {
      continue;
    }
    if (part.slice(0, separator).trim() === EFFECTIVE_COOKIE_NAME) {
      return part.slice(separator + 1).trim();
    }
  }
  return null;
}

function identityFromRecord(
  collection: "users" | "staff",
  record: UsersResponse | StaffResponse,
): SessionIdentity {
  return {
    collection,
    userId: record.id,
    displayName: record.displayName,
    email: record.email,
  };
}

export async function resolveSession(request: Request): Promise<RequestSession> {
  const client = createPocketBaseClient();
  const cookie = readSessionCookie(request);
  const payload = cookie ? decode(cookie) : null;
  if (!payload) {
    return { fact: anonymousFact(), client };
  }
  if (payload.exp <= Math.floor(Date.now() / 1000)) {
    return { fact: { ...anonymousFact(), expired: payload.mode !== "anonymous" }, client };
  }
  if (payload.mode === "anonymous" || !payload.token || !payload.userId) {
    return {
      fact: { identity: null, csrf: payload.csrf, expired: false, setCookie: null },
      client,
    };
  }

  client.authStore.save(payload.token);
  try {
    const auth = payload.mode === "users"
      ? await client.collection(Collections.Users).authRefresh<UsersResponse>()
      : await client.collection(Collections.Staff).authRefresh<StaffResponse>();
    if (auth.record.id !== payload.userId) {
      client.authStore.clear();
      return { fact: { ...anonymousFact(), expired: true }, client };
    }
    const refreshed: SessionPayload = {
      v: 1,
      mode: payload.mode,
      csrf: payload.csrf,
      exp: Math.floor(Date.now() / 1000) + authLifetimeSec,
      token: auth.token,
      userId: auth.record.id,
    };
    return {
      fact: {
        identity: identityFromRecord(payload.mode, auth.record),
        csrf: payload.csrf,
        expired: false,
        setCookie: serializeCookie(encode(refreshed), authLifetimeSec),
      },
      client,
    };
  } catch (error) {
    client.authStore.clear();
    const normalized = normalizePocketBaseError(error);
    if (normalized.code === "unauthorized" || normalized.code === "forbidden") {
      return { fact: { ...anonymousFact(), expired: true }, client };
    }
    throw normalized;
  }
}

export function issueSession(
  collection: "users" | "staff",
  token: string,
  record: UsersResponse | StaffResponse,
): SessionFact {
  const payload: SessionPayload = {
    v: 1,
    mode: collection,
    csrf: randomBytes(32).toString("base64url"),
    exp: Math.floor(Date.now() / 1000) + authLifetimeSec,
    token,
    userId: record.id,
  };
  return {
    identity: identityFromRecord(collection, record),
    csrf: payload.csrf,
    expired: false,
    setCookie: serializeCookie(encode(payload), authLifetimeSec),
  };
}

export function clearSessionCookie(): string {
  return serializeCookie("", 0);
}

export function writeSessionCookie(
  context: Pick<APIContext, "cookies">,
  fact: SessionFact,
): void {
  if (!fact.setCookie) {
    return;
  }
  const pair = fact.setCookie.split(";", 1)[0];
  if (!pair) {
    return;
  }
  const separator = pair.indexOf("=");
  const value = pair.slice(separator + 1);
  const maxAgeMatch = fact.setCookie.match(/Max-Age=(\d+)/i);
  context.cookies.set(EFFECTIVE_COOKIE_NAME, value, {
    path: "/",
    httpOnly: true,
    secure: SESSION_COOKIE_SECURE,
    sameSite: "lax",
    ...(maxAgeMatch ? { maxAge: Number(maxAgeMatch[1]) } : {}),
  });
}

export function assertCsrf(expected: string, received: FormDataEntryValue | null): void {
  if (typeof received !== "string" || received.length !== expected.length) {
    throw new AppError("forbidden", "انتهت صلاحية النموذج. أعد تحميل الصفحة وحاول مجدداً.", { status: 403 });
  }
  const expectedBuffer = Buffer.from(expected, "utf8");
  const receivedBuffer = Buffer.from(received, "utf8");
  if (!timingSafeEqual(expectedBuffer, receivedBuffer)) {
    throw new AppError("forbidden", "انتهت صلاحية النموذج. أعد تحميل الصفحة وحاول مجدداً.", { status: 403 });
  }
}

export function safeReturnPath(value: unknown, fallback = "/profile"): string {
  if (typeof value !== "string" || !value.startsWith("/") || value.startsWith("//")) {
    return fallback;
  }
  if (/[\\\u0000-\u001f\u007f]/.test(value) || /%(?:2f|5c)/i.test(value)) {
    return fallback;
  }
  const pathname = value.split(/[?#]/, 1)[0];
  return pathname && pathname.startsWith("/") && !pathname.startsWith("//") ? value : fallback;
}
