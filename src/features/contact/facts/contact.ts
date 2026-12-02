import { isInputError } from "astro:actions";
import type { $ZodIssue } from "zod/v4/core";

export const contactReasons = [
  { value: "general", label: "استفسار عام" },
  { value: "support", label: "مشكلة في التطبيق أو الموقع" },
  { value: "password-recovery", label: "استعادة كلمة المرور بمساعدة الدعم" },
  { value: "feedback", label: "ملاحظة أو اقتراح" },
  { value: "content", label: "سؤال أو اقتراح عن الدروس" },
] as const;

export type ContactReason = (typeof contactReasons)[number]["value"];
export type ContactFieldName = "name" | "email" | "reason" | "subject" | "message";
export type ContactFormBranch = "initial" | "invalid" | "failure" | "rate-limited" | "success";
export type ContactFieldErrors = Partial<Record<ContactFieldName, string>>;

export interface ContactFormValues {
  name: string;
  email: string;
  reason: ContactReason;
  subject: string;
  message: string;
}

export type ContactFormResult =
  | { data: { accepted: boolean }; error: undefined }
  | { data: undefined; error: { code: string } }
  | undefined;

export interface ContactFormFact {
  branch: ContactFormBranch;
  csrf: string;
  values: ContactFormValues;
  fieldErrors: ContactFieldErrors;
  firstInvalidField: ContactFieldName | null;
  notice: "csrf" | null;
  recoveryRequested: boolean;
}

const fieldOrder: readonly ContactFieldName[] = [
  "name",
  "email",
  "reason",
  "subject",
  "message",
];

const fieldLimits: Record<ContactFieldName, number> = {
  name: 80,
  email: 254,
  reason: 32,
  subject: 120,
  message: 5000,
};

const requiredMessages: Record<ContactFieldName, string> = {
  name: "اكتب اسمك.",
  email: "أدخل بريدك الإلكتروني.",
  reason: "اختر سبب التواصل.",
  subject: "اكتب عنواناً قصيراً للرسالة.",
  message: "اكتب رسالتك.",
};

const maximumMessages: Record<ContactFieldName, string> = {
  name: "الاسم يجب ألا يتجاوز 80 حرفاً.",
  email: "البريد الإلكتروني يجب ألا يتجاوز 254 حرفاً.",
  reason: "اختر سبباً من القائمة المتاحة.",
  subject: "العنوان يجب ألا يتجاوز 120 حرفاً.",
  message: "الرسالة يجب ألا تتجاوز 5000 حرف.",
};

function isContactField(value: unknown): value is ContactFieldName {
  return typeof value === "string" && fieldOrder.includes(value as ContactFieldName);
}

function isContactReason(value: string): value is ContactReason {
  return contactReasons.some((reason) => reason.value === value);
}

function readValue(form: FormData, field: ContactFieldName): string {
  const value = form.get(field);
  return typeof value === "string" ? value.slice(0, fieldLimits[field]) : "";
}

function issueMessage(field: ContactFieldName, issue: $ZodIssue): string {
  if (issue.code === "invalid_type") {
    return requiredMessages[field];
  }
  if (issue.code === "too_big") {
    return maximumMessages[field];
  }
  if (field === "email" && issue.code === "invalid_format") {
    return "أدخل بريداً إلكترونياً صحيحاً بالصيغة المعتادة.";
  }
  if (field === "reason") {
    return "اختر سبباً من القائمة المتاحة.";
  }
  if (field === "name" && issue.code === "too_small") {
    return "اكتب اسماً من حرفين على الأقل.";
  }
  if (field === "subject" && issue.code === "too_small") {
    return "اكتب عنواناً من 3 أحرف على الأقل.";
  }
  if (field === "message" && issue.code === "too_small") {
    return "اكتب رسالة من 20 حرفاً على الأقل، مع التفاصيل التي تساعدنا.";
  }
  return "تحقق من هذا الحقل وحاول مجدداً.";
}

function readFieldErrors(issues: readonly $ZodIssue[]): {
  fieldErrors: ContactFieldErrors;
  csrfInvalid: boolean;
} {
  const fieldErrors: ContactFieldErrors = {};
  let csrfInvalid = false;

  for (const issue of issues) {
    const field = issue.path[0];
    if (field === "csrf") {
      csrfInvalid = true;
      continue;
    }
    if (field === "website" || !isContactField(field)) {
      continue;
    }
    if (!fieldErrors[field]) {
      fieldErrors[field] = issueMessage(field, issue);
    }
  }

  return { fieldErrors, csrfInvalid };
}

function emptyValues(reason: ContactReason = "general"): ContactFormValues {
  return {
    name: "",
    email: "",
    reason,
    subject: "",
    message: "",
  };
}

export async function readContactFormFact(input: {
  request: Request;
  result: ContactFormResult;
  csrf: string;
  queryReason: string | null;
}): Promise<ContactFormFact> {
  const queryReason = input.queryReason === "password-recovery"
    ? "password-recovery"
    : "general";

  if (!input.result) {
    const values = emptyValues(queryReason);
    return {
      branch: "initial",
      csrf: input.csrf,
      values,
      fieldErrors: {},
      firstInvalidField: null,
      notice: null,
      recoveryRequested: values.reason === "password-recovery",
    };
  }

  let form = new FormData();
  try {
    form = await input.request.formData();
  } catch {
    // A malformed or already-consumed body must not hide the safe server result.
  }

  const submittedReason = readValue(form, "reason");
  const reason = isContactReason(submittedReason)
    ? submittedReason
    : queryReason;
  const values: ContactFormValues = {
    name: readValue(form, "name"),
    email: readValue(form, "email"),
    reason,
    subject: readValue(form, "subject"),
    message: readValue(form, "message"),
  };

  if (input.result.data?.accepted) {
    return {
      branch: "success",
      csrf: input.csrf,
      values: emptyValues(),
      fieldErrors: {},
      firstInvalidField: null,
      notice: null,
      recoveryRequested: reason === "password-recovery",
    };
  }

  const error = input.result.error;
  if (!error) {
    return {
      branch: "failure",
      csrf: input.csrf,
      values,
      fieldErrors: {},
      firstInvalidField: null,
      notice: null,
      recoveryRequested: values.reason === "password-recovery",
    };
  }

  if (error.code === "TOO_MANY_REQUESTS") {
    return {
      branch: "rate-limited",
      csrf: input.csrf,
      values,
      fieldErrors: {},
      firstInvalidField: null,
      notice: null,
      recoveryRequested: values.reason === "password-recovery",
    };
  }

  if (isInputError(error)) {
    const { fieldErrors, csrfInvalid } = readFieldErrors(error.issues);
    return {
      branch: "invalid",
      csrf: input.csrf,
      values,
      fieldErrors,
      firstInvalidField: fieldOrder.find((field) => fieldErrors[field]) ?? null,
      notice: csrfInvalid ? "csrf" : null,
      recoveryRequested: values.reason === "password-recovery",
    };
  }

  return {
    branch: "failure",
    csrf: input.csrf,
    values,
    fieldErrors: {},
    firstInvalidField: null,
    notice: error.code === "FORBIDDEN" ? "csrf" : null,
    recoveryRequested: values.reason === "password-recovery",
  };
}
