import { defineAction } from "astro:actions";
import { AccountRepository } from "../lib/repositories/account.repository";
import { AuthRepository } from "../lib/repositories/auth.repository";
import { LearnerRepository } from "../lib/repositories/learner.repository";
import { LessonRepository } from "../lib/repositories/lesson.repository";
import {
  clearSessionCookie,
  issueSession,
  writeSessionCookie,
} from "../lib/session/session";
import {
  accountDeleteSchema,
  bookmarkSchema,
  csrfSchema,
  onboardingSchema,
  passwordChangeSchema,
  profileSchema,
  progressSchema,
} from "../lib/validation/schemas";
import {
  checkCsrf,
  checkRateLimit,
  requireIdentity,
  throwActionError,
} from "./shared";

export const learner = {
  updateProfile: defineAction({
    accept: "form",
    input: profileSchema.extend({ csrf: csrfSchema }),
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        const identity = requireIdentity(context, "users");
        const auth = new AuthRepository(context.locals.pb);
        await auth.updateDisplayName(identity.userId, input.displayName);
        context.locals.session.identity = {
          ...identity,
          displayName: input.displayName,
        };
        return { displayName: input.displayName, redirectTo: "/profile" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  changePassword: defineAction({
    accept: "form",
    input: passwordChangeSchema.extend({ csrf: csrfSchema }),
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        checkRateLimit(context, "password-change", 5, 15 * 60 * 1000);
        const identity = requireIdentity(context, "users");
        const auth = new AuthRepository(context.locals.pb);
        await auth.changePassword(identity.userId, input.currentPassword, input.newPassword);
        const refreshed = await auth.signIn(identity.email, input.newPassword);
        const fact = issueSession("users", refreshed.token, refreshed.record);
        writeSessionCookie(context, fact);
        context.locals.session = fact;
        return { changed: true, redirectTo: "/profile/security" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  deleteAccount: defineAction({
    accept: "form",
    input: accountDeleteSchema.extend({ csrf: csrfSchema }),
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        checkRateLimit(context, "account-delete", 3, 15 * 60 * 1000);
        const identity = requireIdentity(context, "users");
        const accounts = new AccountRepository(context.locals.pb);
        await accounts.deleteLearnerAccount(identity.userId, input.email, input.password);
        context.locals.pb.authStore.clear();
        const fact = {
          identity: null,
          csrf: context.locals.session.csrf,
          expired: false,
          setCookie: clearSessionCookie(),
        };
        writeSessionCookie(context, fact);
        context.locals.session = fact;
        return { deleted: true, redirectTo: "/" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  completeOnboarding: defineAction({
    accept: "form",
    input: onboardingSchema.extend({ csrf: csrfSchema }),
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        const identity = requireIdentity(context, "users");
        const learners = new LearnerRepository(context.locals.pb);
        await learners.savePreferences(identity.userId, input);
        return { redirectTo: "/profile" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  updateProgress: defineAction({
    accept: "form",
    input: progressSchema.extend({ csrf: csrfSchema }),
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        const identity = requireIdentity(context, "users");
        const learners = new LearnerRepository(context.locals.pb);
        const activity = await learners.upsertProgress(identity.userId, input);
        const lesson = await new LessonRepository(context.locals.pb).getPublishedById(input.lessonId);
        return {
          status: activity.status,
          positionSec: activity.positionSec,
          completedAt: activity.completedAt,
          redirectTo: `/watch/${lesson.slug}`,
        };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  toggleBookmark: defineAction({
    accept: "form",
    input: bookmarkSchema.extend({ csrf: csrfSchema }),
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        const identity = requireIdentity(context, "users");
        const learners = new LearnerRepository(context.locals.pb);
        const result = await learners.toggleBookmark(identity.userId, input.lessonId);
        const lesson = await new LessonRepository(context.locals.pb).getPublishedById(input.lessonId);
        return { ...result, redirectTo: `/watch/${lesson.slug}` };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),
};
