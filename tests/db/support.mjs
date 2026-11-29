import { spawn } from "node:child_process";
import { once } from "node:events";
import { access, rm } from "node:fs/promises";
import net from "node:net";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { Database } from "bun:sqlite";

export class ContractError extends Error {
  constructor(message) {
    super(message);
    this.name = "ContractError";
    this.safeMessage = message;
  }
}

export class StopHarness extends Error {
  constructor() {
    super("Harness stopped after a failed assertion.");
    this.name = "StopHarness";
  }
}

export function expect(condition, message) {
  if (!condition) {
    throw new ContractError(message);
  }
}

export function expectEqual(actual, expected, label) {
  if (!Object.is(actual, expected)) {
    throw new ContractError(`${label}: expected ${expected}, received ${actual}.`);
  }
}

function safeFailure(error) {
  if (error instanceof ContractError) {
    return { type: error.name, message: error.safeMessage };
  }
  if (error && typeof error === "object" && "status" in error) {
    const message = error.response?.message;
    const data = error.response?.data;
    const fieldErrors = {};
    if (data && typeof data === "object" && !Array.isArray(data)) {
      for (const [field, value] of Object.entries(data)) {
        if (typeof value === "string") fieldErrors[field] = value;
      }
    }
    return {
      type: error.name || "ClientResponseError",
      httpStatus: error.status,
      ...(typeof message === "string" ? { message } : {}),
      ...(Object.keys(fieldErrors).length > 0 ? { fieldErrors } : {}),
    };
  }
  return { type: error?.name || "Error", ...(typeof error?.message === "string" ? { message: error.message } : {}) };
}

export function createHarness() {
  const assertions = [];
  const groups = new Map();
  let failure = null;
  const startedAt = new Date().toISOString();
  const startedAtMs = performance.now();

  function groupResult(group, status) {
    const current = groups.get(group) || { group, passed: 0, failed: 0, durationMs: 0 };
    current[status === "pass" ? "passed" : "failed"] += 1;
    groups.set(group, current);
  }

  async function check(group, name, operation, counts = undefined) {
    const operationStartedAt = performance.now();
    try {
      const value = await operation();
      const durationMs = Math.round((performance.now() - operationStartedAt) * 1000) / 1000;
      const entry = { group, name, status: "pass", durationMs };
      if (counts !== undefined) {
        entry.counts = counts;
      }
      assertions.push(entry);
      groupResult(group, "pass");
      return value;
    } catch (error) {
      const durationMs = Math.round((performance.now() - operationStartedAt) * 1000) / 1000;
      const safe = safeFailure(error);
      assertions.push({ group, name, status: "fail", durationMs, error: safe });
      groupResult(group, "fail");
      failure = { group, name, ...safe };
      throw new StopHarness();
    }
  }

  async function denied(group, name, operation, allowedStatuses = [400, 403, 404]) {
    return check(group, name, async () => {
      try {
        await operation();
      } catch (error) {
        const status = error?.status;
        if (allowedStatuses.includes(status)) {
          return;
        }
        throw new ContractError(
          `Expected HTTP ${allowedStatuses.join("/")}, received ${status ?? "a non-HTTP error"}.`,
        );
      }
      throw new ContractError(`Expected HTTP ${allowedStatuses.join("/")}, but the operation succeeded.`);
    });
  }

  function recordUnhandled(error) {
    if (failure) {
      return;
    }
    const safe = safeFailure(error);
    assertions.push({ group: "harness", name: "unexpected failure", status: "fail", durationMs: 0, error: safe });
    groupResult("harness", "fail");
    failure = { group: "harness", name: "unexpected failure", ...safe };
  }

  function snapshot() {
    const finishedAtMs = performance.now();
    const passed = assertions.filter((entry) => entry.status === "pass").length;
    const failed = assertions.filter((entry) => entry.status === "fail").length;
    return {
      assertions,
      groups: [...groups.values()],
      summary: {
        status: failed === 0 ? "pass" : "fail",
        total: assertions.length,
        passed,
        failed,
        durationMs: Math.round((finishedAtMs - startedAtMs) * 1000) / 1000,
      },
      startedAt,
      finishedAt: new Date().toISOString(),
      failure,
    };
  }

  return { check, denied, recordUnhandled, snapshot };
}

export async function getFreePort() {
  const server = net.createServer();
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  const address = server.address();
  const port = address.port;
  await new Promise((resolve, reject) => server.close((error) => (error ? reject(error) : resolve())));
  return port;
}

export async function isPortAvailable(port) {
  const server = net.createServer();
  try {
    server.listen(port, "127.0.0.1");
    await once(server, "listening");
    return true;
  } catch {
    return false;
  } finally {
    if (server.listening) {
      await new Promise((resolve) => server.close(resolve));
    }
  }
}

