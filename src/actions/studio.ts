import { defineAction } from "astro:actions";
import { z } from "zod";
import { StudioRepository } from "../lib/repositories/studio.repository";
import {
  chapterSchema,
  csrfSchema,
  experienceLevelSchema,
  interestSchema,
  lessonSchema,
  lessonTopicSchema,
  platformSchema,
  recordIdSchema,
  releaseArtifactSchema,
  releaseSchema,
} from "../lib/validation/schemas";
import {
  checkCsrf,
  checkRateLimit,
  requireIdentity,
  throwActionError,
} from "./shared";

const idField = recordIdSchema.nullish();
const studioLessonSchema = lessonSchema.extend({
  csrf: csrfSchema,
  id: idField,
  poster: z.instanceof(File).nullish(),
  mediaFile: z.instanceof(File).nullish(),
});
const studioChapterSchema = chapterSchema.extend({ csrf: csrfSchema, id: idField });
const studioReleaseSchema = releaseSchema.extend({ csrf: csrfSchema, id: idField });
const studioArtifactSchema = releaseArtifactSchema.extend({ csrf: csrfSchema, id: idField });
const studioPlatformSchema = platformSchema.extend({ csrf: csrfSchema, id: idField });
const studioInterestSchema = interestSchema.extend({ csrf: csrfSchema, id: idField });
const studioTopicSchema = lessonTopicSchema.extend({ csrf: csrfSchema, id: idField });
const studioLevelSchema = experienceLevelSchema.extend({ csrf: csrfSchema, id: idField });
const deleteSchema = z.strictObject({ csrf: csrfSchema, id: recordIdSchema });

export const studio = {
  saveLesson: defineAction({
    accept: "form",
    input: studioLessonSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        checkRateLimit(context, "studio-write", 60, 60 * 1000);
        const identity = requireIdentity(context, "staff");
        const repository = new StudioRepository(context.locals.pb);
        const lesson = await repository.saveLesson(input.id ?? null, input, identity.userId, {
          ...(input.poster ? { poster: input.poster } : {}),
          ...(input.mediaFile ? { mediaFile: input.mediaFile } : {}),
        });
        return { id: lesson.id, redirectTo: `/studio/lessons/${lesson.id}` };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  deleteLesson: defineAction({
    accept: "form",
    input: deleteSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        await new StudioRepository(context.locals.pb).deleteLesson(input.id);
        return { deleted: true, redirectTo: "/studio/lessons" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  saveChapter: defineAction({
    accept: "form",
    input: studioChapterSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        const chapter = await new StudioRepository(context.locals.pb).saveChapter(input.id ?? null, input);
        return { id: chapter.id, redirectTo: `/studio/lessons/${input.lesson}` };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  deleteChapter: defineAction({
    accept: "form",
    input: deleteSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        await new StudioRepository(context.locals.pb).deleteChapter(input.id);
        return { deleted: true, redirectTo: "/studio/lessons" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  savePlatform: defineAction({
    accept: "form",
    input: studioPlatformSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        const row = await new StudioRepository(context.locals.pb).savePlatform(input.id ?? null, input);
        return { id: row.id, redirectTo: "/studio/taxonomy" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  deletePlatform: defineAction({
    accept: "form",
    input: deleteSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        await new StudioRepository(context.locals.pb).deletePlatform(input.id);
        return { deleted: true, redirectTo: "/studio/taxonomy" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  saveInterest: defineAction({
    accept: "form",
    input: studioInterestSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        const row = await new StudioRepository(context.locals.pb).saveInterest(input.id ?? null, input);
        return { id: row.id, redirectTo: "/studio/taxonomy" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  deleteInterest: defineAction({
    accept: "form",
    input: deleteSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        await new StudioRepository(context.locals.pb).deleteInterest(input.id);
        return { deleted: true, redirectTo: "/studio/taxonomy" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  saveTopic: defineAction({
    accept: "form",
    input: studioTopicSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        const row = await new StudioRepository(context.locals.pb).saveTopic(input.id ?? null, input);
        return { id: row.id, redirectTo: "/studio/taxonomy" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  deleteTopic: defineAction({
    accept: "form",
    input: deleteSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        await new StudioRepository(context.locals.pb).deleteTopic(input.id);
        return { deleted: true, redirectTo: "/studio/taxonomy" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  saveLevel: defineAction({
    accept: "form",
    input: studioLevelSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        const row = await new StudioRepository(context.locals.pb).saveLevel(input.id ?? null, input);
        return { id: row.id, redirectTo: "/studio/taxonomy" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  deleteLevel: defineAction({
    accept: "form",
    input: deleteSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        await new StudioRepository(context.locals.pb).deleteLevel(input.id);
        return { deleted: true, redirectTo: "/studio/taxonomy" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  saveRelease: defineAction({
    accept: "form",
    input: studioReleaseSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        const release = await new StudioRepository(context.locals.pb).saveRelease(input.id ?? null, input);
        return { id: release.id, redirectTo: `/studio/releases/${release.id}` };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  deleteRelease: defineAction({
    accept: "form",
    input: deleteSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        await new StudioRepository(context.locals.pb).deleteRelease(input.id);
        return { deleted: true, redirectTo: "/studio/releases" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  saveArtifact: defineAction({
    accept: "form",
    input: studioArtifactSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        const artifact = await new StudioRepository(context.locals.pb).saveArtifact(input.id ?? null, input);
        return { id: artifact.id, redirectTo: `/studio/releases/${input.release}` };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),

  deleteArtifact: defineAction({
    accept: "form",
    input: deleteSchema,
    handler: async (input, context) => {
      try {
        checkCsrf(context, input.csrf);
        requireIdentity(context, "staff");
        await new StudioRepository(context.locals.pb).deleteArtifact(input.id);
        return { deleted: true, redirectTo: "/studio/releases" };
      } catch (error) {
        throwActionError(error);
      }
    },
  }),
};
