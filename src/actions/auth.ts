import { defineAction } from "astro:actions";
import { z } from "zod";
import { AuthRepository } from "../lib/repositories/auth.repository";
import {
  clearSessionCookie,
  issueSession,
  safeReturnPath,
  writeSessionCookie,
} from "../lib/session/session";
import {
  checkCsrf,
  checkRateLimit,
  throwActionError,
} from "./shared";
import {
  csrfSchema,
  returnToSchema,
  signInSchema,
  signUpSchema,
  staffSignInSchema,
} from "../lib/validation/schemas";

const learnerSignInSchema = signInSchema.extend({ csrf: csrfSchema, returnTo: returnToSchema });
const learnerSignUpSchema = signUpSchema.extend({ csrf: csrfSchema, returnTo: returnToSchema });
const staffSchema = staffSignInSchema.extend({ csrf: csrfSchema, returnTo: returnToSchema });

export const auth = {
  signIn: defineAction({
    accept: "form",
    input: learnerSignInSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        checkRateLimit(context, "learner-signin", 5, 15 * 60 * 1000);
        const auth = new AuthRepository(context.locals.pb);
        const result = await auth.signIn(input.email, input.password);
        const fact = issueSession("users", result.token, result.record);
        writeSessionCookie(context, fact);
        context.locals.session = fact;
        return { redirectTo: safeReturnPath(input.returnTo), displayName: fact.identity?.displayName ?? "" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  signUp: defineAction({
    accept: "form",
    input: learnerSignUpSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        checkRateLimit(context, "learner-signup", 3, 60 * 60 * 1000);
        const auth = new AuthRepository(context.locals.pb);
        const result = await auth.signUp({
          displayName: input.displayName,
          email: input.email,
          password: input.password,
        });
        const fact = issueSession("users", result.token, result.record);
        writeSessionCookie(context, fact);
        context.locals.session = fact;
        return { redirectTo: safeReturnPath(input.returnTo, "/onboarding"), displayName: fact.identity?.displayName ?? "" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  staffSignIn: defineAction({
    accept: "form",
    input: staffSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        checkRateLimit(context, "staff-signin", 5, 15 * 60 * 1000);
        const auth = new AuthRepository(context.locals.pb);
        const result = await auth.signInStaff(input.email, input.password);
        const fact = issueSession("staff", result.token, result.record);
        writeSessionCookie(context, fact);
        context.locals.session = fact;
        return { redirectTo: safeReturnPath(input.returnTo, "/studio"), displayName: fact.identity?.displayName ?? "" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  logout: defineAction({
    accept: "form",
    input: z.strictObject({ csrf: csrfSchema }),
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        context.locals.pb.authStore.clear();
        const fact = {
          identity: null,
          csrf: context.locals.session.csrf,
          expired: false,
          setCookie: clearSessionCookie(),
        };
        writeSessionCookie(context, fact);
        context.locals.session = fact;
        return { redirectTo: "/" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),
};
