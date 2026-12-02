import {
  isPortAvailable,
  launchServer,
  stopServer,
  waitForHealth,
} from "./support.mjs";
import { expect, expectEqual } from "./support.mjs";

export async function verifyRestartPersistence(ctx) {
  const { h, actors, seed, fixtures, credentials, server } = ctx;

  await h.check("persistence.process", "PocketBase stops before a same-data restart", async () => {
    const stopped = await stopServer(ctx.child);
    ctx.child = null;
    expectEqual(stopped.forced, false, "forced server termination flag");
    expectEqual(await isPortAvailable(ctx.port), true, "localhost port released after stop");
  }, { restarts: 1 });

  await h.check("persistence.process", "PocketBase restarts against the same temporary data directory", async () => {
    ctx.child = await launchServer(server);
    await waitForHealth(ctx.baseUrl, ctx.child);
  }, { restarts: 1 });

  for (const [label, collection, credential] of [
    ["learner A", "users", credentials.learnerA],
    ["learner B", "users", credentials.learnerB],
    ["staff", "staff", credentials.staff],
    ["superuser", "_superusers", credentials.superuser],
  ]) {
    await h.check("persistence.authentication", `${label} authentication still works after restart`, async () => {
      const client = label === "learner A"
        ? actors.learnerA
        : label === "learner B"
          ? actors.learnerB
          : label === "staff"
            ? actors.staff
            : actors.superuser;
      const auth = await client.collection(collection).authWithPassword(credential.email, credential.password);
      expect(auth.token, `${label} auth token was empty`);
      expect(auth.record.id, `${label} auth record id was empty`);
    }, { authenticated: 1 });
  }

  await h.check("persistence.content", "published lesson and release rows survive restart", async () => {
    const lesson = await actors.anonymous.collection("lessons").getOne(seed.lessons[0].id);
    const release = await actors.anonymous.collection("app_releases").getOne(seed.release.id);
    const artifacts = await actors.anonymous.collection("release_artifacts").getFullList({
      filter: actors.anonymous.filter("release = {:release}", { release: seed.release.id }),
    });
    expectEqual(lesson.id, seed.lessons[0].id, "persisted lesson id");
    expectEqual(release.id, seed.release.id, "persisted release id");
    expectEqual(artifacts.length, 2, "persisted artifact count");
  }, { lessons: 1, releases: 1, artifacts: 2 });

  await h.check("persistence.contact", "contact message and server-managed fields survive restart", async () => {
    const contact = await actors.superuser.collection("contact_messages").getOne(fixtures.contact.id);
    expectEqual(contact.status, "resolved", "persisted contact status");
    expectEqual(contact.locale, "ar", "persisted contact locale");
    expectEqual(contact.subject, fixtures.contact.subject, "persisted contact subject");
  }, { contacts: 1 });

  await h.check("persistence.identity", "learner and staff identity rows survive restart", async () => {
    const learnerA = await actors.superuser.collection("users").getOne(actors.learnerA.authStore.record.id);
    const learnerB = await actors.superuser.collection("users").getOne(actors.learnerB.authStore.record.id);
    const staff = await actors.superuser.collection("staff").getOne(fixtures.staff.id);
    expectEqual(learnerA.id, actors.learnerA.authStore.record.id, "persisted learner A id");
    expectEqual(learnerB.id, actors.learnerB.authStore.record.id, "persisted learner B id");
    expectEqual(staff.id, fixtures.staff.id, "persisted staff id");
  }, { users: 2, staff: 1 });

  await h.check("persistence.learner-data", "learner-owned rows and relationships survive restart", async () => {
    const preferenceA = await actors.learnerA.collection("learner_preferences").getOne(fixtures.preferenceA.id);
    const preferenceB = await actors.learnerB.collection("learner_preferences").getOne(fixtures.preferenceB.id);
    const activityA = await actors.learnerA.collection("lesson_activity").getOne(fixtures.activityA.id);
    const activityB = await actors.learnerB.collection("lesson_activity").getOne(fixtures.activityB.id);
    const bookmarkA = await actors.learnerA.collection("lesson_bookmarks").getOne(fixtures.bookmarkA.id);
    const bookmarkB = await actors.learnerB.collection("lesson_bookmarks").getOne(fixtures.bookmarkB.id);
    expectEqual(preferenceA.user, actors.learnerA.authStore.record.id, "persisted preference A owner");
    expectEqual(preferenceB.user, actors.learnerB.authStore.record.id, "persisted preference B owner");
    expectEqual(activityA.positionSec, 0, "persisted activity A position");
    expectEqual(activityA.status, "completed", "persisted activity A status");
    expectEqual(activityB.user, actors.learnerB.authStore.record.id, "persisted activity B owner");
    expectEqual(bookmarkA.user, actors.learnerA.authStore.record.id, "persisted bookmark A owner");
    expectEqual(bookmarkB.user, actors.learnerB.authStore.record.id, "persisted bookmark B owner");
  }, { preferences: 2, activity: 2, bookmarks: 2 });

  await h.check("persistence.relationships", "referenced lesson activity and bookmark rows survive restart", async () => {
    const activity = await actors.learnerA.collection("lesson_activity").getOne(fixtures.activityReferenced.id);
    const bookmark = await actors.learnerA.collection("lesson_bookmarks").getOne(fixtures.bookmarkReferenced.id);
    expectEqual(activity.lesson, fixtures.referencedLesson.id, "persisted referenced activity lesson");
    expectEqual(bookmark.lesson, fixtures.referencedLesson.id, "persisted referenced bookmark lesson");
  }, { lessons: 1, activity: 1, bookmarks: 1 });
}
