import { isActionError, isInputError } from "astro:actions";

export type AccountFieldErrors = Record<string, string>;

export function accountFieldErrors(error: unknown): AccountFieldErrors {
  if (!isInputError(error)) {
    return {};
  }

  const output: AccountFieldErrors = {};
  for (const [field, messages] of Object.entries(error.fields)) {
    if (!messages?.length) {
      continue;
    }
    const message = [...new Set(messages)].join(" ");
    const safeMessage = /\p{Script=Arabic}/u.test(message)
      ? message
      : message.includes("expected string, received null")
        ? "هذا الحقل مطلوب."
        : message.includes("Invalid email")
          ? "أدخل بريداً إلكترونياً صالحاً."
          : "القيمة المدخلة غير صالحة.";
    if (field.includes(".")) {
      const group = field.split(".", 1)[0];
      if (group) {
        output[group] = output[group] ? `${output[group]} ${safeMessage}` : safeMessage;
      }
    } else {
      output[field] = safeMessage;
    }
  }
  return output;
}

export function accountFailureMessage(error: unknown, fallback: string): string {
  if (
    isActionError(error)
    && (error.code === "TOO_MANY_REQUESTS" || error.code === "FORBIDDEN" || error.code === "UNAUTHORIZED")
    && error.message
  ) {
    return error.message.slice(0, 300);
  }
  return fallback;
}
