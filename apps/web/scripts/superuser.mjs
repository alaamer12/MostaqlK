import { spawn } from "node:child_process";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { env, envOr } from "./env.mjs";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const binary = path.join(root, "pocketbase", "bin", process.platform === "win32" ? "pocketbase.exe" : "pocketbase");

const [argEmail, argPassword] = process.argv.slice(2);
const email = argEmail ?? env("PB_SUPERUSER_EMAIL")?.trim();
const password = argPassword ?? env("PB_SUPERUSER_PASSWORD")?.trim();

if (!email || !password) {
  console.error(
    "Missing superuser credentials. Set PB_SUPERUSER_EMAIL and PB_SUPERUSER_PASSWORD in .env, or pass them as arguments:\n  bun run db:superuser <email> <password>",
  );
  process.exit(1);
}

const defaults = [
  `--dir=${envOr("PB_DATA_DIR", path.join(root, "pocketbase", "data", "dev"))}`,
  `--migrationsDir=${envOr("PB_MIGRATIONS_DIR", path.join(root, "pocketbase", "migrations"))}`,
  `--hooksDir=${envOr("PB_HOOKS_DIR", path.join(root, "pocketbase", "hooks"))}`,
  "--automigrate=false",
];

const child = spawn(binary, ["superuser", "upsert", email, password, ...defaults], {
  stdio: "inherit",
  windowsHide: true,
});

child.on("error", (error) => {
  console.error(error.message);
  process.exitCode = 1;
});

child.on("exit", (code, signal) => {
  process.exitCode = code ?? (signal ? 1 : 0);
});

