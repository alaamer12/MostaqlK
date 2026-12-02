import { access, mkdir, mkdtemp, readFile, readdir, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import PocketBase from "pocketbase";
import { randomCredentials } from "../tests/db/fixtures.mjs";
import { runLearnerChecks } from "../tests/db/learner.mjs";
import {
  cleanupRuntimeFixtures,
  runMigrationLifecycle,
} from "../tests/db/lifecycle.mjs";
import { verifyRestartPersistence } from "../tests/db/persistence.mjs";
import { verifyPublicSeed } from "../tests/db/public.mjs";
import {
  prepareStaffContentFixtures,
  runStaffContentChecks,
} from "../tests/db/staff.mjs";
import { runStaffTaxonomyChecks } from "../tests/db/staff-taxonomy.mjs";
import { runSuperuserChecks } from "../tests/db/superuser.mjs";
import {
  ContractError,
  StopHarness,
  assertNoSecrets,
  createHarness,
  expect,
  expectEqual,
  getFreePort,
  isPortAvailable,
  launchServer,
  removeTemporaryDirectory,
  runCli,
  stopServer,
  waitForHealth,
} from "../tests/db/support.mjs";

const projectRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const binary = path.join(projectRoot, "pocketbase", "bin", "pocketbase.exe");
const migrationsDir = path.join(projectRoot, "pocketbase", "migrations");
const hooksDir = path.join(projectRoot, "pocketbase", "hooks");
const scratchRoot = path.join(projectRoot, "scratch");
const reportPath = path.join(projectRoot, "artifacts", "database-test-report.json");
const expectedMigrations = [
  "1691000000_identity.js",
  "1691000001_taxonomy.js",
  "1691000002_learning.js",
  "1691000003_learner_data.js",
  "1691000004_releases.js",
  "1691000005_contact.js",
  "1691000006_allow_zero_and_false.js",
  "1691000007_seed_lessons.js",
];

const h = createHarness();
const credentials = {
  superuser: randomCredentials("superuser", "Local Superuser"),
  staff: randomCredentials("staff", "Database Test Staff"),
  learnerA: randomCredentials("learner-a", "Learner A"),
  learnerB: randomCredentials("learner-b", "Learner B"),
  staffProvisionAttempt: randomCredentials("staff-denied", "Staff Provision Attempt"),
};
const token = credentials.superuser.email.split("-")[1]?.split("@")[0] || "isolated";
let ctx = null;
let temporaryDirectory = null;
const cleanup = {
  serverStopped: false,
  forcedTermination: false,
  temporaryDirectoryRemoved: false,
  portReleased: false,
};

function normalizedRecord(response) {
  return response?.record ?? response;
}

function collectSecrets(context) {
  if (!context) return [];
  const values = [];
  for (const credential of Object.values(context.credentials || {})) {
    if (credential && typeof credential === "object") {
      values.push(credential.email, credential.password);
    }
  }
  if (context.fixtures?.temporaryStaffCredentials) {
    values.push(
      context.fixtures.temporaryStaffCredentials.email,
      context.fixtures.temporaryStaffCredentials.password,
    );
  }
  for (const client of Object.values(context.actors || {})) {
    if (client?.authStore?.token) values.push(client.authStore.token);
  }
  return values;
}

function buildReport() {
  const snapshot = h.snapshot();
  return {
    schemaVersion: 1,
    status: snapshot.summary.status,
    startedAt: snapshot.startedAt,
    finishedAt: snapshot.finishedAt,
    durationMs: snapshot.summary.durationMs,
    runtime: ctx?.runtime || {},
    counts: ctx?.counts || {},
    groups: snapshot.groups,
    assertions: snapshot.assertions,
    summary: {
      total: snapshot.summary.total,
      passed: snapshot.summary.passed,
      failed: snapshot.summary.failed,
    },
    failure: snapshot.failure,
    cleanup,
  };
}

try {
  await h.check("harness.preflight", "ordered migrations and validation hook are present", async () => {
    const files = (await readdir(migrationsDir)).filter((name) => name.endsWith(".js")).sort();
    expectEqual(files.join("|"), expectedMigrations.join("|"), "ordered migration files");
    await access(path.join(hooksDir, "validation.pb.js"));
  }, { migrations: 8, hooks: 1 });

  await h.check("harness.preflight", "bundled PocketBase reports version 0.40.6", async () => {
    const result = await runCli({ binary, args: ["--version"] });
    expect(/version\s+0\.40\.6/i.test(result.stdout), "bundled PocketBase version was not 0.40.6");
    ctx = ctx || {};
    ctx.runtime = {
      pocketbase: "0.40.6",
      bun: process.versions.bun,
      bunNodeCompatibility: process.versions.node,
      platform: process.platform,
    };
  }, { binaries: 1 });

  await h.check("harness.preflight", "installed PocketBase SDK reports version 0.29.0", async () => {
    const packageJson = JSON.parse(
      await readFile(path.join(projectRoot, "node_modules", "pocketbase", "package.json"), "utf8"),
    );
    expectEqual(packageJson.version, "0.29.0", "PocketBase SDK version");
    ctx.runtime.sdk = packageJson.version;
  }, { packages: 1 });

  await h.check("harness.preflight", "Node CLI runtime version is captured", async () => {
    const result = await runCli({ binary: "node", args: ["--version"] });
    const version = result.stdout.trim().replace(/^v/, "");
    expect(/^\d+\.\d+\.\d+$/.test(version), "Node CLI did not report a semantic version");
    ctx.runtime.node = version;
  }, { runtimes: 1 });

  await h.check("harness.isolation", "temporary database uses a unique owned scratch path", async () => {
    await mkdir(scratchRoot, { recursive: true });
    temporaryDirectory = await mkdtemp(path.join(scratchRoot, "pb-test-"));
    const dataDir = path.join(temporaryDirectory, "data");
    await mkdir(dataDir);
    expectEqual(path.dirname(temporaryDirectory), scratchRoot, "temporary database parent");
    expect(path.basename(temporaryDirectory).startsWith("pb-test-"), "temporary database prefix was invalid");
    expect(!temporaryDirectory.toLowerCase().includes("pb-install"), "temporary path collided with a forbidden fixture");
    ctx.dataDir = dataDir;
    ctx.temporaryDirectory = temporaryDirectory;
  }, { databases: 1 });

  await h.check("harness.isolation", "server uses an ephemeral localhost port other than 8090", async () => {
    const port = await getFreePort();
    expect(port !== 8090, "port 8090 is forbidden");
    ctx.port = port;
    ctx.baseUrl = `http://127.0.0.1:${port}`;
    ctx.server = {
      binary,
      dataDir: ctx.dataDir,
      migrationsDir,
      hooksDir,
      port,
      projectRoot,
    };
  }, { ports: 1 });

  ctx.binary = binary;
  ctx.migrationsDir = migrationsDir;
  ctx.hooksDir = hooksDir;
  ctx.h = h;
  ctx.credentials = credentials;
  ctx.fixtures = {};
  ctx.counts = {};
  ctx.lifecycleOutputs = {};
  ctx.actors = {
    anonymous: new PocketBase(ctx.baseUrl),
    signup: new PocketBase(ctx.baseUrl),
    learnerA: new PocketBase(ctx.baseUrl),
    learnerB: new PocketBase(ctx.baseUrl),
    staff: new PocketBase(ctx.baseUrl),
    superuser: new PocketBase(ctx.baseUrl),
  };
  ctx.token = token;

  await h.check("harness.server", "fresh PocketBase starts and becomes healthy", async () => {
    const child = await launchServer(ctx.server);
    ctx.child = child;
    await waitForHealth(ctx.baseUrl, child);
    return child;
  }, { servers: 1 });

  await h.check("identity.superuser", "random local superuser is provisioned through the PocketBase CLI", async () => {
    const stopped = await stopServer(ctx.child);
    ctx.child = null;
    expectEqual(stopped.forced, false, "forced termination during superuser provisioning");
    await runCli({
      binary,
      args: [
        "superuser",
        "upsert",
        credentials.superuser.email,
        credentials.superuser.password,
        `--dir=${ctx.dataDir}`,
        "--automigrate=false",
      ],
    });
    const child = await launchServer(ctx.server);
    ctx.child = child;
    await waitForHealth(ctx.baseUrl, child);
    const auth = await ctx.actors.superuser.collection("_superusers").authWithPassword(
      credentials.superuser.email,
      credentials.superuser.password,
    );
    expect(auth.token, "superuser token was empty");
    expect(auth.record.id, "superuser record id was empty");
  }, { superusers: 1 });

  await h.check("identity.staff", "superuser provisions staff through the SDK", async () => {
    const response = await ctx.actors.superuser.collection("staff").create({
      email: credentials.staff.email,
      password: credentials.staff.password,
      passwordConfirm: credentials.staff.password,
      displayName: credentials.staff.displayName,
    });
    ctx.fixtures.staff = normalizedRecord(response);
    expectEqual(ctx.fixtures.staff.email, credentials.staff.email, "provisioned staff email");
  }, { staff: 1 });

  for (const [label, credential] of [["A", credentials.learnerA], ["B", credentials.learnerB]]) {
    await h.check("identity.learners", `learner ${label} signs up through the public users API`, async () => {
      const response = await ctx.actors.signup.collection("users").create({
        email: credential.email,
        password: credential.password,
        passwordConfirm: credential.password,
        displayName: credential.displayName,
      });
      ctx.fixtures[`learner${label}`] = normalizedRecord(response);
      ctx.actors.signup.authStore.clear();
      expect(
        Boolean(ctx.fixtures[`learner${label}`]?.id) &&
          ctx.fixtures[`learner${label}`]?.displayName === credential.displayName,
        `learner ${label} signup response keys=${Object.keys(response || {}).join(",")}`,
      );
    }, { users: 1 });
  }

  await h.check("identity.staff", "staff authenticates with its intended independent client", async () => {
    const auth = await ctx.actors.staff.collection("staff").authWithPassword(
      credentials.staff.email,
      credentials.staff.password,
    );
    expectEqual(auth.record.id, ctx.fixtures.staff.id, "authenticated staff id");
  }, { authenticated: 1 });

  for (const [label, credential] of [["A", credentials.learnerA], ["B", credentials.learnerB]]) {
    await h.check("identity.learners", `learner ${label} authenticates with its intended independent client`, async () => {
      const client = label === "A" ? ctx.actors.learnerA : ctx.actors.learnerB;
      const auth = await client.collection("users").authWithPassword(credential.email, credential.password);
      expectEqual(auth.record.id, ctx.fixtures[`learner${label}`].id, `learner ${label} authenticated id`);
    }, { authenticated: 1 });
  }

  await h.check("identity.isolation", "anonymous and signup clients remain unauthenticated", async () => {
    expectEqual(ctx.actors.anonymous.authStore.isValid, false, "anonymous auth store validity");
    expectEqual(ctx.actors.signup.authStore.isValid, false, "signup auth store validity");
    expectEqual(ctx.actors.anonymous.authStore.token, "", "anonymous auth token");
    expectEqual(ctx.actors.signup.authStore.token, "", "signup auth token");
    expect(
      ctx.actors.learnerA !== ctx.actors.learnerB &&
      ctx.actors.staff !== ctx.actors.superuser &&
      ctx.actors.anonymous !== ctx.actors.superuser,
      "actor clients were not independent",
    );
  }, { actors: 5 });

  await h.check("harness.seed", "canonical seed records are loaded for relationship assertions", async () => {
    const superuser = ctx.actors.superuser;
    const platforms = await superuser.collection("platforms").getFullList();
    const interests = await superuser.collection("interest_topics").getFullList();
    const topics = await superuser.collection("lesson_topics").getFullList();
    const levels = await superuser.collection("experience_levels").getFullList();
    const lessons = await superuser.collection("lessons").getFullList({ sort: "sort" });
    const chapters = await superuser.collection("lesson_chapters").getFullList({ sort: "sort" });
    const releases = await superuser.collection("app_releases").getFullList();
    const artifacts = await superuser.collection("release_artifacts").getFullList();
    const release = releases.find((row) => row.version === "1.0.3");
    expect(release, "canonical release was missing");
    ctx.seed = {
      platforms,
      interests,
      topics,
      levels,
      lessons,
      chapters,
      release,
      artifacts: artifacts.filter((row) => row.release === release.id),
      platformMostaql: platforms.find((row) => row.code === "mostaql"),
      platformNafezly: platforms.find((row) => row.code === "nafezly"),
      platformHareef: platforms.find((row) => row.code === "hareef"),
      interestProposal: interests.find((row) => row.slug === "proposal-writing"),
      interestPortfolio: interests.find((row) => row.slug === "portfolio-building"),
      topicProposal: topics.find((row) => row.slug === "proposal-writing"),
      topicPortfolio: topics.find((row) => row.slug === "portfolio-building"),
      levelBeginner: levels.find((row) => row.code === "beginner"),
      levelDeveloping: levels.find((row) => row.code === "developing"),
      levelProfessional: levels.find((row) => row.code === "professional"),
      platformByCode: new Map(platforms.map((row) => [row.code, row])),
      levelByCode: new Map(levels.map((row) => [row.code, row])),
    };
    expectEqual(platforms.length, 4, "seed platform count");
    expectEqual(interests.length, 5, "seed interest count");
    expectEqual(topics.length, 6, "seed topic count");
    expectEqual(levels.length, 3, "seed level count");
    expectEqual(lessons.length, 6, "seed lesson count");
    expectEqual(chapters.length, 24, "seed chapter count");
    expectEqual(releases.length, 1, "seed release count");
    expectEqual(ctx.seed.artifacts.length, 2, "seed artifact count");
    ctx.counts.initialSeed = {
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

  await verifyPublicSeed(ctx);
  await runStaffTaxonomyChecks(ctx);
  await prepareStaffContentFixtures(ctx);
  await runLearnerChecks(ctx);
  await runStaffContentChecks(ctx);
  await runSuperuserChecks(ctx);
  await verifyRestartPersistence(ctx);
  await cleanupRuntimeFixtures(ctx);
  await runMigrationLifecycle(ctx);

  for (const [label, output] of Object.entries(ctx.lifecycleOutputs)) {
    console.log(`lifecycle.${label}: ${output}`);
  }
} catch (error) {
  if (error instanceof StopHarness) {
    // The named failed assertion is already recorded by the harness.
  } else {
    h.recordUnhandled(error);
  }
} finally {
  if (ctx?.child) {
    try {
      const stopped = await stopServer(ctx.child);
      cleanup.serverStopped = stopped.stopped;
      cleanup.forcedTermination = stopped.forced;
      ctx.child = null;
    } catch (error) {
      h.recordUnhandled(error);
    }
  } else {
    cleanup.serverStopped = true;
  }

  if (temporaryDirectory) {
    try {
      cleanup.temporaryDirectoryRemoved = await removeTemporaryDirectory(temporaryDirectory);
    } catch (error) {
      h.recordUnhandled(error);
    }
  }

  if (ctx?.port) {
    try {
      cleanup.portReleased = await isPortAvailable(ctx.port);
    } catch (error) {
      h.recordUnhandled(error);
    }
  }

  if (
    temporaryDirectory &&
    (!cleanup.serverStopped || cleanup.forcedTermination || !cleanup.temporaryDirectoryRemoved || !cleanup.portReleased)
  ) {
    h.recordUnhandled(new ContractError("Temporary database, child process, or localhost port cleanup verification failed."));
  }

  if (!h.snapshot().failure) {
    try {
      await h.check("security.output", "report contains no credential or token material", async () => {
        const serialized = JSON.stringify(buildReport());
        assertNoSecrets(serialized, collectSecrets(ctx));
      }, { secrets: 0 });
    } catch (error) {
      if (!(error instanceof StopHarness)) h.recordUnhandled(error);
    }
  }

  try {
    await mkdir(path.dirname(reportPath), { recursive: true });
    cleanup.reportWritten = true;
    const report = buildReport();
    assertNoSecrets(JSON.stringify(report), collectSecrets(ctx));
    await writeFile(reportPath, `${JSON.stringify(report, null, 2)}\n`, "utf8");
  } catch (error) {
    h.recordUnhandled(error);
    cleanup.reportWritten = false;
  }

  const snapshot = h.snapshot();
  const label = snapshot.summary.status === "pass" ? "PASS" : "FAIL";
  if (snapshot.failure) {
    const detail = snapshot.failure.message
      ? snapshot.failure.message
      : snapshot.failure.httpStatus
        ? `HTTP ${snapshot.failure.httpStatus}`
        : snapshot.failure.type;
    console.log(`${label} ${snapshot.failure.group}/${snapshot.failure.name}: ${detail}`);
  }
  console.log(
    `${label} assertions=${snapshot.summary.total} passed=${snapshot.summary.passed} failed=${snapshot.summary.failed} groups=${snapshot.groups.length} durationMs=${snapshot.summary.durationMs}`,
  );
  console.log(`report=${reportPath}`);
  process.exitCode = snapshot.summary.status === "pass" ? 0 : 1;
}
