import { defineMiddleware } from "astro:middleware";
import type { APIContext } from "astro";
import { getActionContext } from "astro:actions";
import { randomBytes } from "node:crypto";
import { APP_ENV } from "./lib/env/server";
import { resolveSession, safeReturnPath } from "./lib/session/session";
import type { SessionFact } from "./lib/session/session";
import {
  clearActionFlashCookie,
  createActionFlashCookie,
  readActionFlash,
} from "./lib/session/action-flash";

const privatePrefixes = ["/profile", "/account", "/onboarding", "/studio", "/signin", "/signup", "/forgot-password", "/401", "/403", "/session-expired"];
const assetPrefixes = ["/_astro", "/images", "/fonts", "/favicon", "/apple-touch-icon", "/manifest.webmanifest", "/opengraph-image"];

function addHeaders(response: Response, fact?: SessionFact, nonce = ""): Response {
  if (fact?.setCookie) {
    response.headers.append("Set-Cookie", fact.setCookie);
  }
  response.headers.set("X-Content-Type-Options", "nosniff");
  response.headers.set("Referrer-Policy", "strict-origin-when-cross-origin");
  response.headers.set("X-Frame-Options", "DENY");
  response.headers.set("Cross-Origin-Resource-Policy", "same-origin");
  response.headers.set("X-Permitted-Cross-Domain-Policies", "none");
  response.headers.set("Permissions-Policy", "camera=(), microphone=(), geolocation=()");
  const connect = APP_ENV === "development" ? "'self' ws: wss:" : "'self'";
  response.headers.set(
    "Content-Security-Policy",
    `default-src 'self'; img-src 'self' data: https:; media-src 'self' https:; font-src 'self'; style-src 'self' 'unsafe-inline'; script-src 'self' 'nonce-${nonce}'; connect-src ${connect}; frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'`,
  );
  return response;
}

function redirect(context: APIContext, path: string, fact: SessionFact, nonce: string): Response {
  const response = addHeaders(context.redirect(path), fact, nonce);
  response.headers.append("Set-Cookie", clearActionFlashCookie());
  response.headers.set("X-Robots-Tag", "noindex, nofollow");
  return response;
}

function referrerPath(context: APIContext): string {
  const referer = context.request.headers.get("referer");
  if (!referer) return "/";
  try {
    const url = new URL(referer, context.url);
    if (url.origin !== context.url.origin) return "/";
    return safeReturnPath(`${url.pathname}${url.search}`, "/");
  } catch {
    return "/";
  }
}

function actionRedirect(result: unknown): string | null {
  if (!result || typeof result !== "object" || !("data" in result)) return null;
  const data = result.data;
  if (!data || typeof data !== "object" || !("redirectTo" in data)) return null;
  const value = data.redirectTo;
  return typeof value === "string" ? safeReturnPath(value, "") || null : null;
}

async function actionFormFallback(context: APIContext, actionName: string): Promise<string | null> {
  if (!actionName.startsWith("studio.")) return null;
  try {
    const form = await context.request.clone().formData();
    const id = form.get("id");
    const lesson = form.get("lesson");
    const release = form.get("release");
    const validId = (value: FormDataEntryValue | null): value is string => typeof value === "string" && /^[a-z0-9]{15}$/.test(value);
    if (actionName === "studio.saveLesson") {
      return validId(id) ? `/studio/lessons/${id}` : "/studio/lessons/new";
    }
    if (actionName === "studio.saveChapter" || actionName === "studio.deleteChapter") {
      return validId(lesson) ? `/studio/lessons/${lesson}` : "/studio/lessons";
    }
    if (actionName === "studio.saveRelease") {
      return validId(id) ? `/studio/releases/${id}` : "/studio/releases/new";
    }
    if (actionName === "studio.saveArtifact" || actionName === "studio.deleteArtifact") {
      return validId(release) ? `/studio/releases/${release}` : "/studio/releases";
    }
  } catch {
    return null;
  }
  return null;
}

