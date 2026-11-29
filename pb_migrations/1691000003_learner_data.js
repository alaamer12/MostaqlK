migrate((app) => {
  const users = app.findCollectionByNameOrId("users");
  const lessons = app.findCollectionByNameOrId("lessons");
  const platforms = app.findCollectionByNameOrId("platforms");
  const interests = app.findCollectionByNameOrId("interest_topics");
  const topics = app.findCollectionByNameOrId("lesson_topics");
  const levels = app.findCollectionByNameOrId("experience_levels");

  const preferences = new Collection({
    name: "learner_preferences",
    type: "base",
    fields: [
      { name: "user", type: "relation", required: true, maxSelect: 1, collectionId: users.id, cascadeDelete: true },
      { name: "platforms", type: "relation", required: true, maxSelect: 4, collectionId: platforms.id, cascadeDelete: false },
      { name: "interests", type: "relation", required: true, maxSelect: 5, collectionId: interests.id, cascadeDelete: false },
      { name: "topics", type: "relation", required: false, maxSelect: 6, collectionId: topics.id, cascadeDelete: false },
      { name: "level", type: "relation", required: false, maxSelect: 1, collectionId: levels.id, cascadeDelete: false },
      { name: "onboardingCompletedAt", type: "date", required: false },
    ],
    indexes: ["CREATE UNIQUE INDEX idx_learner_preferences_user ON learner_preferences (user)"],
    listRule: "@request.auth.collectionName = 'users' && user = @request.auth.id",
    viewRule: "@request.auth.collectionName = 'users' && user = @request.auth.id",
    createRule: "@request.auth.collectionName = 'users' && user = @request.auth.id",
    updateRule: "@request.auth.collectionName = 'users' && user = @request.auth.id",
    deleteRule: "@request.auth.collectionName = 'users' && user = @request.auth.id",
  });
  app.save(preferences);

  const activity = new Collection({
    name: "lesson_activity",
    type: "base",
    fields: [
      { name: "user", type: "relation", required: true, maxSelect: 1, collectionId: users.id, cascadeDelete: true },
      { name: "lesson", type: "relation", required: true, maxSelect: 1, collectionId: lessons.id, cascadeDelete: true },
      { name: "status", type: "select", required: true, maxSelect: 1, values: ["not_started", "in_progress", "completed"] },
      { name: "positionSec", type: "number", required: false, min: 0, max: 7200, noDecimal: true },
      { name: "lastViewedAt", type: "date", required: true },
      { name: "completedAt", type: "date", required: false },
    ],
    indexes: [
      "CREATE UNIQUE INDEX idx_lesson_activity_user_lesson ON lesson_activity (user, lesson)",
      "CREATE INDEX idx_lesson_activity_user_viewed ON lesson_activity (user, lastViewedAt)",
    ],
    listRule: "@request.auth.collectionName = 'users' && user = @request.auth.id && lesson.status = 'published'",
    viewRule: "@request.auth.collectionName = 'users' && user = @request.auth.id && lesson.status = 'published'",
    createRule: "@request.auth.collectionName = 'users' && user = @request.auth.id",
    updateRule: "@request.auth.collectionName = 'users' && user = @request.auth.id && lesson.status = 'published'",
    deleteRule: "@request.auth.collectionName = 'users' && user = @request.auth.id",
  });
  app.save(activity);

  const bookmarks = new Collection({
    name: "lesson_bookmarks",
    type: "base",
    fields: [
      { name: "user", type: "relation", required: true, maxSelect: 1, collectionId: users.id, cascadeDelete: true },
      { name: "lesson", type: "relation", required: true, maxSelect: 1, collectionId: lessons.id, cascadeDelete: true },
      { name: "created", type: "autodate", onCreate: true, onUpdate: false },
    ],
    indexes: [
      "CREATE UNIQUE INDEX idx_lesson_bookmarks_user_lesson ON lesson_bookmarks (user, lesson)",
      "CREATE INDEX idx_lesson_bookmarks_user_created ON lesson_bookmarks (user, created)",
    ],
    listRule: "@request.auth.collectionName = 'users' && user = @request.auth.id && lesson.status = 'published'",
    viewRule: "@request.auth.collectionName = 'users' && user = @request.auth.id && lesson.status = 'published'",
    createRule: "@request.auth.collectionName = 'users' && user = @request.auth.id",
    updateRule: "@request.auth.collectionName = 'users' && user = @request.auth.id && lesson.status = 'published'",
    deleteRule: "@request.auth.collectionName = 'users' && user = @request.auth.id",
  });
  app.save(bookmarks);
}, (app) => {
  app.delete(app.findCollectionByNameOrId("lesson_bookmarks"));
  app.delete(app.findCollectionByNameOrId("lesson_activity"));
  app.delete(app.findCollectionByNameOrId("learner_preferences"));
});
