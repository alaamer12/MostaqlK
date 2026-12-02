onRecordCreateRequest((e) => {
  if (e.auth && (e.auth.collectionName === "_superusers" || e.auth.collection().name === "_superusers")) {
    return e.next();
  }

  const record = e.record;

  if (e.collection.name === "contact_messages") {
    record.set("status", "new");
    record.set("locale", "ar");
  }

  if (e.collection.name === "lessons") {
    const kind = record.getString("mediaKind");
    const file = record.getString("mediaFile");
    const url = record.getString("mediaUrl");
    if (kind === "none" && (file !== "" || url !== "")) {
      throw new BadRequestError("Media fields must be empty for text-first lessons.");
    }
    if (kind === "upload" && (file === "" || url !== "")) {
      throw new BadRequestError("Uploaded media requires a file and no external URL.");
    }
    if (kind === "external" && (url === "" || file !== "" || url.indexOf("https://") !== 0)) {
      throw new BadRequestError("External media requires an HTTPS URL and no uploaded file.");
    }
    if (kind !== "none" && kind !== "upload" && kind !== "external") {
      throw new BadRequestError("Unsupported media kind.");
    }

    const interest = record.getString("interest");
    const topics = record.getStringSlice("topics");
    for (let i = 0; i < topics.length; i++) {
      const topic = e.app.findRecordById("lesson_topics", topics[i]);
      if (topic.getString("interest") !== interest || !topic.getBool("active")) {
        throw new BadRequestError("Every lesson topic must be active and belong to the selected interest.");
      }
    }

    const relationChecks = [
      ["platforms", record.getString("platform")],
      ["interest_topics", interest],
      ["experience_levels", record.getString("level")],
    ];
    for (let i = 0; i < relationChecks.length; i++) {
      const relation = e.app.findRecordById(relationChecks[i][0], relationChecks[i][1]);
      if (!relation.getBool("active")) {
        throw new BadRequestError("Published lessons require active taxonomy records.");
      }
    }

    if (record.getString("status") === "published" && record.getString("publishedAt") === "") {
      throw new BadRequestError("Published lessons require a publication date.");
    }
  }

  if (e.collection.name === "lesson_chapters") {
    const lesson = e.app.findRecordById("lessons", record.getString("lesson"));
    if (record.getInt("startSec") > lesson.getInt("durationSec")) {
      throw new BadRequestError("Chapter start time cannot exceed the lesson duration.");
    }
  }

  if (e.collection.name === "lesson_activity") {
    const lesson = e.app.findRecordById("lessons", record.getString("lesson"));
    if (lesson.getString("status") !== "published") {
      throw new ForbiddenError("Progress is available only for published lessons.");
    }
    if (record.getInt("positionSec") > lesson.getInt("durationSec")) {
      throw new BadRequestError("Progress position cannot exceed the lesson duration.");
    }
    const status = record.getString("status");
    const completedAt = record.getString("completedAt");
    if (status === "completed" && completedAt === "") {
      throw new BadRequestError("Completed progress requires a completion date.");
    }
    if (status !== "completed" && completedAt !== "") {
      throw new BadRequestError("Only completed progress may have a completion date.");
    }
  }

  if (e.collection.name === "lesson_bookmarks") {
    const lesson = e.app.findRecordById("lessons", record.getString("lesson"));
    if (lesson.getString("status") !== "published") {
      throw new ForbiddenError("Bookmarks are available only for published lessons.");
    }
  }

  if (e.collection.name === "learner_preferences") {
    const interests = record.getStringSlice("interests");
    const topics = record.getStringSlice("topics");
    for (let i = 0; i < topics.length; i++) {
      const topic = e.app.findRecordById("lesson_topics", topics[i]);
      let matched = false;
      for (let j = 0; j < interests.length; j++) {
        if (topic.getString("interest") === interests[j]) {
          matched = true;
        }
      }
      if (!matched || !topic.getBool("active")) {
        throw new BadRequestError("Selected topics must be active and belong to selected interests.");
      }
    }
    if (record.getString("onboardingCompletedAt") !== "" && (record.getStringSlice("platforms").length === 0 || interests.length === 0)) {
      throw new BadRequestError("Onboarding requires at least one platform and one interest.");
    }
  }

  if (e.collection.name === "app_releases" && record.getString("status") === "published") {
    throw new BadRequestError("Create releases as drafts, add verified artifacts, then publish.");
  }

  e.next();
}, "contact_messages", "lessons", "lesson_chapters", "lesson_activity", "lesson_bookmarks", "learner_preferences", "app_releases");

