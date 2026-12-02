import {
  artifactPayload,
  chapterPayload,
  lessonPayload,
  releasePayload,
  randomSlug,
} from "./fixtures.mjs";
import { verifyPublicDraftContent } from "./public.mjs";
import { expect, expectEqual } from "./support.mjs";

export async function prepareStaffContentFixtures(ctx) {
  const { h, actors, seed, fixtures, token } = ctx;
  const staffId = fixtures.staff.id;

  await h.check("staff.fixtures", "staff creates a draft lesson and chapter for learner isolation tests", async () => {
    fixtures.draftLesson = await actors.staff.collection("lessons").create(
      lessonPayload({ seed, staffId, token }),
    );
    fixtures.draftChapter = await actors.staff.collection("lesson_chapters").create(
      chapterPayload(fixtures.draftLesson.id),
    );
    expectEqual(fixtures.draftLesson.status, "draft", "fixture lesson status");
  }, { lessons: 1, chapters: 1 });

  await h.check("staff.fixtures", "staff creates a published lesson for relationship and delete-protection tests", async () => {
    fixtures.referencedLesson = await actors.staff.collection("lessons").create(
      lessonPayload({
        seed,
        staffId,
        token,
        overrides: {
          slug: randomSlug(`referenced-${token}`),
          status: "published",
          publishedAt: new Date().toISOString(),
          sort: 91,
        },
      }),
    );
    expectEqual(fixtures.referencedLesson.status, "published", "referenced lesson status");
  }, { lessons: 1 });
}

