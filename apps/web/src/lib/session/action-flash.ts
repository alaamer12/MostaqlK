import { createHmac, randomBytes, timingSafeEqual } from "node:crypto";
import type { getActionContext } from "astro:actions";
import { z } from "zod";
import { SESSION_COOKIE_SECURE, SESSION_SECRET } from "../env/server";
import { isProductionBehavior } from "../env/mode";
import { AppError } from "../errors";

export type SerializedActionResult = ReturnType<ReturnType<typeof getActionContext>["serializeActionResult"]>;

const cookieName = "mostaqlk_action_flash";
const lifetimeSec = 60;
const developmentSecret = randomBytes(32);
const payloadSchema = z.strictObject({
  action: z.string().min(1).max(160),
  exp: z.number().int().positive(),
  result: z.unknown(),
});

function secret(): Buffer {
  if (SESSION_SECRET) return Buffer.from(SESSION_SECRET, "utf8");
  if (isProductionBehavior()) {
    throw new AppError("not_configured", "إعداد الجلسة الآمنة مفقود على الخادم.", { status: 503 });
  }
  return developmentSecret;
}

function sign(body: string): string {
  return createHmac("sha256", secret()).update(body).digest("base64url");
}

function serialize(value: string, maxAgeSec: number): string {
  return `${cookieName}=${value}; Path=/; HttpOnly; SameSite=Lax; Max-Age=${maxAgeSec}${SESSION_COOKIE_SECURE ? "; Secure" : ""}`;
}

export function createActionFlashCookie(
  action: string,
  result: SerializedActionResult,
): string {
  const payload = {
    action,
    exp: Math.floor(Date.now() / 1000) + lifetimeSec,
    result,
  };
  const body = Buffer.from(JSON.stringify(payload), "utf8").toString("base64url");
  return serialize(`v1.${body}.${sign(body)}`, lifetimeSec);
}

export function readActionFlash(value: string | undefined): {
  action: string;
  result: SerializedActionResult;
} | null {
  if (!value) return null;
  const parts = value.split(".");
  if (parts.length !== 3 || parts[0] !== "v1") return null;
  const body = parts[1];
  const signature = parts[2];
  if (!body || !signature) return null;
  const expected = Buffer.from(sign(body), "utf8");
  const received = Buffer.from(signature, "utf8");
  if (expected.length !== received.length || !timingSafeEqual(expected, received)) return null;
  try {
    const parsed = payloadSchema.safeParse(JSON.parse(Buffer.from(body, "base64url").toString("utf8")));
    if (!parsed.success || parsed.data.exp <= Math.floor(Date.now() / 1000)) return null;
    return {
      action: parsed.data.action,
      result: parsed.data.result as SerializedActionResult,
    };
  } catch {
    return null;
  }
}

export function clearActionFlashCookie(): string {
  return serialize("", 0);
}
