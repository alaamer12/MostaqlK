import { createHash } from "node:crypto";
import { mkdir, mkdtemp, rm, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { execFile } from "node:child_process";
import { promisify } from "node:util";

const exec = promisify(execFile);
const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const version = "0.40.6";
const platform = process.platform === "win32" ? "windows" : process.platform === "darwin" ? "darwin" : "linux";
const arch = process.arch === "x64" ? "amd64" : process.arch === "arm64" ? "arm64" : process.arch === "arm" ? "armv7" : process.arch;
const asset = `pocketbase_${version}_${platform}_${arch}.zip`;
const releaseBase = `https://github.com/pocketbase/pocketbase/releases/download/v${version}`;
const installDir = path.join(root, "pocketbase", "bin");
const binary = path.join(installDir, process.platform === "win32" ? "pocketbase.exe" : "pocketbase");

await mkdir(installDir, { recursive: true });
const temporary = await mkdtemp(path.join(os.tmpdir(), "mostaqlk-pocketbase-"));
try {
  const checksumResponse = await fetch(`${releaseBase}/checksums.txt`);
  if (!checksumResponse.ok) throw new Error(`Checksum download failed: HTTP ${checksumResponse.status}`);
  const checksums = await checksumResponse.text();
  const line = checksums.split(/\r?\n/).find((entry) => entry.trim().endsWith(`  ${asset}`));
  if (!line) throw new Error(`No published checksum found for ${asset}`);
  const expected = line.trim().split(/\s+/)[0];
  if (!expected || !/^[a-f0-9]{64}$/.test(expected)) throw new Error("Published checksum is invalid.");

  const archiveResponse = await fetch(`${releaseBase}/${asset}`);
  if (!archiveResponse.ok) throw new Error(`Binary download failed: HTTP ${archiveResponse.status}`);
  const archive = Buffer.from(await archiveResponse.arrayBuffer());
  const actual = createHash("sha256").update(archive).digest("hex");
  if (actual !== expected) throw new Error(`Checksum mismatch for ${asset}: expected ${expected}, received ${actual}`);

  const archivePath = path.join(temporary, asset);
  await writeFile(archivePath, archive);
  if (process.platform === "win32") {
    // Use the inbox bsdtar (System32) explicitly: it reads .zip archives, while
    // a GNU tar earlier in PATH cannot. bsdtar treats drive-letter paths as
    // local files, so no --force-local is needed (and it rejects the flag).
    const systemTar = path.join(process.env.SystemRoot ?? "C:\\Windows", "System32", "tar.exe");
    await exec(systemTar, ["-xf", archivePath, "-C", installDir]);
  } else {
    await exec("unzip", ["-o", archivePath, "-d", installDir]);
  }
  const { stdout } = await exec(binary, ["--version"]);
  if (!stdout.includes(version)) throw new Error(`Installed binary did not report ${version}.`);
  console.log(`PocketBase ${version} installed at ${binary}`);
  console.log(`SHA-256 ${actual}`);
} finally {
  await rm(temporary, { recursive: true, force: true });
}
