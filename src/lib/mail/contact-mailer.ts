import nodemailer from "nodemailer";
import type { Transporter } from "nodemailer";
import {
  CONTACT_RECIPIENT,
  SMTP_FROM,
  SMTP_HOST,
  SMTP_PASSWORD,
  SMTP_PORT,
  SMTP_SECURE,
  SMTP_USER,
} from "../env/server";
import type { ContactInput } from "../validation/schemas";
import { AppError } from "../errors";

let transporter: Transporter | null = null;

function getTransporter(): Transporter {
  if (!SMTP_HOST || !CONTACT_RECIPIENT) {
    throw new AppError("not_configured", "خدمة البريد غير مهيأة على الخادم.", { status: 503 });
  }
  if (!transporter) {
    transporter = nodemailer.createTransport({
      host: SMTP_HOST,
      port: SMTP_PORT,
      secure: SMTP_SECURE,
      auth: SMTP_USER && SMTP_PASSWORD
        ? { user: SMTP_USER, pass: SMTP_PASSWORD }
        : undefined,
    });
  }
  return transporter;
}

export async function sendContactMessage(input: ContactInput): Promise<void> {
  const reasonLabels: Record<ContactInput["reason"], string> = {
    general: "استفسار عام",
    support: "دعم فني",
    "password-recovery": "استعادة كلمة المرور",
    feedback: "ملاحظة",
    content: "محتوى الدروس",
  };
  const subject = `[MostaqlK] ${reasonLabels[input.reason]}: ${input.subject}`;
  const text = [
    `الاسم: ${input.name}`,
    `البريد: ${input.email}`,
    `النوع: ${reasonLabels[input.reason]}`,
    "",
    input.message,
  ].join("\n");

  try {
    await getTransporter().sendMail({
      from: SMTP_FROM,
      to: CONTACT_RECIPIENT,
      replyTo: input.email,
      subject,
      text,
    });
  } catch {
    throw new AppError("backend", "تعذر إرسال الرسالة الآن. حاول مرة أخرى بعد قليل.", {
      status: 502,
    });
  }
}
