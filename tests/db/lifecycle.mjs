import {
  expectEqual,
  isPortAvailable,
  launchServer,
  oneLine,
  readDatabaseCounts,
  runCli,
  stopServer,
  waitForHealth,
} from "./support.mjs";
import { expect } from "./support.mjs";

export async function cleanupRuntimeFixtures(ctx) {
  const { h, actors, fixtures } = ctx;
  const superuser = actors.superuser;

  await h.check("lifecycle.cleanup", "temporary draft and referenced lessons are removed before seed lifecycle checks", async () => {
    await superuser.collection("lessons").delete(fixtures.draftLesson.id);
    await superuser.collection("lessons").delete(fixtures.referencedLesson.id);
    fixtures.draftLesson = null;
    fixtures.draftChapter = null;
    fixtures.referencedLesson = null;
    fixtures.activityReferenced = null;
    fixtures.bookmarkReferenced = null;
  }, { lessons: 2 });

  await h.check("lifecycle.cleanup", "temporary inactive taxonomy is removed before seed lifecycle checks", async () => {
    await superuser.collection("lesson_topics").delete(fixtures.inactiveTopic.id);
    await superuser.collection("interest_topics").delete(fixtures.inactiveInterest.id);
    fixtures.inactiveTopic = null;
    fixtures.inactiveInterest = null;
  }, { topics: 1, interests: 1 });

  await h.check("lifecycle.cleanup", "only canonical content counts remain before migration lifecycle checks", async () => {
    const lessons = await superuser.collection("lessons").getFullList();
    const chapters = await superuser.collection("lesson_chapters").getFullList();
    const releases = await superuser.collection("app_releases").getFullList();
    const artifacts = await superuser.collection("release_artifacts").getFullList();
    expectEqual(lessons.length, 6, "canonical lesson count before lifecycle");
    expectEqual(chapters.length, 24, "canonical chapter count before lifecycle");
    expectEqual(releases.length, 1, "canonical release count before lifecycle");
    expectEqual(artifacts.length, 2, "canonical artifact count before lifecycle");
    ctx.counts.beforeLifecycle = { lessons: 6, chapters: 24, releases: 1, artifacts: 2 };
  }, { lessons: 6, chapters: 24, releases: 1, artifacts: 2 });

  await h.check("lifecycle.cleanup", "PocketBase stops before CLI migration commands", async () => {
    const stopped = await stopServer(ctx.child);
    ctx.child = null;
    expectEqual(stopped.forced, false, "forced server termination flag before migrations");
    expectEqual(await isPortAvailable(ctx.port), true, "localhost port released before migrations");
  }, { stopped: 1 });
}

export async function runMigrationLifecycle(ctx) {
  const { h, actors, server, counts } = ctx;
  const migrateArgs = (action, amount = undefined) => [
    "migrate",
    action,
    ...(amount === undefined ? [] : [String(amount)]),
    `--dir=${ctx.dataDir}`,
    `--migrationsDir=${ctx.migrationsDir}`,
    `--hooksDir=${ctx.hooksDir}`,
    "--automigrate=false",
  ];

  await h.check("migration.rerun", "migrate up is a no-op with no duplicate seeds or new migrations", async () => {
    const before = readDatabaseCounts(ctx.dataDir);
    const result = await runCli({ binary: ctx.binary, args: migrateArgs("up") });
    const after = readDatabaseCounts(ctx.dataDir);
    expectEqual(after.lessons, before.lessons, "lesson count after migrate up rerun");
    expectEqual(after.chapters, before.chapters, "chapter count after migrate up rerun");
    expectEqual(after.migrations, before.migrations, "migration count after migrate up rerun");
    expect(/no new migrations to apply/i.test(result.stdout), "migrate up did not report a no-op");
    counts.migrationRerun = { before, after, durationMs: result.durationMs };
    ctx.lifecycleOutputs.rerun = oneLine(result.stdout);
  }, { migrations: 8 });

  await h.check("migration.down", "migrate down 1 accepts confirmation and removes the seed migration", async () => {
    const result = await runCli({
      binary: ctx.binary,
      args: migrateArgs("down", 1),
      input: "y\n",
    });
    const after = readDatabaseCounts(ctx.dataDir);
    expectEqual(after.lessons, 0, "lesson count after migrate down 1");
    expectEqual(after.chapters, 0, "chapter count after migrate down 1");
    expectEqual(after.migrations, counts.migrationRerun.before.migrations - 1, "migration count after migrate down 1");
    counts.migrationDown = { after, durationMs: result.durationMs, confirmationInputSupplied: true };
    ctx.lifecycleOutputs.down = oneLine(result.stdout);
  }, { migrations: counts.migrationRerun.before.migrations - 1, lessons: 0, chapters: 0 });

  await h.check("migration.up", "migrate up 1 restores the canonical seed exactly once", async () => {
    const result = await runCli({ binary: ctx.binary, args: migrateArgs("up", 1) });
    const after = readDatabaseCounts(ctx.dataDir);
    expectEqual(after.lessons, 6, "lesson count after migrate up 1");
    expectEqual(after.chapters, 24, "chapter count after migrate up 1");
    expectEqual(after.migrations, counts.migrationRerun.before.migrations, "migration count after migrate up 1");
    counts.migrationUp = { after, durationMs: result.durationMs };
    ctx.lifecycleOutputs.up = oneLine(result.stdout);
  }, { migrations: counts.migrationRerun.before.migrations, lessons: 6, chapters: 24 });

  await h.check("migration.final-server", "PocketBase starts successfully after the down/up lifecycle", async () => {
    ctx.child = await launchServer(server);
    await waitForHealth(ctx.baseUrl, ctx.child);
  }, { started: 1 });

  await h.check("migration.final-counts", "API counts confirm canonical seed restoration", async () => {
    const auth = await actors.superuser.collection("_superusers").authWithPassword(
      ctx.credentials.superuser.email,
      ctx.credentials.superuser.password,
    );
    expect(auth.record.id, "superuser auth record id was empty after migration lifecycle");
    const [lessons, chapters, platforms, interests, topics, levels, releases, artifacts] = await Promise.all([
      actors.superuser.collection("lessons").getFullList(),
      actors.superuser.collection("lesson_chapters").getFullList(),
      actors.superuser.collection("platforms").getFullList(),
      actors.superuser.collection("interest_topics").getFullList(),
      actors.superuser.collection("lesson_topics").getFullList(),
      actors.superuser.collection("experience_levels").getFullList(),
      actors.superuser.collection("app_releases").getFullList(),
      actors.superuser.collection("release_artifacts").getFullList(),
    ]);
    expectEqual(lessons.length, 6, "final API lesson count");
    expectEqual(chapters.length, 24, "final API chapter count");
    expectEqual(platforms.length, 4, "final API platform count");
    expectEqual(interests.length, 5, "final API interest count");
    expectEqual(topics.length, 6, "final API topic count");
    expectEqual(levels.length, 3, "final API level count");
    expectEqual(releases.length, 1, "final API release count");
    expectEqual(artifacts.length, 2, "final API artifact count");
    counts.finalSeed = {
      lessons: 6,
      chapters: 24,
      platforms: 4,
      interests: 5,
      topics: 6,
      levels: 3,
      releases: 1,
      artifacts: 2,
    };
  }, { lessons: 6, chapters: 24, platforms: 4, interests: 5, topics: 6, levels: 3, releases: 1, artifacts: 2 });
}
