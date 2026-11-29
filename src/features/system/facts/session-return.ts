import { safeReturnPath } from "../../../lib/session/session";

export interface SessionReturn {
  href: string;
  destinationLabel: string;
}

const fallbackReturn = "/profile";
const validationOrigin = "https://mostaqlk.local";

function isProtectedDestination(pathname: string): boolean {
  const learnerDestination =
    pathname === "/profile" ||
    pathname.startsWith("/profile/") ||
    pathname === "/account" ||
    pathname.startsWith("/account/") ||
    pathname === "/onboarding";
  const staffDestination =
    (pathname === "/studio" || pathname.startsWith("/studio/")) && pathname !== "/studio/signin";
  return learnerDestination || staffDestination;
}

function fallback(): SessionReturn {
  return {
    href: `/signin?${new URLSearchParams({ returnTo: fallbackReturn }).toString()}`,
    destinationLabel: "صفحة الحساب",
  };
}

export function resolveSessionReturn(value: unknown): SessionReturn {
  const candidate = safeReturnPath(value, fallbackReturn);

  try {
    const parsed = new URL(candidate, validationOrigin);
    if (parsed.origin !== validationOrigin || parsed.username || parsed.password) {
      return fallback();
    }

    const decodedPath = decodeURIComponent(parsed.pathname);
    if (decodedPath.startsWith("//") || decodedPath.includes("\\")) {
      return fallback();
    }
    if (!isProtectedDestination(decodedPath)) {
      return fallback();
    }

    const staffDestination = decodedPath === "/studio" || decodedPath.startsWith("/studio/");
    const signInPath = staffDestination ? "/studio/signin" : "/signin";
    return {
      href: `${signInPath}?${new URLSearchParams({ returnTo: candidate }).toString()}`,
      destinationLabel: staffDestination ? "لوحة المحرر" : "صفحة الحساب",
    };
  } catch {
    return fallback();
  }
}