export async function waitForHealth(baseUrl, child, timeoutMs = 30000) {
  const deadline = performance.now() + timeoutMs;
  let lastError = "health endpoint did not return a successful response";
  while (performance.now() < deadline) {
    if (child.exitCode !== null || child.signalCode !== null) {
      throw new ContractError(`PocketBase exited before becoming healthy (code ${child.exitCode}, signal ${child.signalCode}).`);
    }
    try {
      const response = await fetch(`${baseUrl}/api/health`, { signal: AbortSignal.timeout(1000) });
      if (response.ok) {
        return;
      }
      lastError = `health endpoint returned HTTP ${response.status}`;
    } catch (error) {
      lastError = error?.name === "TimeoutError" ? "health request timed out" : "health endpoint was not reachable";
    }
    await delay(100);
  }
  throw new ContractError(`PocketBase health check exceeded ${timeoutMs}ms: ${lastError}.`);
}

export async function launchServer({ binary, dataDir, migrationsDir, hooksDir, port, projectRoot }) {
  const child = spawn(
    binary,
    [
      "serve",
      `--dir=${dataDir}`,
      `--migrationsDir=${migrationsDir}`,
      `--hooksDir=${hooksDir}`,
      `--http=127.0.0.1:${port}`,
      "--automigrate=false",
    ],
    { cwd: projectRoot, stdio: "ignore", windowsHide: true },
  );
  await new Promise((resolve, reject) => {
    child.once("spawn", resolve);
    child.once("error", reject);
  });
  return child;
}

export async function stopServer(child) {
  if (!child) {
    return { stopped: true, forced: false, wasRunning: false };
  }
  if (child.exitCode !== null || child.signalCode !== null) {
    return { stopped: true, forced: false, wasRunning: true };
  }

  let forced = false;
  await new Promise((resolve) => {
    let finished = false;
    const finish = () => {
      if (finished) return;
      finished = true;
      clearTimeout(timer);
      resolve();
    };
    const timer = setTimeout(() => {
      forced = true;
      child.kill("SIGKILL");
    }, 5000);
    child.once("exit", finish);
    child.once("error", finish);
    child.kill("SIGTERM");
  });
  return { stopped: true, forced, wasRunning: true };
}

export async function runCli({ binary, args, input = undefined, timeoutMs = 60000 }) {
  const startedAt = performance.now();
  const child = spawn(binary, args, { stdio: ["pipe", "pipe", "pipe"], windowsHide: true });
  let stdout = "";
  let stderr = "";
  const capture = (holder, key, chunk) => {
    const text = chunk.toString();
    if (holder[key].length < 65536) {
      holder[key] += text.slice(0, 65536 - holder[key].length);
    }
  };
  const output = { stdout, stderr };
  child.stdout.on("data", (chunk) => capture(output, "stdout", chunk));
  child.stderr.on("data", (chunk) => capture(output, "stderr", chunk));
  child.stdin.on("error", () => {});
  child.stdin.end(input ?? "");

  const timeout = setTimeout(() => child.kill("SIGKILL"), timeoutMs);
  let result;
  try {
    const [code, signal] = await once(child, "exit");
    result = { exitCode: code, signal };
  } finally {
    clearTimeout(timeout);
  }
  const durationMs = Math.round((performance.now() - startedAt) * 1000) / 1000;
  if (result.exitCode !== 0) {
    throw new ContractError(
      `PocketBase CLI exited with code ${result.exitCode ?? "null"} and signal ${result.signal ?? "none"}.`,
    );
  }
  return { stdout: output.stdout, stderr: output.stderr, exitCode: result.exitCode, durationMs };
}

export function oneLine(value) {
  return value.trim().replace(/\s+/g, " ");
}

export async function removeTemporaryDirectory(tempDir) {
  await rm(tempDir, { recursive: true, force: true });
  try {
    await access(tempDir);
    return false;
  } catch {
    return true;
  }
}

export function readDatabaseCounts(dataDir) {
  const database = new Database(path.join(dataDir, "data.db"), { readonly: true, create: false });
  try {
    const scalar = (sql) => database.query(sql).get().count;
    return {
      lessons: scalar("SELECT COUNT(*) AS count FROM lessons"),
      chapters: scalar("SELECT COUNT(*) AS count FROM lesson_chapters"),
      migrations: scalar("SELECT COUNT(*) AS count FROM _migrations"),
    };
  } finally {
    database.close();
  }
}

export function assertNoSecrets(serialized, secrets) {
  const material = secrets.filter((value) => typeof value === "string" && value.length > 0);
  for (const secret of material) {
    if (serialized.includes(secret)) {
      throw new ContractError("Report serialization contained credential or token material.");
    }
  }
}
