import { contactPayload } from "./fixtures.mjs";
import { expect, expectEqual } from "./support.mjs";

export async function verifyPublicSeed(ctx) {
  const { h, actors, seed, fixtures, token } = ctx;

  for (const [label, collection, expected] of [
    ["platforms", "platforms", 4],
    ["interest_topics", "interest_topics", 5],
    ["lesson_topics", "lesson_topics", 6],
    ["experience_levels", "experience_levels", 3],
  ]) {
    await h.check("public.taxonomy", `${label} exposes only the canonical active taxonomy`, async () => {
      const rows = await actors.anonymous.collection(collection).getFullList();
      expectEqual(rows.length, expected, `${label} count`);
      expect(rows.every((row) => row.active === true), `${label} contained an inactive public row`);
      for (const row of rows) {
        const viewed = await actors.anonymous.collection(collection).getOne(row.id);
        expectEqual(viewed.id, row.id, `${label} viewed id`);
      }
      return { rows: rows.length };
    }, { rows: expected });
  }

  await h.check("public.lessons", "all six canonical published lessons are listable", async () => {
    const rows = await actors.anonymous.collection("lessons").getFullList({ sort: "sort" });
    expectEqual(rows.length, 6, "published lesson count");
    expect(rows.every((row) => row.status === "published"), "a non-published lesson was publicly listed");
    expectEqual(new Set(rows.map((row) => row.slug)).size, 6, "published lesson slug count");
  }, { lessons: 6 });

  await h.check("public.seo", "canonical lessons keep keyword-first metadata and unique substantive content", async () => {
    const normalize = (value) => value.replace(/\s+/g, " ").trim();
    const shingles = (value) => {
      const words = normalize(value).split(" ").filter(Boolean);
      const result = new Set();
      for (let index = 0; index + 8 <= words.length; index++) {
        result.add(words.slice(index, index + 8).join(" "));
      }
      return result;
    };
    const similarity = (first, second) => {
      let shared = 0;
      for (const value of first) if (second.has(value)) shared++;
      return shared / (first.size + second.size - shared);
    };
    const maskedBodies = [];
    for (const lesson of seed.lessons) {
      expect(lesson.seoTitle.length >= 30 && lesson.seoTitle.length <= 60, `${lesson.slug} SEO title bounds`);
      expect(lesson.metaDescription.length >= 30 && lesson.metaDescription.length <= 160, `${lesson.slug} description bounds`);
      expect(lesson.seoTitle.startsWith(lesson.title), `${lesson.slug} SEO title keyword order`);
      expect(lesson.metaDescription.startsWith(lesson.title), `${lesson.slug} description keyword order`);
      expect(normalize(lesson.content).split(" ").length >= 500, `${lesson.slug} substantive word count`);
      maskedBodies.push(shingles(normalize(lesson.content).replaceAll(lesson.title, "")));
    }
    expectEqual(new Set(maskedBodies.map((body) => [...body].join("|"))).size, 6, "masked lesson body uniqueness");
    for (let first = 0; first < maskedBodies.length; first++) {
      for (let second = first + 1; second < maskedBodies.length; second++) {
        expect(similarity(maskedBodies[first], maskedBodies[second]) <= 0.2, "lesson eight-word shingle similarity");
      }
    }
    return { lessons: 6, minWords: 500, maxShingleSimilarity: 0.2 };
  }, { lessons: 6, uniqueBodies: 6 });

  await h.check("public.lessons", "every canonical published lesson is viewable", async () => {
    for (const lesson of seed.lessons) {
      const viewed = await actors.anonymous.collection("lessons").getOne(lesson.id);
      expectEqual(viewed.status, "published", "viewed lesson status");
    }
  }, { lessons: 6 });

  await h.check("public.chapters", "all twenty-four canonical chapters are listable", async () => {
    const rows = await actors.anonymous.collection("lesson_chapters").getFullList({ sort: "sort" });
    expectEqual(rows.length, 24, "published chapter count");
    for (const lesson of seed.lessons) {
      const lessonChapters = await actors.anonymous.collection("lesson_chapters").getFullList({
        filter: actors.anonymous.filter("lesson = {:lesson}", { lesson: lesson.id }),
      });
      expectEqual(lessonChapters.length, 4, `chapter count for ${lesson.slug}`);
    }
  }, { chapters: 24, perLesson: 4 });

  await h.check("public.chapters", "every canonical published chapter is viewable", async () => {
    for (const chapter of seed.chapters) {
      await actors.anonymous.collection("lesson_chapters").getOne(chapter.id);
    }
  }, { chapters: 24 });

  await h.check("public.releases", "the canonical published release is listable and viewable", async () => {
    const rows = await actors.anonymous.collection("app_releases").getFullList();
    expectEqual(rows.length, 1, "published release count");
    expectEqual(rows[0].version, "1.0.3", "published release version");
    expectEqual(rows[0].status, "published", "published release status");
    await actors.anonymous.collection("app_releases").getOne(seed.release.id);
  }, { releases: 1 });

  await h.check("public.artifacts", "both canonical verified Windows artifacts are listable and viewable", async () => {
    const rows = await actors.anonymous.collection("release_artifacts").getFullList({
      filter: actors.anonymous.filter("release = {:release}", { release: seed.release.id }),
    });
    expectEqual(rows.length, 2, "published artifact count");
    expectEqual(new Set(rows.map((row) => row.kind)).size, 2, "published artifact kind count");
    expect(rows.every((row) => /^[a-f0-9]{64}$/.test(row.sha256)), "an artifact hash was not lowercase SHA-256");
    for (const artifact of rows) {
      await actors.anonymous.collection("release_artifacts").getOne(artifact.id);
    }
  }, { artifacts: 2 });

  await h.check("public.identity", "anonymous users cannot list learner records", async () => {
    const rows = await actors.anonymous.collection("users").getList();
    expectEqual(rows.totalItems, 0, "anonymous learner list count");
  }, { rows: 0 });

  await h.denied("public.identity", "anonymous users cannot view a learner record", () =>
    actors.anonymous.collection("users").getOne(actors.learnerA.authStore.record.id));

  await h.check("public.identity", "anonymous staff cannot list staff records", async () => {
    const rows = await actors.anonymous.collection("staff").getList();
    expectEqual(rows.totalItems, 0, "anonymous staff list count");
  }, { rows: 0 });

  await h.denied("public.identity", "anonymous users cannot view a staff record", () =>
    actors.anonymous.collection("staff").getOne(fixtures.staff.id));

  await h.check("public.contact", "anonymous contact creation persists with server-managed status and locale", async () => {
    const contact = await actors.anonymous.collection("contact_messages").create(contactPayload(token));
    fixtures.contact = contact;
    expectEqual(contact.status, "new", "contact status");
    expectEqual(contact.locale, "ar", "contact locale");
    const persisted = await actors.superuser.collection("contact_messages").getOne(contact.id);
    expectEqual(persisted.id, contact.id, "persisted contact id");
    expectEqual(persisted.status, "new", "persisted contact status");
  }, { contacts: 1 });

  await h.denied("public.contact", "anonymous users cannot list contact messages", () =>
    actors.anonymous.collection("contact_messages").getList());
  await h.denied("public.contact", "anonymous users cannot view contact messages", () =>
    actors.anonymous.collection("contact_messages").getOne(fixtures.contact.id));
  await h.denied("public.contact", "anonymous users cannot update contact messages", () =>
    actors.anonymous.collection("contact_messages").update(fixtures.contact.id, { status: "resolved" }));
  await h.denied("public.contact", "anonymous users cannot delete contact messages", () =>
    actors.anonymous.collection("contact_messages").delete(fixtures.contact.id));
}

