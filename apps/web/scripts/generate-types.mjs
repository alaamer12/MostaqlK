import { spawnSync } from "node:child_process";
import { access, readFile, rename, rm } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { envOr } from "./env.mjs";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const dataDir = envOr("PB_DATA_DIR", path.join(root, "pocketbase", "data", "dev"));
const database = path.join(dataDir, "data.db");
const output = path.join(root, "src", "lib", "pocketbase", "generated.ts");
const temporaryOutput = `${output}.tmp`;

try {
  await access(database);
} catch {
  console.error(`PocketBase database not found: ${database}`);
  console.error("Run bun run db:migrate before bun run db:typegen.");
  process.exit(1);
}

const result = spawnSync("bunx", [
  "pocketbase-typegen",
  "--db",
  database,
  "--out",
  temporaryOutput,
], { cwd: root, stdio: "inherit", windowsHide: true });

if (result.status !== 0) {
  await rm(temporaryOutput, { force: true });
  process.exit(result.status ?? 1);
}

try {
  const generated = await readFile(temporaryOutput, "utf8");
  const required = [
    "export const Collections",
    'Lessons: "lessons"',
    'Staff: "staff"',
    'ContactMessages: "contact_messages"',
    'ReleaseArtifacts: "release_artifacts"',
  ];
  const missing = required.filter((token) => !generated.includes(token));
  if (missing.length > 0) {
    throw new Error(`Generated types are missing migrated collections: ${missing.join(", ")}. Run bun run db:migrate first.`);
  }
  await rename(temporaryOutput, output);
  console.log(`Created typescript definitions at ${output}`);
} catch (error) {
  await rm(temporaryOutput, { force: true });
  console.error(error instanceof Error ? error.message : String(error));
  process.exit(1);
}
