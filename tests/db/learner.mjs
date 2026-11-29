import {
  activityPayload,
  preferencesPayload,
} from "./fixtures.mjs";
import { expect, expectEqual } from "./support.mjs";
import { verifyPublicPrivateRows } from "./public.mjs";

export async function runLearnerChecks(ctx) {
  const { h, actors, seed, fixtures, credentials } = ctx;
  const learnerAId = actors.learnerA.authStore.record.id;
  const learnerBId = actors.learnerB.authStore.record.id;

  for (const [label, client, userId] of [
    ["A", actors.learnerA, learnerAId],
    ["B", actors.learnerB, learnerBId],
  ]) {
    await h.check("learner.users", `learner ${label} can list only its own user record`, async () => {
      const rows = await client.collection("users").getList();
      expectEqual(rows.totalItems, 1, `learner ${label} user count`);
      expectEqual(rows.items[0].id, userId, `learner ${label} own id`);
      const viewed = await client.collection("users").getOne(userId);
      expectEqual(viewed.id, userId, `learner ${label} viewed id`);
    }, { rows: 1 });
  }

  await h.check("learner.users", "learner A can update its own profile", async () => {
    const updated = await actors.learnerA.collection("users").update(learnerAId, {
      displayName: `Learner A ${Date.now()}`,
    });
    expectEqual(updated.id, learnerAId, "updated learner A id");
    expectEqual(actors.learnerA.authStore.record.id, learnerAId, "learner A auth record id");
  }, { updated: 1 });

  await h.check("learner.users", "learner A cannot list learner B", async () => {
    const rows = await actors.learnerA.collection("users").getList(1, 50, {
      filter: actors.learnerA.filter("id = {:id}", { id: learnerBId }),
    });
    expectEqual(rows.totalItems, 0, "learner A cross-user list count");
  }, { rows: 0 });
  await h.check("learner.users", "learner B cannot list learner A", async () => {
    const rows = await actors.learnerB.collection("users").getList(1, 50, {
      filter: actors.learnerB.filter("id = {:id}", { id: learnerAId }),
    });
    expectEqual(rows.totalItems, 0, "learner B cross-user list count");
  }, { rows: 0 });

  await h.denied("learner.users", "learner A cannot view learner B", () =>
    actors.learnerA.collection("users").getOne(learnerBId));
  await h.denied("learner.users", "learner A cannot update learner B", () =>
    actors.learnerA.collection("users").update(learnerBId, { displayName: "Cross User Update" }));
  await h.denied("learner.users", "learner A cannot delete learner B", () =>
    actors.learnerA.collection("users").delete(learnerBId));
  await h.denied("learner.users", "learner B cannot view learner A", () =>
    actors.learnerB.collection("users").getOne(learnerAId));
  await h.denied("learner.users", "learner B cannot update learner A", () =>
    actors.learnerB.collection("users").update(learnerAId, { displayName: "Cross User Update" }));
  await h.denied("learner.users", "learner B cannot delete learner A", () =>
    actors.learnerB.collection("users").delete(learnerAId));
  await h.denied("learner.users", "learner A cannot directly delete itself", () =>
    actors.learnerA.collection("users").delete(learnerAId));
  await h.denied("learner.users", "learners cannot self-register as staff", () =>
    actors.learnerA.collection("staff").create({
      email: credentials.staffProvisionAttempt.email,
      password: credentials.staffProvisionAttempt.password,
      passwordConfirm: credentials.staffProvisionAttempt.password,
      displayName: "Learner Staff Attempt",
    }));

  await h.denied("learner.contact", "learners cannot list contact messages", () =>
    actors.learnerA.collection("contact_messages").getList());
  await h.denied("learner.contact", "learners cannot view contact messages", () =>
    actors.learnerA.collection("contact_messages").getOne(fixtures.contact.id));
  await h.denied("learner.contact", "learners cannot update contact messages", () =>
    actors.learnerA.collection("contact_messages").update(fixtures.contact.id, { status: "resolved" }));
  await h.denied("learner.contact", "learners cannot delete contact messages", () =>
    actors.learnerA.collection("contact_messages").delete(fixtures.contact.id));

  await h.check("learner.preferences", "learner A can create its own preferences", async () => {
    fixtures.preferenceA = await actors.learnerA.collection("learner_preferences").create(
      preferencesPayload({ userId: learnerAId, seed }),
    );
    expectEqual(fixtures.preferenceA.user, learnerAId, "preference A owner");
  }, { created: 1 });

  await h.denied("learner.preferences", "duplicate preferences for learner A fail", () =>
    actors.learnerA.collection("learner_preferences").create(preferencesPayload({ userId: learnerAId, seed })));

  await h.check("learner.preferences", "learner A can read and update its own preferences", async () => {
    const viewed = await actors.learnerA.collection("learner_preferences").getOne(fixtures.preferenceA.id);
    expectEqual(viewed.user, learnerAId, "viewed preference A owner");
    const updated = await actors.learnerA.collection("learner_preferences").update(fixtures.preferenceA.id, {
      level: seed.levelDeveloping.id,
    });
    fixtures.preferenceA = updated;
    expectEqual(updated.level, seed.levelDeveloping.id, "updated preference A level");
    const rows = await actors.learnerA.collection("learner_preferences").getList();
    expectEqual(rows.totalItems, 1, "learner A preference count");
  }, { read: 1, updated: 1 });

  await h.check("learner.preferences", "learner B cannot list learner A preferences", async () => {
    const rows = await actors.learnerB.collection("learner_preferences").getList(1, 50, {
      filter: actors.learnerB.filter("user = {:user}", { user: learnerAId }),
    });
    expectEqual(rows.totalItems, 0, "learner B cross-preference list count");
  }, { rows: 0 });
  await h.denied("learner.preferences", "learner B cannot view learner A preferences", () =>
    actors.learnerB.collection("learner_preferences").getOne(fixtures.preferenceA.id));
  await h.denied("learner.preferences", "learner B cannot update learner A preferences", () =>
    actors.learnerB.collection("learner_preferences").update(fixtures.preferenceA.id, { level: seed.levelBeginner.id }));
  await h.denied("learner.preferences", "learner B cannot delete learner A preferences", () =>
    actors.learnerB.collection("learner_preferences").delete(fixtures.preferenceA.id));
  await h.denied("learner.preferences", "learner B cannot create preferences for learner A", () =>
    actors.learnerB.collection("learner_preferences").create(preferencesPayload({ userId: learnerAId, seed })));

  await h.check("learner.preferences", "learner B can create and read its own independent preferences", async () => {
    fixtures.preferenceB = await actors.learnerB.collection("learner_preferences").create(
      preferencesPayload({
        userId: learnerBId,
        seed,
        overrides: {
          platforms: [seed.platformNafezly.id],
          interests: [seed.interestPortfolio.id],
          topics: [seed.topicPortfolio.id],
        },
      }),
    );
    expectEqual(fixtures.preferenceB.user, learnerBId, "preference B owner");
    const rows = await actors.learnerB.collection("learner_preferences").getList();
    expectEqual(rows.totalItems, 1, "learner B preference count");
    expectEqual(rows.items[0].id, fixtures.preferenceB.id, "learner B own preference id");
  }, { created: 1, rows: 1 });

  await h.denied("learner.preferences", "learner A cannot view learner B preferences", () =>
    actors.learnerA.collection("learner_preferences").getOne(fixtures.preferenceB.id));
  await h.denied("learner.preferences", "learner A cannot update learner B preferences", () =>
    actors.learnerA.collection("learner_preferences").update(fixtures.preferenceB.id, { level: seed.levelProfessional.id }));
  await h.denied("learner.preferences", "learner A cannot delete learner B preferences", () =>
    actors.learnerA.collection("learner_preferences").delete(fixtures.preferenceB.id));

  await h.check("learner.activity", "learner A can create completed progress at position zero", async () => {
    fixtures.activityA = await actors.learnerA.collection("lesson_activity").create(
      activityPayload({ userId: learnerAId, lessonId: seed.lessons[0].id }),
    );
    expectEqual(fixtures.activityA.positionSec, 0, "activity A initial position");
    expectEqual(fixtures.activityA.status, "completed", "activity A initial status");
    expect(fixtures.activityA.completedAt, "activity A completion date was empty");
  }, { created: 1, positionSec: 0 });

  await h.denied("learner.activity", "duplicate activity for learner A and the same lesson fails", () =>
    actors.learnerA.collection("lesson_activity").create(
      activityPayload({ userId: learnerAId, lessonId: seed.lessons[0].id }),
    ));

  await h.check("learner.activity", "learner A can read and update completed progress at position zero", async () => {
    const viewed = await actors.learnerA.collection("lesson_activity").getOne(fixtures.activityA.id);
    expectEqual(viewed.positionSec, 0, "viewed activity A position");
    const updated = await actors.learnerA.collection("lesson_activity").update(fixtures.activityA.id, {
      lastViewedAt: new Date(Date.now() + 1000).toISOString(),
      status: "completed",
      positionSec: 0,
      completedAt: fixtures.activityA.completedAt,
    });
    fixtures.activityA = updated;
    expectEqual(updated.positionSec, 0, "updated activity A position");
    expectEqual(updated.status, "completed", "updated activity A status");
    expectEqual(updated.completedAt, viewed.completedAt, "updated activity A completion date");
    const rows = await actors.learnerA.collection("lesson_activity").getList();
    expectEqual(rows.totalItems, 1, "learner A activity count before referenced progress");
  }, { read: 1, updated: 1 });

  await h.check("learner.activity", "learner B cannot list learner A activity", async () => {
    const rows = await actors.learnerB.collection("lesson_activity").getList(1, 50, {
      filter: actors.learnerB.filter("user = {:user}", { user: learnerAId }),
    });
    expectEqual(rows.totalItems, 0, "learner B cross-activity list count");
  }, { rows: 0 });
  await h.denied("learner.activity", "learner B cannot view learner A activity", () =>
    actors.learnerB.collection("lesson_activity").getOne(fixtures.activityA.id));
  await h.denied("learner.activity", "learner B cannot update learner A activity", () =>
    actors.learnerB.collection("lesson_activity").update(fixtures.activityA.id, { positionSec: 1 }));
  await h.denied("learner.activity", "learner B cannot delete learner A activity", () =>
    actors.learnerB.collection("lesson_activity").delete(fixtures.activityA.id));
  await h.denied("learner.activity", "learner B cannot create activity for learner A", () =>
    actors.learnerB.collection("lesson_activity").create(
      activityPayload({ userId: learnerAId, lessonId: seed.lessons[1].id }),
    ));

  await h.check("learner.activity", "learner B can create independent progress", async () => {
    fixtures.activityB = await actors.learnerB.collection("lesson_activity").create(
      activityPayload({
        userId: learnerBId,
        lessonId: seed.lessons[1].id,
        overrides: { status: "in_progress", positionSec: 0, completedAt: "" },
      }),
    );
    expectEqual(fixtures.activityB.user, learnerBId, "activity B owner");
    expectEqual(fixtures.activityB.positionSec, 0, "activity B position");
  }, { created: 1 });
  await h.denied("learner.activity", "learner A cannot view learner B activity", () =>
    actors.learnerA.collection("lesson_activity").getOne(fixtures.activityB.id));
  await h.denied("learner.activity", "learner A cannot update learner B activity", () =>
    actors.learnerA.collection("lesson_activity").update(fixtures.activityB.id, { positionSec: 1 }));
  await h.denied("learner.activity", "learner A cannot delete learner B activity", () =>
    actors.learnerA.collection("lesson_activity").delete(fixtures.activityB.id));

  const duration = seed.lessons[0].durationSec;
  await h.denied("learner.validation", "progress beyond lesson duration is rejected on create", () =>
    actors.learnerA.collection("lesson_activity").create(
      activityPayload({
        userId: learnerAId,
        lessonId: seed.lessons[2].id,
        overrides: { status: "in_progress", positionSec: seed.lessons[2].durationSec + 1, completedAt: "" },
      }),
    ));
  await h.denied("learner.validation", "completed progress without completedAt is rejected", () =>
    actors.learnerA.collection("lesson_activity").create(
      activityPayload({
        userId: learnerAId,
        lessonId: seed.lessons[2].id,
        overrides: { status: "completed", completedAt: "" },
      }),
    ));
  await h.denied("learner.validation", "non-completed progress with completedAt is rejected", () =>
    actors.learnerA.collection("lesson_activity").create(
      activityPayload({
        userId: learnerAId,
        lessonId: seed.lessons[2].id,
        overrides: { status: "in_progress" },
      }),
    ));
  await h.denied("learner.validation", "progress beyond lesson duration is rejected on update", () =>
    actors.learnerA.collection("lesson_activity").update(fixtures.activityA.id, { positionSec: duration + 1 }));
  await h.denied("learner.validation", "reopening progress while retaining completedAt is rejected", () =>
    actors.learnerA.collection("lesson_activity").update(fixtures.activityA.id, {
      status: "in_progress",
      completedAt: fixtures.activityA.completedAt,
    }));
  await h.denied("learner.validation", "completing progress without completedAt is rejected on update", () =>
    actors.learnerA.collection("lesson_activity").update(fixtures.activityA.id, {
      status: "completed",
      completedAt: "",
    }));

  await h.check("learner.validation", "rejected progress updates leave the valid row unchanged", async () => {
    const viewed = await actors.learnerA.collection("lesson_activity").getOne(fixtures.activityA.id);
    expectEqual(viewed.positionSec, 0, "unchanged activity position");
    expectEqual(viewed.status, "completed", "unchanged activity status");
    expectEqual(viewed.completedAt, fixtures.activityA.completedAt, "unchanged completion date");
  }, { rows: 1 });

  await h.denied("learner.validation", "activity referencing a draft lesson is rejected", () =>
    actors.learnerA.collection("lesson_activity").create(
      activityPayload({ userId: learnerAId, lessonId: fixtures.draftLesson.id }),
    ));
  await h.denied("learner.validation", "bookmark referencing a draft lesson is rejected", () =>
    actors.learnerA.collection("lesson_bookmarks").create({
      user: learnerAId,
      lesson: fixtures.draftLesson.id,
    }));

  await h.check("learner.bookmarks", "learner A can create and read its own bookmark", async () => {
    fixtures.bookmarkA = await actors.learnerA.collection("lesson_bookmarks").create({
      user: learnerAId,
      lesson: seed.lessons[2].id,
    });
    const viewed = await actors.learnerA.collection("lesson_bookmarks").getOne(fixtures.bookmarkA.id);
    expectEqual(viewed.user, learnerAId, "bookmark A owner");
  }, { created: 1, read: 1 });
  await h.denied("learner.bookmarks", "duplicate bookmark for learner A fails", () =>
    actors.learnerA.collection("lesson_bookmarks").create({
      user: learnerAId,
      lesson: seed.lessons[2].id,
    }));
  await h.check("learner.bookmarks", "learner B cannot list learner A bookmarks", async () => {
    const rows = await actors.learnerB.collection("lesson_bookmarks").getList(1, 50, {
      filter: actors.learnerB.filter("user = {:user}", { user: learnerAId }),
    });
    expectEqual(rows.totalItems, 0, "learner B cross-bookmark list count");
  }, { rows: 0 });
  await h.denied("learner.bookmarks", "learner B cannot view learner A bookmark", () =>
    actors.learnerB.collection("lesson_bookmarks").getOne(fixtures.bookmarkA.id));
  await h.denied("learner.bookmarks", "learner B cannot update learner A bookmark", () =>
    actors.learnerB.collection("lesson_bookmarks").update(fixtures.bookmarkA.id, {}));
  await h.denied("learner.bookmarks", "learner B cannot delete learner A bookmark", () =>
    actors.learnerB.collection("lesson_bookmarks").delete(fixtures.bookmarkA.id));
  await h.denied("learner.bookmarks", "learner B cannot create a bookmark for learner A", () =>
    actors.learnerB.collection("lesson_bookmarks").create({
      user: learnerAId,
      lesson: seed.lessons[3].id,
    }));

  await h.check("learner.bookmarks", "learner A can delete its own bookmark", async () => {
    await actors.learnerA.collection("lesson_bookmarks").delete(fixtures.bookmarkA.id);
    const rows = await actors.learnerA.collection("lesson_bookmarks").getList();
    expectEqual(rows.totalItems, 0, "learner A bookmark count after delete");
    fixtures.bookmarkA = await actors.learnerA.collection("lesson_bookmarks").create({
      user: learnerAId,
      lesson: seed.lessons[2].id,
    });
  }, { deleted: 1, recreated: 1 });

  await h.check("learner.bookmarks", "learner B can create an independent bookmark", async () => {
    fixtures.bookmarkB = await actors.learnerB.collection("lesson_bookmarks").create({
      user: learnerBId,
      lesson: seed.lessons[3].id,
    });
    expectEqual(fixtures.bookmarkB.user, learnerBId, "bookmark B owner");
  }, { created: 1 });
  await h.denied("learner.bookmarks", "learner A cannot view learner B bookmark", () =>
    actors.learnerA.collection("lesson_bookmarks").getOne(fixtures.bookmarkB.id));
  await h.denied("learner.bookmarks", "learner A cannot delete learner B bookmark", () =>
    actors.learnerA.collection("lesson_bookmarks").delete(fixtures.bookmarkB.id));

  await h.check("learner.references", "learner A creates activity and bookmark references for delete protection", async () => {
    fixtures.activityReferenced = await actors.learnerA.collection("lesson_activity").create(
      activityPayload({
        userId: learnerAId,
        lessonId: fixtures.referencedLesson.id,
        overrides: { status: "in_progress", positionSec: 0, completedAt: "" },
      }),
    );
    fixtures.bookmarkReferenced = await actors.learnerA.collection("lesson_bookmarks").create({
      user: learnerAId,
      lesson: fixtures.referencedLesson.id,
    });
  }, { activity: 1, bookmarks: 1 });

  await verifyPublicPrivateRows(ctx);
}
