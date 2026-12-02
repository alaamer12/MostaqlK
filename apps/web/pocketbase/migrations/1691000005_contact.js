migrate((app) => {
  const messages = new Collection({
    name: "contact_messages",
    type: "base",
    fields: [
      { name: "name", type: "text", required: true, min: 2, max: 80 },
      { name: "email", type: "email", required: true, max: 254 },
      { name: "reason", type: "select", required: true, maxSelect: 1, values: ["general", "support", "password-recovery", "feedback", "content"] },
      { name: "subject", type: "text", required: true, min: 3, max: 120 },
      { name: "message", type: "text", required: true, min: 20, max: 5000 },
      { name: "status", type: "select", required: true, maxSelect: 1, values: ["new", "in_progress", "resolved"] },
      { name: "locale", type: "select", required: true, maxSelect: 1, values: ["ar"] },
      { name: "created", type: "autodate", onCreate: true, onUpdate: false },
      { name: "updated", type: "autodate", onCreate: true, onUpdate: true },
    ],
    indexes: [
      "CREATE INDEX idx_contact_messages_status_created ON contact_messages (status, created)",
      "CREATE INDEX idx_contact_messages_email_created ON contact_messages (email, created)",
    ],
    listRule: null,
    viewRule: null,
    createRule: "",
    updateRule: null,
    deleteRule: null,
  });
  app.save(messages);
}, (app) => {
  app.delete(app.findCollectionByNameOrId("contact_messages"));
});
