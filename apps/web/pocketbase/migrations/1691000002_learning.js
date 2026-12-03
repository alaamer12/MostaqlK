migrate((app) => {
  const platforms = app.findCollectionByNameOrId("platforms");
  const interests = app.findCollectionByNameOrId("interest_topics");
  const topics = app.findCollectionByNameOrId("lesson_topics");
  const levels = app.findCollectionByNameOrId("experience_levels");
  const staff = app.findCollectionByNameOrId("staff");

  const lessons = new Collection({
    name: "lessons",
    type: "base",
    fields: [
      { name: "title", type: "text", required: true, min: 10, max: 80, presentable: true },
      { name: "seoTitle", type: "text", required: true, min: 30, max: 60 },
      { name: "headline", type: "text", required: false, max: 160 },
      { name: "slug", type: "text", required: true, min: 3, max: 100, pattern: "^[a-z0-9-]+$" },
      { name: "summary", type: "text", required: true, min: 40, max: 240 },
      { name: "metaDescription", type: "text", required: true, min: 30, max: 160 },
      { name: "content", type: "text", required: true, min: 500, max: 50000 },
      { name: "durationSec", type: "number", required: true, min: 30, max: 7200, noDecimal: true },
      { name: "status", type: "select", required: true, maxSelect: 1, values: ["draft", "published"] },
      { name: "platform", type: "relation", required: true, maxSelect: 1, collectionId: platforms.id, cascadeDelete: false },
      { name: "interest", type: "relation", required: true, maxSelect: 1, collectionId: interests.id, cascadeDelete: false },
      { name: "topics", type: "relation", required: true, maxSelect: 6, collectionId: topics.id, cascadeDelete: false },
      { name: "level", type: "relation", required: true, maxSelect: 1, collectionId: levels.id, cascadeDelete: false },
      { name: "poster", type: "file", required: false, maxSelect: 1, maxSize: 5242880, mimeTypes: ["image/jpeg", "image/png", "image/webp"], protected: false, thumbs: [] },
      { name: "mediaKind", type: "select", required: true, maxSelect: 1, values: ["none", "upload", "external"] },
      { name: "mediaFile", type: "file", required: false, maxSelect: 1, maxSize: 524288000, mimeTypes: ["video/mp4", "video/webm", "video/quicktime"], protected: false, thumbs: [] },
      { name: "mediaUrl", type: "url", required: false, onlyHttps: true },
      { name: "transcript", type: "text", required: false, max: 50000 },
      { name: "publishedAt", type: "date", required: false },
      { name: "sort", type: "number", required: false, min: 0, noDecimal: true },
      { name: "author", type: "relation", required: false, maxSelect: 1, collectionId: staff.id, cascadeDelete: false },
    ],
    indexes: [
      "CREATE UNIQUE INDEX idx_lessons_slug ON lessons (slug)",
      "CREATE UNIQUE INDEX idx_lessons_seo_title_published ON lessons (seoTitle) WHERE status = 'published'",
      "CREATE INDEX idx_lessons_status_sort ON lessons (status, sort)",
      "CREATE INDEX idx_lessons_platform_status ON lessons (platform, status)",
    ],
    listRule: "status = 'published' || @request.auth.collectionName = 'staff'",
    viewRule: "status = 'published' || @request.auth.collectionName = 'staff'",
    createRule: "@request.auth.collectionName = 'staff'",
    updateRule: "@request.auth.collectionName = 'staff'",
    deleteRule: "@request.auth.collectionName = 'staff'",
  });
  app.save(lessons);

  const chapters = new Collection({
    name: "lesson_chapters",
    type: "base",
    fields: [
      { name: "lesson", type: "relation", required: true, maxSelect: 1, collectionId: lessons.id, cascadeDelete: true },
      { name: "title", type: "text", required: true, min: 2, max: 120, presentable: true },
      { name: "body", type: "text", required: true, min: 20, max: 50000 },
      { name: "startSec", type: "number", required: false, min: 0, max: 7200, noDecimal: true },
      { name: "sort", type: "number", required: false, min: 0, noDecimal: true },
    ],
    indexes: [
      "CREATE INDEX idx_lesson_chapters_lesson_sort ON lesson_chapters (lesson, sort)",
      "CREATE UNIQUE INDEX idx_lesson_chapters_lesson_sort_unique ON lesson_chapters (lesson, sort)",
    ],
    listRule: "lesson.status = 'published' || @request.auth.collectionName = 'staff'",
    viewRule: "lesson.status = 'published' || @request.auth.collectionName = 'staff'",
    createRule: "@request.auth.collectionName = 'staff'",
    updateRule: "@request.auth.collectionName = 'staff'",
    deleteRule: "@request.auth.collectionName = 'staff'",
  });
  app.save(chapters);
}, (app) => {
  app.delete(app.findCollectionByNameOrId("lesson_chapters"));
  app.delete(app.findCollectionByNameOrId("lessons"));
});
