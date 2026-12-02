migrate((app) => {
  const settings = app.settings();
  settings.meta.appName = "MostaqlK";
  settings.logs.maxDays = 7;
  app.save(settings);

  const users = app.findCollectionByNameOrId("users");
  if (!users.fields.getByName("displayName")) {
    users.fields.add(new TextField({
      name: "displayName",
      required: true,
      min: 2,
      max: 80,
      presentable: true,
    }));
  }
  users.authRule = "";
  users.listRule = "id = @request.auth.id";
  users.viewRule = "id = @request.auth.id";
  users.createRule = "";
  users.updateRule = "id = @request.auth.id";
  users.deleteRule = null;
  users.passwordAuth = { enabled: true, identityFields: ["email"] };
  users.oauth2.enabled = false;
  users.mfa.enabled = false;
  users.otp.enabled = false;
  users.authAlert.enabled = false;
  app.save(users);

  const staff = new Collection({
    name: "staff",
    type: "auth",
    fields: [
      {
        name: "displayName",
        type: "text",
        required: true,
        min: 2,
        max: 80,
        presentable: true,
      },
    ],
    listRule: "@request.auth.collectionName = 'staff' && id = @request.auth.id",
    viewRule: "@request.auth.collectionName = 'staff' && id = @request.auth.id",
    createRule: null,
    updateRule: null,
    deleteRule: null,
    authRule: "",
    manageRule: null,
    passwordAuth: { enabled: true, identityFields: ["email"] },
    oauth2: { enabled: false },
    mfa: { enabled: false },
    otp: { enabled: false },
  });
  staff.authAlert.enabled = false;
  app.save(staff);
}, (app) => {
  const staff = app.findCollectionByNameOrId("staff");
  app.delete(staff);

  const users = app.findCollectionByNameOrId("users");
  users.fields.removeByName("displayName");
  users.authRule = "";
  users.listRule = "id = @request.auth.id";
  users.viewRule = "id = @request.auth.id";
  users.createRule = "";
  users.updateRule = "id = @request.auth.id";
  users.deleteRule = "id = @request.auth.id";
  users.authAlert.enabled = true;
  app.save(users);
});
