migrate((app) => {
  const releases = new Collection({
    name: "app_releases",
    type: "base",
    fields: [
      { name: "version", type: "text", required: true, min: 5, max: 40, pattern: "^[0-9]+\\.[0-9]+\\.[0-9]+$" },
      { name: "slug", type: "text", required: true, min: 3, max: 60, pattern: "^[a-z0-9-]+$" },
      { name: "status", type: "select", required: true, maxSelect: 1, values: ["draft", "published"] },
      { name: "notesAr", type: "text", required: true, min: 40, max: 5000 },
      { name: "publishedAt", type: "date", required: false },
      { name: "windowsSupported", type: "bool", required: false },
      { name: "sort", type: "number", required: false, min: 0, noDecimal: true },
    ],
    indexes: [
      "CREATE UNIQUE INDEX idx_app_releases_version ON app_releases (version)",
      "CREATE UNIQUE INDEX idx_app_releases_slug ON app_releases (slug)",
      "CREATE INDEX idx_app_releases_status_sort ON app_releases (status, sort)",
    ],
    listRule: "status = 'published' || @request.auth.collectionName = 'staff'",
    viewRule: "status = 'published' || @request.auth.collectionName = 'staff'",
    createRule: "@request.auth.collectionName = 'staff'",
    updateRule: "@request.auth.collectionName = 'staff'",
    deleteRule: "@request.auth.collectionName = 'staff'",
  });
  app.save(releases);

  const artifacts = new Collection({
    name: "release_artifacts",
    type: "base",
    fields: [
      { name: "release", type: "relation", required: true, maxSelect: 1, collectionId: releases.id, cascadeDelete: true },
      { name: "kind", type: "select", required: true, maxSelect: 1, values: ["windows-x64-portable-exe", "windows-x64-portable-zip"] },
      { name: "fileName", type: "text", required: true, min: 5, max: 180 },
      { name: "url", type: "url", required: true, onlyHttps: true },
      { name: "sizeBytes", type: "number", required: true, min: 1, noDecimal: true },
      { name: "sha256", type: "text", required: true, min: 64, max: 64, pattern: "^[a-f0-9]{64}$" },
      { name: "sort", type: "number", required: false, min: 0, noDecimal: true },
    ],
    indexes: [
      "CREATE UNIQUE INDEX idx_release_artifacts_release_kind ON release_artifacts (release, kind)",
      "CREATE INDEX idx_release_artifacts_release_sort ON release_artifacts (release, sort)",
    ],
    listRule: "release.status = 'published' || @request.auth.collectionName = 'staff'",
    viewRule: "release.status = 'published' || @request.auth.collectionName = 'staff'",
    createRule: "@request.auth.collectionName = 'staff'",
    updateRule: "@request.auth.collectionName = 'staff'",
    deleteRule: "@request.auth.collectionName = 'staff'",
  });
  app.save(artifacts);

  let release = null;
  try {
    release = app.findFirstRecordByData("app_releases", "version", "1.0.3");
  } catch (error) {}
  if (!release) {
    release = new Record(releases);
    release.load({
      version: "1.0.3",
      slug: "v1-0-3",
      status: "published",
      notesAr: "إصدار مستقل ك الأول لسطح المكتب على Windows، مع تحسينات أيقونة شريط المهام واستقرار تشغيل التطبيق وحفظ التفضيلات في الوضع المحمول. هذا الإصدار مخصص لنظام Windows 64-bit ولا يتضمن نسخة Android.",
      publishedAt: "2026-08-26T00:00:00Z",
      windowsSupported: true,
      sort: 1,
    });
    app.save(release);
  }

  const artifactSeed = [
    {
      kind: "windows-x64-portable-exe",
      fileName: "MostaqlK-v1.0.3-windows-x64-portable.exe",
      url: "https://github.com/alaamer12/MostaqlK/releases/download/v1.0.3/MostaqlK-v1.0.3-windows-x64-portable.exe",
      sizeBytes: 128586195,
      sha256: "b87e75eddae1d4ca204ac4e7bfa63160d04795df7f49b03e37e5b0bf7790b1d0",
      sort: 1,
    },
    {
      kind: "windows-x64-portable-zip",
      fileName: "MostaqlK-v1.0.3-windows-x64-portable.zip",
      url: "https://github.com/alaamer12/MostaqlK/releases/download/v1.0.3/MostaqlK-v1.0.3-windows-x64-portable.zip",
      sizeBytes: 121148021,
      sha256: "5bb3510bf48475a968e1daeba5676005c1935ad14b2aefc17348168eb546b188",
      sort: 2,
    },
  ];
  for (let i = 0; i < artifactSeed.length; i++) {
    let existing = null;
    try {
      existing = app.findFirstRecordByFilter("release_artifacts", "release = {:release} && kind = {:kind}", { release: release.id, kind: artifactSeed[i].kind });
    } catch (error) {}
    if (!existing) {
      const artifact = new Record(artifacts);
      artifact.load({
        release: release.id,
        kind: artifactSeed[i].kind,
        fileName: artifactSeed[i].fileName,
        url: artifactSeed[i].url,
        sizeBytes: artifactSeed[i].sizeBytes,
        sha256: artifactSeed[i].sha256,
        sort: artifactSeed[i].sort,
      });
      app.save(artifact);
    }
  }
}, (app) => {
  let release = null;
  try {
    release = app.findFirstRecordByData("app_releases", "version", "1.0.3");
  } catch (error) {}
  if (release) {
    const kinds = ["windows-x64-portable-exe", "windows-x64-portable-zip"];
    for (let i = 0; i < kinds.length; i++) {
      try {
        app.delete(app.findFirstRecordByFilter("release_artifacts", "release = {:release} && kind = {:kind}", { release: release.id, kind: kinds[i] }));
      } catch (error) {}
    }
    app.delete(release);
  }
  app.delete(app.findCollectionByNameOrId("release_artifacts"));
  app.delete(app.findCollectionByNameOrId("app_releases"));
});
