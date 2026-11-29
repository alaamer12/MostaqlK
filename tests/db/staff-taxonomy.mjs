import { randomSlug } from "./fixtures.mjs";
import { expect, expectEqual } from "./support.mjs";

export async function runStaffTaxonomyChecks(ctx) {
  const { h, actors, seed, fixtures } = ctx;
  const staff = actors.staff;

  await h.check("staff.taxonomy.interests", "staff can create an interest", async () => {
    fixtures.crudInterest = await staff.collection("interest_topics").create({
      nameAr: "اهتمام اختبار للإدارة",
      slug: randomSlug("interest-crud"),
      descriptionAr: "سجل مؤقت للتحقق من صلاحيات إدارة التصنيفات.",
      sort: 90,
      active: true,
    });
    expectEqual(fixtures.crudInterest.active, true, "created interest active flag");
  }, { created: 1 });

  await h.check("staff.taxonomy.interests", "staff can read and update an interest", async () => {
    const viewed = await staff.collection("interest_topics").getOne(fixtures.crudInterest.id);
    expectEqual(viewed.id, fixtures.crudInterest.id, "viewed interest id");
    fixtures.crudInterest = await staff.collection("interest_topics").update(fixtures.crudInterest.id, {
      nameAr: "اهتمام اختبار بعد التحديث",
      sort: 91,
    });
    expectEqual(fixtures.crudInterest.sort, 91, "updated interest sort");
  }, { read: 1, updated: 1 });

  await h.check("staff.taxonomy.interests", "staff can delete an unreferenced interest", async () => {
    await staff.collection("interest_topics").delete(fixtures.crudInterest.id);
    const rows = await staff.collection("interest_topics").getList(1, 50, {
      filter: staff.filter("id = {:id}", { id: fixtures.crudInterest.id }),
    });
    expectEqual(rows.totalItems, 0, "deleted interest count");
    fixtures.crudInterest = null;
  }, { deleted: 1 });

  await h.check("staff.taxonomy.interests", "staff can create inactive taxonomy for validation fixtures", async () => {
    fixtures.inactiveInterest = await staff.collection("interest_topics").create({
      nameAr: "اهتمام غير نشط للاختبار",
      slug: randomSlug("interest-inactive"),
      descriptionAr: "سجل مؤقت غير نشط للتحقق من إخفاءه وقواعد النشر.",
      sort: 92,
      active: false,
    });
    fixtures.inactiveTopic = await staff.collection("lesson_topics").create({
      interest: fixtures.inactiveInterest.id,
      nameAr: "موضوع مرتبط بتصنيف غير نشط",
      slug: randomSlug("topic-inactive-parent"),
      sort: 92,
      active: true,
    });
    const viewed = await staff.collection("interest_topics").getOne(fixtures.inactiveInterest.id);
    expectEqual(viewed.active, false, "staff-viewed inactive interest flag");
  }, { interests: 1, topics: 1 });

  await h.check("staff.taxonomy.topics", "staff can create a lesson topic", async () => {
    fixtures.crudTopic = await staff.collection("lesson_topics").create({
      interest: seed.interestProposal.id,
      nameAr: "موضوع اختبار للإدارة",
      slug: randomSlug("topic-crud"),
      sort: 90,
      active: true,
    });
    expectEqual(fixtures.crudTopic.interest, seed.interestProposal.id, "created topic parent");
  }, { created: 1 });

  await h.check("staff.taxonomy.topics", "staff can read and update a lesson topic", async () => {
    const viewed = await staff.collection("lesson_topics").getOne(fixtures.crudTopic.id);
    expectEqual(viewed.id, fixtures.crudTopic.id, "viewed topic id");
    fixtures.crudTopic = await staff.collection("lesson_topics").update(fixtures.crudTopic.id, {
      nameAr: "موضوع اختبار بعد التحديث",
      sort: 91,
    });
    expectEqual(fixtures.crudTopic.sort, 91, "updated topic sort");
  }, { read: 1, updated: 1 });

  await h.check("staff.taxonomy.topics", "staff can delete an unreferenced lesson topic", async () => {
    await staff.collection("lesson_topics").delete(fixtures.crudTopic.id);
    const rows = await staff.collection("lesson_topics").getList(1, 50, {
      filter: staff.filter("id = {:id}", { id: fixtures.crudTopic.id }),
    });
    expectEqual(rows.totalItems, 0, "deleted topic count");
    fixtures.crudTopic = null;
  }, { deleted: 1 });

  await exerciseClosedPlatform(ctx);
  await exerciseClosedLevel(ctx);
}

