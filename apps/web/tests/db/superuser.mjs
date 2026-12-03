import PocketBase from "pocketbase";
import { contactPayload, randomCredentials } from "./fixtures.mjs";
import { expectEqual } from "./support.mjs";

export async function runSuperuserChecks(ctx) {
  const { h, actors, fixtures, token } = ctx;
  const superuser = actors.superuser;

  await h.check("superuser.contact", "superuser can list and view contact messages", async () => {
    const rows = await superuser.collection("contact_messages").getList();
    expectEqual(rows.totalItems, 1, "superuser contact count before temporary contact");
    const viewed = await superuser.collection("contact_messages").getOne(fixtures.contact.id);
    expectEqual(viewed.id, fixtures.contact.id, "superuser viewed contact id");
  }, { rows: 1, read: 1 });

  await h.check("superuser.contact", "superuser can update contact message status", async () => {
    fixtures.contact = await superuser.collection("contact_messages").update(fixtures.contact.id, {
      status: "resolved",
    });
    expectEqual(fixtures.contact.status, "resolved", "superuser-updated contact status");
  }, { updated: 1 });

  await h.check("superuser.contact", "superuser can delete a contact message", async () => {
    const temporary = await actors.anonymous.collection("contact_messages").create(
      contactPayload(`${token}-delete`),
    );
    await superuser.collection("contact_messages").delete(temporary.id);
    const rows = await superuser.collection("contact_messages").getList(1, 50, {
      filter: superuser.filter("id = {:id}", { id: temporary.id }),
    });
    expectEqual(rows.totalItems, 0, "deleted contact count");
  }, { created: 1, deleted: 1 });

  await h.check("superuser.staff", "superuser can provision a temporary staff account", async () => {
    const credentials = randomCredentials("temporary-staff", "Temporary Staff");
    fixtures.temporaryStaffCredentials = credentials;
    fixtures.temporaryStaff = await superuser.collection("staff").create({
      email: credentials.email,
      password: credentials.password,
      passwordConfirm: credentials.password,
      displayName: credentials.displayName,
    });
    expectEqual(fixtures.temporaryStaff.displayName, credentials.displayName, "provisioned staff display name");
  }, { created: 1 });

  await h.check("superuser.staff", "provisioned staff credentials authenticate before deletion", async () => {
    const temporaryClient = new PocketBase(ctx.baseUrl);
    const auth = await temporaryClient.collection("staff").authWithPassword(
      fixtures.temporaryStaffCredentials.email,
      fixtures.temporaryStaffCredentials.password,
    );
    expectEqual(auth.record.id, fixtures.temporaryStaff.id, "temporary staff authenticated id");
    temporaryClient.authStore.clear();
  }, { authenticated: 1 });

  await h.check("superuser.staff", "superuser can delete a staff account and invalidate authentication", async () => {
    await superuser.collection("staff").delete(fixtures.temporaryStaff.id);
    const deletedClient = new PocketBase(ctx.baseUrl);
    try {
      await deletedClient.collection("staff").authWithPassword(
        fixtures.temporaryStaffCredentials.email,
        fixtures.temporaryStaffCredentials.password,
      );
      throw new Error("Deleted staff authentication unexpectedly succeeded.");
    } catch (error) {
      if (![400, 403, 404].includes(error?.status)) {
        throw error;
      }
    }
    fixtures.temporaryStaff = null;
  }, { deleted: 1 });

  await h.check("superuser.learner-data", "superuser can read learner-owned records for backend management", async () => {
    const learnerAId = actors.learnerA.authStore.record.id;
    const learnerBId = actors.learnerB.authStore.record.id;
    await superuser.collection("users").getOne(learnerAId);
    await superuser.collection("users").getOne(learnerBId);
    await superuser.collection("learner_preferences").getOne(fixtures.preferenceA.id);
    await superuser.collection("learner_preferences").getOne(fixtures.preferenceB.id);
    await superuser.collection("lesson_activity").getOne(fixtures.activityA.id);
    await superuser.collection("lesson_activity").getOne(fixtures.activityB.id);
    await superuser.collection("lesson_bookmarks").getOne(fixtures.bookmarkA.id);
    await superuser.collection("lesson_bookmarks").getOne(fixtures.bookmarkB.id);
  }, { users: 2, preferences: 2, activity: 2, bookmarks: 2 });
}