export async function verifyPublicPrivateRows(ctx) {
  const { h, actors, fixtures } = ctx;

  await h.check("public.identity", "anonymous learner list remains empty after sign-up", async () => {
    const rows = await actors.anonymous.collection("users").getList();
    expectEqual(rows.totalItems, 0, "anonymous learner list count");
  }, { rows: 0 });

  await h.denied("public.identity", "anonymous users cannot update a learner", () =>
    actors.anonymous.collection("users").update(actors.learnerA.authStore.record.id, { displayName: "محاولة تعديل عامة" }));
  await h.denied("public.identity", "anonymous users cannot delete a learner", () =>
    actors.anonymous.collection("users").delete(actors.learnerA.authStore.record.id));

  for (const [collection, fixtureKey, label] of [
    ["learner_preferences", "preferenceA", "preferences"],
    ["lesson_activity", "activityA", "activity"],
    ["lesson_bookmarks", "bookmarkA", "bookmarks"],
  ]) {
    await h.check("public.learner-data", `anonymous ${label} list is empty`, async () => {
      const rows = await actors.anonymous.collection(collection).getList();
      expectEqual(rows.totalItems, 0, `anonymous ${label} count`);
    }, { rows: 0 });
    await h.denied("public.learner-data", `anonymous users cannot view ${label}`, () =>
      actors.anonymous.collection(collection).getOne(fixtures[fixtureKey].id));
    await h.denied("public.learner-data", `anonymous users cannot update ${label}`, () =>
      actors.anonymous.collection(collection).update(fixtures[fixtureKey].id, {}));
    await h.denied("public.learner-data", `anonymous users cannot delete ${label}`, () =>
      actors.anonymous.collection(collection).delete(fixtures[fixtureKey].id));
  }
}

