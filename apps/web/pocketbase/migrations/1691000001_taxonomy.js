migrate((app) => {
  const platforms = new Collection({
    name: "platforms",
    type: "base",
    fields: [
      { name: "code", type: "select", required: true, maxSelect: 1, values: ["mostaql", "nafezly", "upwork", "hareef"] },
      { name: "nameAr", type: "text", required: true, min: 2, max: 40, presentable: true },
      { name: "slug", type: "text", required: true, min: 3, max: 60, pattern: "^[a-z0-9-]+$" },
      { name: "descriptionAr", type: "text", required: false, max: 240 },
      { name: "sort", type: "number", required: false, min: 0, noDecimal: true },
      { name: "active", type: "bool", required: false },
    ],
    indexes: [
      "CREATE UNIQUE INDEX idx_platforms_code ON platforms (code)",
      "CREATE UNIQUE INDEX idx_platforms_slug ON platforms (slug)",
    ],
    listRule: "active = true || @request.auth.collectionName = 'staff'",
    viewRule: "active = true || @request.auth.collectionName = 'staff'",
    createRule: "@request.auth.collectionName = 'staff'",
    updateRule: "@request.auth.collectionName = 'staff'",
    deleteRule: "@request.auth.collectionName = 'staff'",
  });
  app.save(platforms);

  const interests = new Collection({
    name: "interest_topics",
    type: "base",
    fields: [
      { name: "nameAr", type: "text", required: true, min: 2, max: 60, presentable: true },
      { name: "slug", type: "text", required: true, min: 3, max: 60, pattern: "^[a-z0-9-]+$" },
      { name: "descriptionAr", type: "text", required: false, max: 240 },
      { name: "sort", type: "number", required: false, min: 0, noDecimal: true },
      { name: "active", type: "bool", required: false },
    ],
    indexes: ["CREATE UNIQUE INDEX idx_interest_topics_slug ON interest_topics (slug)"],
    listRule: "active = true || @request.auth.collectionName = 'staff'",
    viewRule: "active = true || @request.auth.collectionName = 'staff'",
    createRule: "@request.auth.collectionName = 'staff'",
    updateRule: "@request.auth.collectionName = 'staff'",
    deleteRule: "@request.auth.collectionName = 'staff'",
  });
  app.save(interests);

  const topics = new Collection({
    name: "lesson_topics",
    type: "base",
    fields: [
      { name: "interest", type: "relation", required: true, maxSelect: 1, collectionId: interests.id, cascadeDelete: false },
      { name: "nameAr", type: "text", required: true, min: 2, max: 60, presentable: true },
      { name: "slug", type: "text", required: true, min: 3, max: 60, pattern: "^[a-z0-9-]+$" },
      { name: "sort", type: "number", required: false, min: 0, noDecimal: true },
      { name: "active", type: "bool", required: false },
    ],
    indexes: ["CREATE UNIQUE INDEX idx_lesson_topics_slug ON lesson_topics (slug)"],
    listRule: "active = true || @request.auth.collectionName = 'staff'",
    viewRule: "active = true || @request.auth.collectionName = 'staff'",
    createRule: "@request.auth.collectionName = 'staff'",
    updateRule: "@request.auth.collectionName = 'staff'",
    deleteRule: "@request.auth.collectionName = 'staff'",
  });
  app.save(topics);

  const levels = new Collection({
    name: "experience_levels",
    type: "base",
    fields: [
      { name: "code", type: "select", required: true, maxSelect: 1, values: ["beginner", "developing", "professional"] },
      { name: "nameAr", type: "text", required: true, min: 2, max: 40, presentable: true },
      { name: "sort", type: "number", required: false, min: 0, noDecimal: true },
      { name: "active", type: "bool", required: false },
    ],
    indexes: ["CREATE UNIQUE INDEX idx_experience_levels_code ON experience_levels (code)"],
    listRule: "active = true || @request.auth.collectionName = 'staff'",
    viewRule: "active = true || @request.auth.collectionName = 'staff'",
    createRule: "@request.auth.collectionName = 'staff'",
    updateRule: "@request.auth.collectionName = 'staff'",
    deleteRule: "@request.auth.collectionName = 'staff'",
  });
  app.save(levels);

  function ensure(collectionName, key, values) {
    let existing = null;
    try {
      existing = app.findFirstRecordByData(collectionName, key, values[key]);
    } catch (error) {}
    if (existing) {
      return existing;
    }
    const record = new Record(app.findCollectionByNameOrId(collectionName));
    record.load(values);
    return app.save(record);
  }

  const platformSeed = [
    { code: "mostaql", nameAr: "مستقل", slug: "mostaql", descriptionAr: "منصة عربية للمشاريع والعروض المهنية.", sort: 1, active: true },
    { code: "nafezly", nameAr: "نفذلي", slug: "nafezly", descriptionAr: "مشاريع ومهام للعمل الحر العربي.", sort: 2, active: true },
    { code: "upwork", nameAr: "أب وورك", slug: "upwork", descriptionAr: "سوق عالمي للخدمات والمشاريع عن بعد.", sort: 3, active: true },
    { code: "hareef", nameAr: "حريف", slug: "hareef", descriptionAr: "منصة عربية للخدمات الاحترافية.", sort: 4, active: true },
  ];
  for (let i = 0; i < platformSeed.length; i++) {
    ensure("platforms", "slug", platformSeed[i]);
  }

  const interestSeed = [
    { nameAr: "أساسيات العمل الحر", slug: "freelance-foundations", descriptionAr: "بداية مهنية واختيار الفرص المناسبة.", sort: 1, active: true },
    { nameAr: "كتابة العروض والتواصل", slug: "proposal-writing", descriptionAr: "عروض واضحة ورسائل تفتح باب التعاون.", sort: 2, active: true },
    { nameAr: "بناء معرض الأعمال", slug: "portfolio-building", descriptionAr: "تحويل المهارات إلى أدلة قابلة للتقييم.", sort: 3, active: true },
    { nameAr: "إدارة المشاريع والتنفيذ", slug: "project-execution", descriptionAr: "تنظيم التسليم وجودة العمل مع العملاء.", sort: 4, active: true },
    { nameAr: "هندسة الخدمات والتسعير", slug: "service-packaging", descriptionAr: "باقات خدمات قابلة للفهم والشراء.", sort: 5, active: true },
  ];
  for (let i = 0; i < interestSeed.length; i++) {
    ensure("interest_topics", "slug", interestSeed[i]);
  }

  const topicSeed = [
    { interest: app.findFirstRecordByData("interest_topics", "slug", "proposal-writing").id, nameAr: "كتابة العروض", slug: "proposal-writing", sort: 1, active: true },
    { interest: app.findFirstRecordByData("interest_topics", "slug", "portfolio-building").id, nameAr: "معرض الأعمال", slug: "portfolio-building", sort: 1, active: true },
    { interest: app.findFirstRecordByData("interest_topics", "slug", "project-execution").id, nameAr: "المشاريع المشرف عليها", slug: "supervised-projects", sort: 1, active: true },
    { interest: app.findFirstRecordByData("interest_topics", "slug", "freelance-foundations").id, nameAr: "المهام السريعة", slug: "micro-tasks", sort: 1, active: true },
    { interest: app.findFirstRecordByData("interest_topics", "slug", "proposal-writing").id, nameAr: "السوق العالمي", slug: "global-marketplace", sort: 2, active: true },
    { interest: app.findFirstRecordByData("interest_topics", "slug", "service-packaging").id, nameAr: "الخدمات الاحترافية", slug: "professional-services", sort: 1, active: true },
  ];
  for (let i = 0; i < topicSeed.length; i++) {
    ensure("lesson_topics", "slug", topicSeed[i]);
  }

  const levelSeed = [
    { code: "beginner", nameAr: "مبتدئ", sort: 1, active: true },
    { code: "developing", nameAr: "أطور مهاراتي", sort: 2, active: true },
    { code: "professional", nameAr: "محترف", sort: 3, active: true },
  ];
  for (let i = 0; i < levelSeed.length; i++) {
    ensure("experience_levels", "code", levelSeed[i]);
  }
}, (app) => {
  function removeBySlug(collectionName, slug) {
    try {
      app.delete(app.findFirstRecordByData(collectionName, "slug", slug));
    } catch (error) {}
  }

  const topicSlugs = ["proposal-writing", "portfolio-building", "supervised-projects", "micro-tasks", "global-marketplace", "professional-services"];
  for (let i = 0; i < topicSlugs.length; i++) {
    removeBySlug("lesson_topics", topicSlugs[i]);
  }
  const interestSlugs = ["freelance-foundations", "proposal-writing", "portfolio-building", "project-execution", "service-packaging"];
  for (let i = 0; i < interestSlugs.length; i++) {
    removeBySlug("interest_topics", interestSlugs[i]);
  }
  const levelCodes = ["beginner", "developing", "professional"];
  for (let i = 0; i < levelCodes.length; i++) {
    try {
      app.delete(app.findFirstRecordByData("experience_levels", "code", levelCodes[i]));
    } catch (error) {}
  }
  const platformSlugs = ["mostaql", "nafezly", "upwork", "hareef"];
  for (let i = 0; i < platformSlugs.length; i++) {
    removeBySlug("platforms", platformSlugs[i]);
  }

  app.delete(app.findCollectionByNameOrId("lesson_topics"));
  app.delete(app.findCollectionByNameOrId("interest_topics"));
  app.delete(app.findCollectionByNameOrId("experience_levels"));
  app.delete(app.findCollectionByNameOrId("platforms"));
});