async function exerciseClosedPlatform(ctx) {
  const { h, actors, seed } = ctx;
  const staff = actors.staff;
  const original = seed.platformHareef;
  const originalData = {
    code: original.code,
    nameAr: original.nameAr,
    slug: original.slug,
    descriptionAr: original.descriptionAr,
    sort: original.sort,
    active: original.active,
  };
  const affectedLessons = seed.lessons.filter((lesson) => lesson.platform === original.id);

  await h.check("staff.taxonomy.platforms", "staff can reassign lessons before closed-set platform CRUD", async () => {
    expect(affectedLessons.length > 0, "expected a canonical lesson using the Hareef platform");
    for (const lesson of affectedLessons) {
      const updated = await staff.collection("lessons").update(lesson.id, { platform: seed.platformMostaql.id });
      Object.assign(lesson, updated);
    }
  }, { lessons: affectedLessons.length });

  await h.check("staff.taxonomy.platforms", "staff can delete an unreferenced closed-set platform", async () => {
    await staff.collection("platforms").delete(original.id);
    const rows = await staff.collection("platforms").getList(1, 50, {
      filter: staff.filter("id = {:id}", { id: original.id }),
    });
    expectEqual(rows.totalItems, 0, "deleted platform count");
  }, { deleted: 1 });

  let testPlatform;
  await h.check("staff.taxonomy.platforms", "staff can create a closed-set platform", async () => {
    testPlatform = await staff.collection("platforms").create({
      code: "hareef",
      nameAr: "منصة اختبار للإدارة",
      slug: randomSlug("platform-crud"),
      descriptionAr: "سجل مؤقت للتحقق من إنشاء المنصات وتحديثها وحذفها.",
      sort: 90,
      active: true,
    });
    expectEqual(testPlatform.code, "hareef", "created platform code");
  }, { created: 1 });

  await h.check("staff.taxonomy.platforms", "staff can read and update a closed-set platform", async () => {
    const viewed = await staff.collection("platforms").getOne(testPlatform.id);
    expectEqual(viewed.id, testPlatform.id, "viewed platform id");
    testPlatform = await staff.collection("platforms").update(testPlatform.id, {
      nameAr: "منصة اختبار بعد التحديث",
      sort: 91,
    });
    expectEqual(testPlatform.sort, 91, "updated platform sort");
  }, { read: 1, updated: 1 });

  await h.check("staff.taxonomy.platforms", "staff can delete the closed-set CRUD fixture", async () => {
    await staff.collection("platforms").delete(testPlatform.id);
  }, { deleted: 1 });

  await h.check("staff.taxonomy.platforms", "staff restores the canonical platform values after CRUD", async () => {
    const restored = await staff.collection("platforms").create(originalData);
    seed.platformHareef = restored;
    const index = seed.platforms.findIndex((row) => row.slug === original.slug);
    seed.platforms[index] = restored;
    seed.platformByCode.set(restored.code, restored);
    for (const lesson of affectedLessons) {
      const updated = await staff.collection("lessons").update(lesson.id, { platform: restored.id });
      Object.assign(lesson, updated);
    }
    expectEqual(restored.slug, original.slug, "restored platform slug");
    expectEqual(restored.code, original.code, "restored platform code");
  }, { restored: 1, lessons: affectedLessons.length });
}

async function exerciseClosedLevel(ctx) {
  const { h, actors, seed } = ctx;
  const staff = actors.staff;
  const original = seed.levelProfessional;
  const originalData = {
    code: original.code,
    nameAr: original.nameAr,
    sort: original.sort,
    active: original.active,
  };
  const affectedLessons = seed.lessons.filter((lesson) => lesson.level === original.id);

  await h.check("staff.taxonomy.levels", "staff can reassign lessons before closed-set level CRUD", async () => {
    expect(affectedLessons.length > 0, "expected a canonical lesson using the professional level");
    for (const lesson of affectedLessons) {
      const updated = await staff.collection("lessons").update(lesson.id, { level: seed.levelBeginner.id });
      Object.assign(lesson, updated);
    }
  }, { lessons: affectedLessons.length });

  await h.check("staff.taxonomy.levels", "staff can delete an unreferenced closed-set level", async () => {
    await staff.collection("experience_levels").delete(original.id);
    const rows = await staff.collection("experience_levels").getList(1, 50, {
      filter: staff.filter("id = {:id}", { id: original.id }),
    });
    expectEqual(rows.totalItems, 0, "deleted level count");
  }, { deleted: 1 });

  let testLevel;
  await h.check("staff.taxonomy.levels", "staff can create a closed-set level", async () => {
    testLevel = await staff.collection("experience_levels").create({
      code: "professional",
      nameAr: "مستوى اختبار للإدارة",
      sort: 90,
      active: true,
    });
    expectEqual(testLevel.code, "professional", "created level code");
  }, { created: 1 });

  await h.check("staff.taxonomy.levels", "staff can read and update a closed-set level", async () => {
    const viewed = await staff.collection("experience_levels").getOne(testLevel.id);
    expectEqual(viewed.id, testLevel.id, "viewed level id");
    testLevel = await staff.collection("experience_levels").update(testLevel.id, {
      nameAr: "مستوى اختبار بعد التحديث",
      sort: 91,
    });
    expectEqual(testLevel.sort, 91, "updated level sort");
  }, { read: 1, updated: 1 });

  await h.check("staff.taxonomy.levels", "staff can delete the closed-set CRUD fixture", async () => {
    await staff.collection("experience_levels").delete(testLevel.id);
  }, { deleted: 1 });

  await h.check("staff.taxonomy.levels", "staff restores the canonical level values after CRUD", async () => {
    const restored = await staff.collection("experience_levels").create(originalData);
    seed.levelProfessional = restored;
    const index = seed.levels.findIndex((row) => row.code === original.code);
    seed.levels[index] = restored;
    seed.levelByCode.set(restored.code, restored);
    for (const lesson of affectedLessons) {
      const updated = await staff.collection("lessons").update(lesson.id, { level: restored.id });
      Object.assign(lesson, updated);
    }
    expectEqual(restored.code, original.code, "restored level code");
  }, { restored: 1, lessons: affectedLessons.length });
}