onRecordUpdateRequest((e) => {
  if (e.auth && (e.auth.collectionName === "_superusers" || e.auth.collection().name === "_superusers")) {
    return e.next();
  }

  const record = e.record;

  if (e.collection.name === "lessons") {
    const kind = record.getString("mediaKind");
    const file = record.getString("mediaFile");
    const url = record.getString("mediaUrl");
    if (kind === "none" && (file !== "" || url !== "")) {
      throw new BadRequestError("Media fields must be empty for text-first lessons.");
    }
    if (kind === "upload" && (file === "" || url !== "")) {
      throw new BadRequestError("Uploaded media requires a file and no external URL.");
    }
    if (kind === "external" && (url === "" || file !== "" || url.indexOf("https://") !== 0)) {
      throw new BadRequestError("External media requires an HTTPS URL and no uploaded file.");
    }
    if (kind !== "none" && kind !== "upload" && kind !== "external") {
      throw new BadRequestError("Unsupported media kind.");
    }

    const interest = record.getString("interest");
    const topics = record.getStringSlice("topics");
    for (let i = 0; i < topics.length; i++) {
      const topic = e.app.findRecordById("lesson_topics", topics[i]);
      if (topic.getString("interest") !== interest || !topic.getBool("active")) {
        throw new BadRequestError("Every lesson topic must be active and belong to the selected interest.");
      }
    }

    const relationChecks = [
      ["platforms", record.getString("platform")],
      ["interest_topics", interest],
      ["experience_levels", record.getString("level")],
    ];
    for (let i = 0; i < relationChecks.length; i++) {
      const relation = e.app.findRecordById(relationChecks[i][0], relationChecks[i][1]);
      if (!relation.getBool("active")) {
        throw new BadRequestError("Published lessons require active taxonomy records.");
      }
    }

    if (record.getString("status") === "published" && record.getString("publishedAt") === "") {
      throw new BadRequestError("Published lessons require a publication date.");
    }
  }

  if (e.collection.name === "lesson_chapters") {
    const lesson = e.app.findRecordById("lessons", record.getString("lesson"));
    if (record.getInt("startSec") > lesson.getInt("durationSec")) {
      throw new BadRequestError("Chapter start time cannot exceed the lesson duration.");
    }
  }

  if (e.collection.name === "lesson_activity") {
    const lesson = e.app.findRecordById("lessons", record.getString("lesson"));
    if (lesson.getString("status") !== "published") {
      throw new ForbiddenError("Progress is available only for published lessons.");
    }
    if (record.getInt("positionSec") > lesson.getInt("durationSec")) {
      throw new BadRequestError("Progress position cannot exceed the lesson duration.");
    }
    const status = record.getString("status");
    const completedAt = record.getString("completedAt");
    if (status === "completed" && completedAt === "") {
      throw new BadRequestError("Completed progress requires a completion date.");
    }
    if (status !== "completed" && completedAt !== "") {
      throw new BadRequestError("Only completed progress may have a completion date.");
    }
  }

  if (e.collection.name === "lesson_bookmarks") {
    const lesson = e.app.findRecordById("lessons", record.getString("lesson"));
    if (lesson.getString("status") !== "published") {
      throw new ForbiddenError("Bookmarks are available only for published lessons.");
    }
  }

  if (e.collection.name === "learner_preferences") {
    const interests = record.getStringSlice("interests");
    const topics = record.getStringSlice("topics");
    for (let i = 0; i < topics.length; i++) {
      const topic = e.app.findRecordById("lesson_topics", topics[i]);
      let matched = false;
      for (let j = 0; j < interests.length; j++) {
        if (topic.getString("interest") === interests[j]) {
          matched = true;
        }
      }
      if (!matched || !topic.getBool("active")) {
        throw new BadRequestError("Selected topics must be active and belong to selected interests.");
      }
    }
    if (record.getString("onboardingCompletedAt") !== "" && (record.getStringSlice("platforms").length === 0 || interests.length === 0)) {
      throw new BadRequestError("Onboarding requires at least one platform and one interest.");
    }
  }

  if (e.collection.name === "app_releases" && record.getString("status") === "published") {
    if (record.getString("publishedAt") === "" || !record.getBool("windowsSupported")) {
      throw new BadRequestError("Published releases require a publication date and verified Windows support.");
    }
    const kinds = ["windows-x64-portable-exe", "windows-x64-portable-zip"];
    for (let i = 0; i < kinds.length; i++) {
      const count = e.app.countRecords("release_artifacts", $dbx.hashExp({ release: record.id, kind: kinds[i] }));
      if (count !== 1) {
        throw new BadRequestError("Published releases require exactly one verified executable and ZIP artifact.");
      }
    }
  }

  e.next();
}, "lessons", "lesson_chapters", "lesson_activity", "lesson_bookmarks", "learner_preferences", "app_releases");

onRecordDeleteRequest((e) => {
  if (e.auth && (e.auth.collectionName === "_superusers" || e.auth.collection().name === "_superusers")) {
    return e.next();
  }
  if (e.collection.name === "lessons") {
    const activityCount = e.app.countRecords("lesson_activity", $dbx.hashExp({ lesson: e.record.id }));
    const bookmarkCount = e.app.countRecords("lesson_bookmarks", $dbx.hashExp({ lesson: e.record.id }));
    if (activityCount > 0 || bookmarkCount > 0) {
      throw new BadRequestError("Unpublish referenced lessons instead of deleting learner history.");
    }
  }
  e.next();
}, "lessons");
