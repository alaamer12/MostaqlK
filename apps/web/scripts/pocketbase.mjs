import { spawn } from "node:child_process";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { envOr } from "./env.mjs";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const binary = path.join(root, "pocketbase", "bin", process.platform === "win32" ? "pocketbase.exe" : "pocketbase");
const args = process.argv.slice(2);
if (args.length === 0) {
  console.error("Usage: bun scripts/pocketbase.mjs <pocketbase command> [args]");
  process.exit(1);
}
const defaults = [
  `--dir=${envOr("PB_DATA_DIR", path.join(root, "pocketbase", "data", "dev"))}`,
  `--migrationsDir=${envOr("PB_MIGRATIONS_DIR", path.join(root, "pocketbase", "migrations"))}`,
  `--hooksDir=${envOr("PB_HOOKS_DIR", path.join(root, "pocketbase", "hooks"))}`,
  "--automigrate=false",
];
if (args[0] === "serve") {
  defaults.push(`--http=${envOr("PB_HTTP", "127.0.0.1:8090")}`);
}
const child = spawn(binary, [...args, ...defaults], { stdio: "inherit", windowsHide: true });
child.on("error", (error) => {
  console.error(error.message);
  process.exitCode = 1;
});
child.on("exit", (code, signal) => {
  process.exitCode = code ?? (signal ? 1 : 0);
});
