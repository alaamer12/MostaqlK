import { defineAction } from "astro:actions";
import { ContactRepository } from "../lib/repositories/contact.repository";
import { AppError } from "../lib/errors";
import { sendContactMessage } from "../lib/mail/contact-mailer";
import { contactSchema, csrfSchema } from "../lib/validation/schemas";
import { checkCsrf, checkRateLimit, throwActionError } from "./shared";

export const contact = {
  send: defineAction({
    accept: "form",
    input: contactSchema.extend({ csrf: csrfSchema }),
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        checkRateLimit(context, "contact", 5, 60 * 60 * 1000);
        if (input.website) {
          return { accepted: true, redirectTo: "/contact" };
        }
        const repository = new ContactRepository(context.locals.pb);
        await repository.create(input);
        try {
          await sendContactMessage(input);
        } catch {
          throw new AppError(
            "backend",
            "حُفظت رسالتك، لكن تعذّر إرسال إشعار البريد إلى الفريق. لا تعيد الإرسال؛ يمكنك التواصل لاحقاً إذا احتجت إلى متابعة.",
            { status: 502 },
          );
        }
        return { accepted: true };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),
};