export async function verifyPublicDraftContent(ctx) {
  const { h, actors, fixtures } = ctx;

  await h.check("public.drafts", "inactive taxonomy is excluded from anonymous lists", async () => {
    const rows = await actors.anonymous.collection("interest_topics").getList(1, 50, {
      filter: actors.anonymous.filter("id = {:id}", { id: fixtures.inactiveInterest.id }),
    });
    expectEqual(rows.totalItems, 0, "inactive interest list count");
  }, { rows: 0 });
  await h.denied("public.drafts", "inactive taxonomy is not anonymously viewable", () =>
    actors.anonymous.collection("interest_topics").getOne(fixtures.inactiveInterest.id));

  await h.check("public.drafts", "draft lessons are excluded from anonymous lists", async () => {
    const rows = await actors.anonymous.collection("lessons").getList(1, 50, {
      filter: actors.anonymous.filter("id = {:id}", { id: fixtures.draftLesson.id }),
    });
    expectEqual(rows.totalItems, 0, "draft lesson list count");
  }, { rows: 0 });
  await h.denied("public.drafts", "draft lessons are not anonymously viewable", () =>
    actors.anonymous.collection("lessons").getOne(fixtures.draftLesson.id));

  await h.check("public.drafts", "chapters of draft lessons are excluded from anonymous lists", async () => {
    const rows = await actors.anonymous.collection("lesson_chapters").getList(1, 50, {
      filter: actors.anonymous.filter("lesson = {:lesson}", { lesson: fixtures.draftLesson.id }),
    });
    expectEqual(rows.totalItems, 0, "draft chapter list count");
  }, { rows: 0 });
  await h.denied("public.drafts", "chapters of draft lessons are not anonymously viewable", () =>
    actors.anonymous.collection("lesson_chapters").getOne(fixtures.draftChapter.id));

  await h.check("public.drafts", "draft releases are excluded from anonymous lists", async () => {
    const rows = await actors.anonymous.collection("app_releases").getList(1, 50, {
      filter: actors.anonymous.filter("id = {:id}", { id: fixtures.draftRelease.id }),
    });
    expectEqual(rows.totalItems, 0, "draft release list count");
  }, { rows: 0 });
  await h.denied("public.drafts", "draft releases are not anonymously viewable", () =>
    actors.anonymous.collection("app_releases").getOne(fixtures.draftRelease.id));

  await h.check("public.drafts", "artifacts of draft releases are excluded from anonymous lists", async () => {
    const rows = await actors.anonymous.collection("release_artifacts").getList(1, 50, {
      filter: actors.anonymous.filter("release = {:release}", { release: fixtures.draftRelease.id }),
    });
    expectEqual(rows.totalItems, 0, "draft artifact list count");
  }, { rows: 0 });
  await h.denied("public.drafts", "artifacts of draft releases are not anonymously viewable", () =>
    actors.anonymous.collection("release_artifacts").getOne(fixtures.draftArtifact.id));
}
