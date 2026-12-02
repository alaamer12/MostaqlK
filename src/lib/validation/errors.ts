import type { z } from "zod";
import { AppError } from "../errors";

export function zodFieldErrors(error: z.ZodError): Record<string, string> {
  const fieldErrors: Record<string, string> = {};
  for (const issue of error.issues) {
    const key = issue.path.map(String).join(".") || "form";
    if (!(key in fieldErrors)) {
      fieldErrors[key] = issue.message;
    }
  }
  return fieldErrors;
}

export function validationError(error: z.ZodError): AppError {
  return new AppError("validation", "تحقق من الحقول المدخلة وحاول مرة أخرى.", {
    status: 400,
    fieldErrors: zodFieldErrors(error),
  });
}
