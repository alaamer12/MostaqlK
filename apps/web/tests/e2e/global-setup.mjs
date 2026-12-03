import { spawn } from "node:child_process";
import { randomBytes } from "node:crypto";
import { once } from "node:events";
import { mkdir, mkdtemp, rm, appendFile } from "node:fs/promises";
import net from "node:net";
import path from "node:path";
import { fileURLToPath } from "node:url";
import PocketBase from "pocketbase";
import { SMTPServer } from "smtp-server";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../..");
const binary = path.join(root, "pocketbase", "bin", process.platform === "win32" ? "pocketbase.exe" : "pocketbase");

function run(binaryPath, args, options = {}) {
  const child = spawn(binaryPath, args, { stdio: ["pipe", "pipe", "pipe"], windowsHide: true, ...options });
  let stdout = "";
  let stderr = "";
  child.stdout.on("data", (chunk) => { stdout += chunk.toString(); });
  child.stderr.on("data", (chunk) => { stderr += chunk.toString(); });
  child.stdin.end(options.input ?? "");
  const timer = setTimeout(() => child.kill("SIGKILL"), 60_000);
  return once(child, "exit").then(([code, signal]) => {
    clearTimeout(timer);
    if (code !== 0) throw new Error(`${path.basename(binaryPath)} exited ${code ?? signal}: ${stderr.slice(0, 2000)}`);
    return { stdout, stderr };
  });
}

async function freePort() {
  const server = net.createServer();
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  const port = server.address().port;
  await new Promise((resolve) => server.close(resolve));
  return port;
}

async function waitFor(url, child, timeoutMs = 30_000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    if (child.exitCode !== null || child.signalCode !== null) throw new Error("Test server exited before becoming ready.");
    try {
      const response = await fetch(url, { signal: AbortSignal.timeout(1000) });
      if (response.ok) return;
    } catch {}
    await new Promise((resolve) => setTimeout(resolve, 100));
  }
  throw new Error(`Timed out waiting for ${url}`);
}

function stop(child) {
  if (!child || child.exitCode !== null || child.signalCode !== null) return Promise.resolve();
  return new Promise((resolve) => {
    const timer = setTimeout(() => child.kill("SIGKILL"), 5000);
    child.once("exit", () => { clearTimeout(timer); resolve(); });
    child.kill("SIGTERM");
  });
}

export default async function globalSetup() {
  await mkdir(path.join(root, "scratch"), { recursive: true });
  const temporary = await mkdtemp(path.join(root, "scratch", "e2e-"));
  const dataDir = path.join(temporary, "pocketbase-data");
  const pbPort = await freePort();
  const webPort = await freePort();
  const smtpPort = await freePort();
  const pbUrl = `http://127.0.0.1:${pbPort}`;
  const webUrl = `http://127.0.0.1:${webPort}`;
  const smtpLog = path.join(root, "artifacts", "e2e-smtp.jsonl");
  const nonce = randomBytes(12).toString("hex");
  const superuser = { email: `e2e-superuser-${nonce}@example.test`, password: `S!${randomBytes(24).toString("base64url")}` };
  const staff = { email: "e2e-staff@example.test", password: "E2E-Staff-Password-123!", displayName: "E2E Editor" };
  const learner = { email: "e2e-learner@example.test", password: "E2E-Learner-Password-123!", displayName: "E2E Learner" };
  let pbChild = null;
  let webChild = null;
  let smtpServer = null;

  try {
    await mkdir(path.join(root, "artifacts"), { recursive: true });
    await rm(smtpLog, { force: true });
    smtpServer = new SMTPServer({
      authOptional: true,
      disabledCommands: ["AUTH", "STARTTLS"],
      onData(stream, session, callback) {
        let message = "";
        stream.on("data", (chunk) => { message += chunk.toString(); });
        stream.on("end", async () => {
          try {
            await appendFile(smtpLog, `${JSON.stringify({ envelope: session.envelope, message })}\n`, "utf8");
            callback();
          } catch (error) {
            callback(error);
          }
        });
      },
    });
    await new Promise((resolve, reject) => {
      smtpServer.once("error", reject);
      smtpServer.listen(smtpPort, "127.0.0.1", resolve);
    });
    await run(binary, ["--dir", dataDir, "--migrationsDir", path.join(root, "pocketbase", "migrations"), "--automigrate=false", "migrate", "up"]);
    await run(binary, ["--dir", dataDir, "superuser", "upsert", superuser.email, superuser.password]);
    pbChild = spawn(binary, [
      "serve", `--dir=${dataDir}`, "--migrationsDir", path.join(root, "pocketbase", "migrations"),
      "--hooksDir", path.join(root, "pocketbase", "hooks"), `--http=127.0.0.1:${pbPort}`, "--automigrate=false",
    ], { cwd: root, stdio: "ignore", windowsHide: true });
    await waitFor(`${pbUrl}/api/health`, pbChild, 60_000);

    const admin = new PocketBase(pbUrl);
    await admin.collection("_superusers").authWithPassword(superuser.email, superuser.password);
    await admin.collection("staff").create({ ...staff, passwordConfirm: staff.password });
    const staffAuth = new PocketBase(pbUrl);
    await staffAuth.collection("staff").authWithPassword(staff.email, staff.password);
    const signup = new PocketBase(pbUrl);
    await signup.collection("users").create({ ...learner, passwordConfirm: learner.password });
    const learnerAuth = await signup.collection("users").authWithPassword(learner.email, learner.password);
    if (!staffAuth.authStore.token || !learnerAuth.token) throw new Error("Disposable test account authentication failed.");

    process.env.PB_URL = pbUrl;
    process.env.PB_SUPERUSER_EMAIL = superuser.email;
    process.env.PB_SUPERUSER_PASSWORD = superuser.password;
    process.env.APP_ENV = "test";
    process.env.SITE_URL = webUrl;
    process.env.SESSION_SECRET = randomBytes(32).toString("hex");
    process.env.SESSION_COOKIE_SECURE = "false";
    process.env.SESSION_COOKIE_NAME = "mostaqlk_session";
    process.env.SMTP_HOST = "127.0.0.1";
    process.env.SMTP_PORT = String(smtpPort);
    process.env.SMTP_SECURE = "false";
    process.env.SMTP_USER = "";
    process.env.SMTP_PASSWORD = "";
    process.env.SMTP_FROM = "MostaqlK <no-reply@example.test>";
    process.env.CONTACT_RECIPIENT = "support@example.test";
    process.env.E2E_SMTP_LOG = smtpLog;
    process.env.E2E_BASE_URL = webUrl;
    process.env.HOST = "127.0.0.1";
    process.env.PORT = String(webPort);

    webChild = spawn(process.execPath, [path.join(root, "scripts", "start.mjs")], {
      cwd: root,
      env: process.env,
      stdio: "ignore",
      windowsHide: true,
    });
    await waitFor(webUrl, webChild, 60_000);
  } catch (error) {
    await stop(webChild);
    await stop(pbChild);
    if (smtpServer) await new Promise((resolve) => smtpServer.close(resolve));
    await rm(temporary, { recursive: true, force: true });
    throw error;
  }

  return async () => {
    await stop(webChild);
    await stop(pbChild);
    if (smtpServer) await new Promise((resolve) => smtpServer.close(resolve));
    await rm(temporary, { recursive: true, force: true });
  };
}
