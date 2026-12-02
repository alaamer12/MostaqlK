import { safeReturnPath } from "../../../lib/session/session";

export interface SafeAccountFormValues {
  displayName: string;
  email: string;
  returnTo: string;
  platforms: string[];
  interests: string[];
  topics: string[];
  level: string;
}

const emptyValues = (): SafeAccountFormValues => ({
  displayName: "",
  email: "",
  returnTo: "",
  platforms: [],
  interests: [],
  topics: [],
  level: "",
});

function cleanText(value: FormDataEntryValue | null, maxLength: number): string {
  return typeof value === "string" ? value.trim().slice(0, maxLength) : "";
}

function cleanIds(form: FormData, name: string): string[] {
  const values = form.getAll(name)
    .filter((value): value is string => typeof value === "string")
    .map((value) => value.trim())
    .filter((value) => /^[a-z0-9]{15}$/.test(value));
  return [...new Set(values)].slice(0, 16);
}

export function accountReturnPath(value: unknown, fallback: string): string {
  const candidate = safeReturnPath(value, fallback);
  try {
    const parsed = new URL(candidate, "http://mostaqlk.local");
    if (parsed.origin !== "http://mostaqlk.local" || parsed.pathname.startsWith("//")) {
      return fallback;
    }
  } catch {
    return fallback;
  }
  return candidate;
}

/**
 * Reads only non-secret values that are safe to redisplay after a failed POST.
 * Passwords, CSRF values, files, and unknown fields are deliberately ignored.
 */
export async function readSafeAccountForm(request: Request): Promise<SafeAccountFormValues> {
  if (request.method !== "POST") {
    return emptyValues();
  }

  try {
    const form = await request.clone().formData();
    return {
      displayName: cleanText(form.get("displayName"), 80),
      email: cleanText(form.get("email"), 254).toLowerCase(),
      returnTo: cleanText(form.get("returnTo"), 2048),
      platforms: cleanIds(form, "platforms"),
      interests: cleanIds(form, "interests"),
      topics: cleanIds(form, "topics"),
      level: cleanText(form.get("level"), 15),
    };
  } catch {
    return emptyValues();
  }
}