const actionFallbacks: Record<string, string> = {
  "auth.signIn": "/signin",
  "auth.signUp": "/signup",
  "auth.staffSignIn": "/studio/signin",
  "auth.logout": "/",
  "contact.send": "/contact",
  "learner.completeOnboarding": "/onboarding",
  "learner.updateProfile": "/profile",
  "learner.changePassword": "/profile/security",
  "learner.deleteAccount": "/account/delete",
  "studio.saveLesson": "/studio/lessons",
  "studio.deleteLesson": "/studio/lessons",
  "studio.saveChapter": "/studio/lessons",
  "studio.deleteChapter": "/studio/lessons",
  "studio.savePlatform": "/studio/taxonomy",
  "studio.deletePlatform": "/studio/taxonomy",
  "studio.saveInterest": "/studio/taxonomy",
  "studio.deleteInterest": "/studio/taxonomy",
  "studio.saveTopic": "/studio/taxonomy",
  "studio.deleteTopic": "/studio/taxonomy",
  "studio.saveLevel": "/studio/taxonomy",
  "studio.deleteLevel": "/studio/taxonomy",
  "studio.saveRelease": "/studio/releases",
  "studio.deleteRelease": "/studio/releases",
  "studio.saveArtifact": "/studio/releases",
  "studio.deleteArtifact": "/studio/releases",
};

export const onRequest = defineMiddleware(async (context, next) => {
  const path = context.url.pathname;
  const nonce = randomBytes(16).toString("base64");
  context.locals.nonce = nonce;
  if (assetPrefixes.some((prefix) => path === prefix || path.startsWith(`${prefix}/`)) || path === "/robots.txt" || path === "/sitemap.xml" || path.startsWith("/api/")) {
    return addHeaders(await next(), undefined, nonce);
  }

  const session = await resolveSession(context.request);
  context.locals.session = session.fact;
  context.locals.pb = session.client;

  const actionContext = getActionContext(context);
  if (actionContext.action?.calledFrom === "form") {
    const action = actionContext.action;
    const formFallback = await actionFormFallback(context, action.name);
    const result = await action.handler();
    actionContext.setActionResult(action.name, actionContext.serializeActionResult(result));
    const response = addHeaders(context.redirect(actionRedirect(result) ?? formFallback ?? actionFallbacks[action.name] ?? referrerPath(context)), session.fact, nonce);
    response.headers.append("Set-Cookie", createActionFlashCookie(action.name, actionContext.serializeActionResult(result)));
    return response;
  }

  const flash = readActionFlash(context.cookies.get("mostaqlk_action_flash")?.value);
  if (flash) {
    actionContext.setActionResult(flash.action, flash.result);
  }

  const isLearnerRoute = path === "/onboarding" || path.startsWith("/profile") || path.startsWith("/account");
  const isStudioRoute = path.startsWith("/studio") && path !== "/studio/signin";
  const returnTo = encodeURIComponent(`${path}${context.url.search}`);

  if (isLearnerRoute) {
    if (!session.fact.identity) {
      const destination = session.fact.expired
        ? `/session-expired?returnTo=${returnTo}`
        : `/signin?returnTo=${returnTo}`;
      return redirect(context, destination, session.fact, nonce);
    }
    if (session.fact.identity.collection !== "users") {
      return redirect(context, "/403", session.fact, nonce);
    }
  }

  if (isStudioRoute) {
    if (!session.fact.identity) {
      const destination = session.fact.expired
        ? `/session-expired?returnTo=${returnTo}`
        : `/studio/signin?returnTo=${returnTo}`;
      return redirect(context, destination, session.fact, nonce);
    }
    if (session.fact.identity.collection !== "staff") {
      return redirect(context, "/403", session.fact, nonce);
    }
  }

  if ((path === "/signin" || path === "/signup") && session.fact.identity?.collection === "users") {
    return redirect(context, "/profile", session.fact, nonce);
  }
  if (path === "/studio/signin" && session.fact.identity?.collection === "staff") {
    return redirect(context, "/studio", session.fact, nonce);
  }

  const response = await next();
  if (privatePrefixes.some((prefix) => path === prefix || path.startsWith(`${prefix}/`))) {
    response.headers.set("X-Robots-Tag", "noindex, nofollow");
  }
  if (flash) {
    response.headers.append("Set-Cookie", clearActionFlashCookie());
  }
  return addHeaders(response, session.fact, nonce);
});