export async function runStaffContentChecks(ctx) {
  const { h, actors, seed, fixtures, token, credentials } = ctx;
  const staff = actors.staff;
  const staffId = fixtures.staff.id;

  await h.check("staff.lessons", "staff can create a draft lesson", async () => {
    fixtures.crudLesson = await staff.collection("lessons").create(
      lessonPayload({ seed, staffId, token, overrides: { slug: randomSlug(`crud-${token}`), seoTitle: `اختبار نشر درس كرود ${token}` } }),
    );
    expectEqual(fixtures.crudLesson.status, "draft", "created CRUD lesson status");
  }, { created: 1 });

  await h.check("staff.lessons", "staff can list and view draft lessons", async () => {
    const rows = await staff.collection("lessons").getList(1, 50, {
      filter: staff.filter("id = {:id}", { id: fixtures.crudLesson.id }),
    });
    expectEqual(rows.totalItems, 1, "staff draft lesson count");
    const viewed = await staff.collection("lessons").getOne(fixtures.crudLesson.id);
    expectEqual(viewed.id, fixtures.crudLesson.id, "staff viewed draft lesson id");
  }, { rows: 1, read: 1 });

  await h.check("staff.chapters", "staff can create a chapter for a draft lesson", async () => {
    fixtures.crudChapter = await staff.collection("lesson_chapters").create(
      chapterPayload(fixtures.crudLesson.id),
    );
    expectEqual(fixtures.crudChapter.startSec, 0, "created chapter start");
  }, { created: 1 });

  await h.check("staff.lessons", "staff can update a draft lesson", async () => {
    fixtures.crudLesson = await staff.collection("lessons").update(fixtures.crudLesson.id, {
      title: "عنوان درس اختبار بعد تحديث فريق التحرير",
      sort: 93,
    });
    expectEqual(fixtures.crudLesson.sort, 93, "updated CRUD lesson sort");
  }, { updated: 1 });

  await h.check("staff.chapters", "staff can read and update a chapter", async () => {
    const viewed = await staff.collection("lesson_chapters").getOne(fixtures.crudChapter.id);
    expectEqual(viewed.id, fixtures.crudChapter.id, "viewed chapter id");
    fixtures.crudChapter = await staff.collection("lesson_chapters").update(fixtures.crudChapter.id, {
      title: "عنوان فصل اختبار بعد التحديث",
      startSec: 10,
      sort: 2,
    });
    expectEqual(fixtures.crudChapter.startSec, 10, "updated chapter start");
  }, { read: 1, updated: 1 });

  await h.check("staff.lessons", "staff can publish a complete lesson", async () => {
    fixtures.crudLesson = await staff.collection("lessons").update(fixtures.crudLesson.id, {
      status: "published",
      publishedAt: new Date().toISOString(),
    });
    expectEqual(fixtures.crudLesson.status, "published", "published CRUD lesson status");
    const publicLesson = await actors.anonymous.collection("lessons").getOne(fixtures.crudLesson.id);
    expectEqual(publicLesson.status, "published", "public CRUD lesson status");
    const publicChapter = await actors.anonymous.collection("lesson_chapters").getOne(fixtures.crudChapter.id);
    expectEqual(publicChapter.lesson, fixtures.crudLesson.id, "public chapter parent");
  }, { published: 1, publicReads: 2 });

  let deletedChapterId;
  await h.check("staff.chapters", "staff can delete a chapter", async () => {
    deletedChapterId = fixtures.crudChapter.id;
    await staff.collection("lesson_chapters").delete(deletedChapterId);
    const rows = await staff.collection("lesson_chapters").getList(1, 50, {
      filter: staff.filter("id = {:id}", { id: deletedChapterId }),
    });
    expectEqual(rows.totalItems, 0, "deleted chapter count");
    fixtures.crudChapter = null;
  }, { deleted: 1 });

  await h.denied("public.publication", "a deleted chapter is no longer publicly viewable", () =>
    actors.anonymous.collection("lesson_chapters").getOne(deletedChapterId));

  await h.check("staff.lessons", "staff can unpublish a lesson", async () => {
    fixtures.crudLesson = await staff.collection("lessons").update(fixtures.crudLesson.id, {
      status: "draft",
      publishedAt: "",
    });
    expectEqual(fixtures.crudLesson.status, "draft", "unpublished CRUD lesson status");
  }, { updated: 1 });
  await h.denied("public.publication", "an unpublished lesson is not publicly viewable", () =>
    actors.anonymous.collection("lessons").getOne(fixtures.crudLesson.id));

  await h.check("staff.lessons", "staff can delete an unreferenced lesson", async () => {
    await staff.collection("lessons").delete(fixtures.crudLesson.id);
    const rows = await staff.collection("lessons").getList(1, 50, {
      filter: staff.filter("id = {:id}", { id: fixtures.crudLesson.id }),
    });
    expectEqual(rows.totalItems, 0, "deleted lesson count");
    fixtures.crudLesson = null;
  }, { deleted: 1 });

  await h.denied("staff.validation.lessons", "text-first lessons cannot carry an external media URL", () =>
    staff.collection("lessons").create(
      lessonPayload({
        seed,
        staffId,
        token,
        overrides: { mediaKind: "none", mediaUrl: "https://example.test/media.mp4" },
      }),
    ));
  await h.denied("staff.validation.lessons", "upload media without a file is rejected", () =>
    staff.collection("lessons").create(
      lessonPayload({ seed, staffId, token, overrides: { mediaKind: "upload" } }),
    ));
  await h.denied("staff.validation.lessons", "external media requires HTTPS", () =>
    staff.collection("lessons").create(
      lessonPayload({
        seed,
        staffId,
        token,
        overrides: { mediaKind: "external", mediaUrl: "http://example.test/media.mp4" },
      }),
    ));
  await h.denied("staff.validation.lessons", "published lessons require a publication date", () =>
    staff.collection("lessons").create(
      lessonPayload({ seed, staffId, token, overrides: { status: "published", publishedAt: "" } }),
    ));
  await h.denied("staff.validation.lessons", "lesson slugs must match the documented ASCII pattern", () =>
    staff.collection("lessons").create(
      lessonPayload({ seed, staffId, token, overrides: { slug: "Invalid Slug" } }),
    ));
  await h.denied("staff.validation.lessons", "lesson topics must belong to the selected interest", () =>
    staff.collection("lessons").create(
      lessonPayload({
        seed,
        staffId,
        token,
        overrides: { topics: [seed.topicPortfolio.id] },
      }),
    ));
  await h.denied("staff.validation.lessons", "lessons cannot reference inactive taxonomy", () =>
    staff.collection("lessons").create(
      lessonPayload({
        seed,
        staffId,
        token,
        overrides: {
          interest: fixtures.inactiveInterest.id,
          topics: [fixtures.inactiveTopic.id],
        },
      }),
    ));
  await h.denied("staff.validation.lessons", "invalid media correlation is rejected on update", () =>
    staff.collection("lessons").update(fixtures.draftLesson.id, {
      mediaKind: "external",
      mediaUrl: "http://example.test/media.mp4",
    }));
  await h.denied("staff.validation.lessons", "missing publication date is rejected on update", () =>
    staff.collection("lessons").update(fixtures.draftLesson.id, {
      status: "published",
      publishedAt: "",
    }));
  await h.denied("staff.validation.chapters", "chapter start beyond lesson duration is rejected on create", () =>
    staff.collection("lesson_chapters").create(
      chapterPayload(fixtures.draftLesson.id, { startSec: fixtures.draftLesson.durationSec + 1, sort: 2 }),
    ));
  await h.denied("staff.validation.chapters", "chapter start beyond lesson duration is rejected on update", () =>
    staff.collection("lesson_chapters").update(fixtures.draftChapter.id, {
      startSec: fixtures.draftLesson.durationSec + 1,
    }));

  await h.check("staff.validation.lessons", "rejected lesson updates leave the draft fixture valid", async () => {
    const viewed = await staff.collection("lessons").getOne(fixtures.draftLesson.id);
    expectEqual(viewed.status, "draft", "unchanged draft lesson status");
    expectEqual(viewed.mediaKind, "none", "unchanged draft lesson media kind");
    expectEqual(viewed.mediaUrl, "", "unchanged draft lesson media URL");
  }, { rows: 1 });

  await h.denied("staff.validation.releases", "releases cannot be created directly as published", () =>
    staff.collection("app_releases").create(
      releasePayload(token, { status: "published", publishedAt: new Date().toISOString() }),
    ));

  await h.check("staff.releases", "staff can create a draft release", async () => {
    fixtures.draftRelease = await staff.collection("app_releases").create(releasePayload(token));
    expectEqual(fixtures.draftRelease.status, "draft", "created release status");
  }, { created: 1 });

  await h.denied("staff.validation.releases", "publishing without both artifacts is rejected", () =>
    staff.collection("app_releases").update(fixtures.draftRelease.id, {
      status: "published",
      publishedAt: new Date().toISOString(),
    }));

  await h.check("staff.artifacts", "staff can create the executable artifact", async () => {
    fixtures.draftArtifact = await staff.collection("release_artifacts").create(
      artifactPayload(fixtures.draftRelease.id, "windows-x64-portable-exe"),
    );
    expectEqual(fixtures.draftArtifact.release, fixtures.draftRelease.id, "executable artifact parent");
  }, { created: 1 });

  await h.denied("staff.validation.artifacts", "artifact SHA-256 must be exactly 64 lowercase hex characters", () =>
    staff.collection("release_artifacts").create(
      artifactPayload(fixtures.draftRelease.id, "windows-x64-portable-exe", { sha256: "ABC" }),
    ));
  await h.denied("staff.validation.artifacts", "duplicate artifact kind for a release fails", () =>
    staff.collection("release_artifacts").create(
      artifactPayload(fixtures.draftRelease.id, "windows-x64-portable-exe"),
    ));
  await h.denied("staff.validation.releases", "publishing with only one artifact is rejected", () =>
    staff.collection("app_releases").update(fixtures.draftRelease.id, {
      status: "published",
      publishedAt: new Date().toISOString(),
    }));

  await verifyPublicDraftContent(ctx);

  await h.check("staff.artifacts", "staff can create the ZIP artifact", async () => {
    fixtures.draftArtifactZip = await staff.collection("release_artifacts").create(
      artifactPayload(fixtures.draftRelease.id, "windows-x64-portable-zip"),
    );
    expectEqual(fixtures.draftArtifactZip.release, fixtures.draftRelease.id, "ZIP artifact parent");
  }, { created: 1 });

  await h.check("staff.artifacts", "staff can read and update release artifacts", async () => {
    const viewed = await staff.collection("release_artifacts").getOne(fixtures.draftArtifact.id);
    expectEqual(viewed.id, fixtures.draftArtifact.id, "viewed artifact id");
    fixtures.draftArtifact = await staff.collection("release_artifacts").update(fixtures.draftArtifact.id, {
      fileName: "test-portable-updated.exe",
      sort: 3,
    });
    expectEqual(fixtures.draftArtifact.fileName, "test-portable-updated.exe", "updated artifact filename");
    const rows = await staff.collection("release_artifacts").getList(1, 50, {
      filter: staff.filter("release = {:release}", { release: fixtures.draftRelease.id }),
    });
    expectEqual(rows.totalItems, 2, "staff release artifact count");
  }, { read: 1, updated: 1, rows: 2 });

  await h.denied("staff.validation.releases", "published releases require a publication date", () =>
    staff.collection("app_releases").update(fixtures.draftRelease.id, {
      status: "published",
      publishedAt: "",
    }));
  await h.denied("staff.validation.releases", "published releases require verified Windows support", () =>
    staff.collection("app_releases").update(fixtures.draftRelease.id, {
      status: "published",
      publishedAt: new Date().toISOString(),
      windowsSupported: false,
    }));

  await h.check("staff.releases", "staff can publish a release after both artifacts are verified", async () => {
    fixtures.draftRelease = await staff.collection("app_releases").update(fixtures.draftRelease.id, {
      status: "published",
      publishedAt: new Date().toISOString(),
      windowsSupported: true,
    });
    expectEqual(fixtures.draftRelease.status, "published", "published fixture release status");
    const publicRelease = await actors.anonymous.collection("app_releases").getOne(fixtures.draftRelease.id);
    expectEqual(publicRelease.status, "published", "public fixture release status");
    const publicArtifacts = await actors.anonymous.collection("release_artifacts").getFullList({
      filter: actors.anonymous.filter("release = {:release}", { release: fixtures.draftRelease.id }),
    });
    expectEqual(publicArtifacts.length, 2, "public fixture artifact count");
    for (const artifact of publicArtifacts) {
      await actors.anonymous.collection("release_artifacts").getOne(artifact.id);
    }
  }, { published: 1, publicArtifacts: 2 });

  await h.check("staff.releases", "staff can unpublish a release", async () => {
    fixtures.draftRelease = await staff.collection("app_releases").update(fixtures.draftRelease.id, {
      status: "draft",
      publishedAt: "",
    });
    expectEqual(fixtures.draftRelease.status, "draft", "unpublished fixture release status");
  }, { updated: 1 });
  await h.denied("public.publication", "an unpublished release is not publicly viewable", () =>
    actors.anonymous.collection("app_releases").getOne(fixtures.draftRelease.id));
  await h.denied("public.publication", "artifacts of an unpublished release are not publicly viewable", () =>
    actors.anonymous.collection("release_artifacts").getOne(fixtures.draftArtifact.id));

  await h.check("staff.artifacts", "staff can delete release artifacts", async () => {
    await staff.collection("release_artifacts").delete(fixtures.draftArtifact.id);
    await staff.collection("release_artifacts").delete(fixtures.draftArtifactZip.id);
    fixtures.draftArtifact = null;
    fixtures.draftArtifactZip = null;
  }, { deleted: 2 });

  await h.check("staff.releases", "staff can delete a draft release", async () => {
    await staff.collection("app_releases").delete(fixtures.draftRelease.id);
    fixtures.draftRelease = null;
  }, { deleted: 1 });

  await h.check("staff.identity", "staff can authenticate and read only its own staff identity", async () => {
    const rows = await staff.collection("staff").getList();
    expectEqual(rows.totalItems, 1, "staff identity list count");
    expectEqual(rows.items[0].id, staffId, "staff own identity id");
    const viewed = await staff.collection("staff").getOne(staffId);
    expectEqual(viewed.id, staffId, "staff viewed identity id");
  }, { rows: 1, read: 1 });
  await h.denied("staff.identity", "staff cannot update its own staff record", () =>
    staff.collection("staff").update(staffId, { displayName: "Staff Self Update" }));
  await h.denied("staff.identity", "staff cannot delete its own staff record", () =>
    staff.collection("staff").delete(staffId));
  await h.denied("staff.identity", "staff cannot provision another staff account", () =>
    staff.collection("staff").create({
      email: credentials.staffProvisionAttempt.email,
      password: credentials.staffProvisionAttempt.password,
      passwordConfirm: credentials.staffProvisionAttempt.password,
      displayName: "Staff Provision Attempt",
    }));
  await h.denied("staff.identity", "staff cannot access the superuser collection", () =>
    staff.collection("_superusers").getList());

  await h.denied("staff.contact", "staff cannot list contact messages", () =>
    staff.collection("contact_messages").getList());
  await h.denied("staff.contact", "staff cannot view contact messages", () =>
    staff.collection("contact_messages").getOne(fixtures.contact.id));
  await h.denied("staff.contact", "staff cannot update contact messages", () =>
    staff.collection("contact_messages").update(fixtures.contact.id, { status: "resolved" }));
  await h.denied("staff.contact", "staff cannot delete contact messages", () =>
    staff.collection("contact_messages").delete(fixtures.contact.id));

  const learnerAId = actors.learnerA.authStore.record.id;
  const learnerBId = actors.learnerB.authStore.record.id;
  await h.check("staff.learner-data", "staff cannot list learner users", async () => {
    const rows = await staff.collection("users").getList();
    expectEqual(rows.totalItems, 0, "staff learner user count");
  }, { rows: 0 });
  for (const userId of [learnerAId, learnerBId]) {
    await h.denied("staff.learner-data", "staff cannot view a learner user", () =>
      staff.collection("users").getOne(userId));
    await h.denied("staff.learner-data", "staff cannot update a learner user", () =>
      staff.collection("users").update(userId, { displayName: "Staff Learner Update" }));
    await h.denied("staff.learner-data", "staff cannot delete a learner user", () =>
      staff.collection("users").delete(userId));
  }

  for (const [collection, fixture, label] of [
    ["learner_preferences", fixtures.preferenceA, "preferences"],
    ["lesson_activity", fixtures.activityA, "activity"],
    ["lesson_bookmarks", fixtures.bookmarkA, "bookmarks"],
  ]) {
    await h.check("staff.learner-data", `staff cannot list learner ${label}`, async () => {
      const rows = await staff.collection(collection).getList();
      expectEqual(rows.totalItems, 0, `staff ${label} count`);
    }, { rows: 0 });
    await h.denied("staff.learner-data", `staff cannot view learner ${label}`, () =>
      staff.collection(collection).getOne(fixture.id));
    await h.denied("staff.learner-data", `staff cannot update learner ${label}`, () =>
      staff.collection(collection).update(fixture.id, {}));
    await h.denied("staff.learner-data", `staff cannot delete learner ${label}`, () =>
      staff.collection(collection).delete(fixture.id));
  }

  await h.denied("staff.relationships", "staff cannot delete a lesson referenced by learner activity and bookmarks", () =>
    staff.collection("lessons").delete(fixtures.referencedLesson.id));
  await h.check("staff.relationships", "the referenced lesson and learner relationships remain after rejected deletion", async () => {
    const lesson = await staff.collection("lessons").getOne(fixtures.referencedLesson.id);
    expectEqual(lesson.id, fixtures.referencedLesson.id, "referenced lesson id");
    const activity = await actors.learnerA.collection("lesson_activity").getOne(fixtures.activityReferenced.id);
    const bookmark = await actors.learnerA.collection("lesson_bookmarks").getOne(fixtures.bookmarkReferenced.id);
    expectEqual(activity.lesson, fixtures.referencedLesson.id, "referenced activity lesson");
    expectEqual(bookmark.lesson, fixtures.referencedLesson.id, "referenced bookmark lesson");
  }, { lessons: 1, activity: 1, bookmarks: 1 });
}
