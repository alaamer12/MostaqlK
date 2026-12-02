migrate((app) => {
  const targets = [
    ["platforms", ["sort", "active"]],
    ["interest_topics", ["sort", "active"]],
    ["lesson_topics", ["sort", "active"]],
    ["experience_levels", ["sort", "active"]],
    ["lessons", ["sort"]],
    ["lesson_chapters", ["startSec", "sort"]],
    ["lesson_activity", ["positionSec"]],
    ["app_releases", ["sort", "windowsSupported"]],
    ["release_artifacts", ["sort"]],
  ];
  for (let i = 0; i < targets.length; i++) {
    const collection = app.findCollectionByNameOrId(targets[i][0]);
    const fieldNames = targets[i][1];
    for (let j = 0; j < fieldNames.length; j++) {
      collection.fields.getByName(fieldNames[j]).required = false;
    }
    app.save(collection);
  }
}, (app) => {
  const targets = [
    ["platforms", ["sort", "active"]],
    ["interest_topics", ["sort", "active"]],
    ["lesson_topics", ["sort", "active"]],
    ["experience_levels", ["sort", "active"]],
    ["lessons", ["sort"]],
    ["lesson_chapters", ["startSec", "sort"]],
    ["lesson_activity", ["positionSec"]],
    ["app_releases", ["sort", "windowsSupported"]],
    ["release_artifacts", ["sort"]],
  ];
  for (let i = 0; i < targets.length; i++) {
    const collection = app.findCollectionByNameOrId(targets[i][0]);
    const fieldNames = targets[i][1];
    for (let j = 0; j < fieldNames.length; j++) {
      collection.fields.getByName(fieldNames[j]).required = true;
    }
    app.save(collection);
  }
});
