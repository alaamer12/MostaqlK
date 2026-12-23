import { readdir, readFile } from "node:fs/promises";
import path from "node:path";
import { describe, expect, it } from "vitest";

const root = path.resolve(import.meta.dirname, "../..");

async function filesUnder(directory: string): Promise<string[]> {
  const files: string[] = [];
  for (const entry of await readdir(directory, { withFileTypes: true })) {
    const fullPath = path.join(directory, entry.name);
    if (entry.isDirectory()) files.push(...await filesUnder(fullPath));
    else files.push(fullPath);
  }
  return files;
}

describe("source architecture guards", () => {
  it("keeps route pages free of styling and lower-tier primitive imports", async () => {
    const pages = (await filesUnder(path.join(root, "src", "pages"))).filter((file) => file.endsWith(".astro"));
    for (const file of pages) {
      const source = await readFile(file, "utf8");
      expect(source, file).not.toMatch(/<style\b|@use\b|var\(--|#[0-9a-fA-F]{3,8}\b|\sstyle=/);
      expect(source, file).not.toMatch(/from ["'][^"']*\/ui\/base\//);
    }
  });

  it("keeps raw color literals in the SCSS values layer", async () => {
    const styles = (await filesUnder(path.join(root, "src", "styles"))).filter((file) => file.endsWith(".scss"));
    for (const file of styles) {
      if (file.endsWith(path.join("styles", "_values.scss"))) continue;
      const source = await readFile(file, "utf8");
      expect(source, file).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
    }
  });

  it("rejects state-suffixed rendering files and runtime class-template construction", async () => {
    const sourceFiles = (await filesUnder(path.join(root, "src"))).filter((file) => /\.(?:astro|ts)$/.test(file));
    for (const file of sourceFiles) {
      expect(file).not.toMatch(/(?:State|Condition)\.astro$/);
      const source = await readFile(file, "utf8");
      expect(source, file).not.toMatch(/class=\{`[^`]*\$\{/);
      expect(source, file).not.toMatch(/data:image\//);
    }
  });

  it("keeps browser scripts processable by Astro", async () => {
    const sourceFiles = (await filesUnder(path.join(root, "src"))).filter((file) => file.endsWith(".astro"));
    for (const file of sourceFiles) {
      const source = await readFile(file, "utf8");
      for (const match of source.matchAll(/<script\b([^>]*)>/g)) {
        const attributes = match[1] ?? "";
        if (attributes.includes('type="application/ld+json"')) continue;
        expect(attributes, file).not.toMatch(/\bnonce=/);
        expect(attributes, file).not.toMatch(/\bis:inline/);
      }
    }
  });

  it("keeps generated brand assets available to public pages", async () => {
    const brandFiles = await readdir(path.join(root, "public", "images", "brand"));
    expect(brandFiles).toContain("mostaqlk-mark-512.png");
    expect(brandFiles).toContain("mostaqlk-mark-192.webp");
    expect(brandFiles).toContain("mostaqlk-logo.webp");
    expect(brandFiles).toContain("mostaqlk-og.png");
    const recovery = await readFile(path.join(root, "scripts", "recover-assets.mjs"), "utf8");
    expect(recovery).toContain("preservedRoots");
    expect(recovery).toContain("path.join(publicImagesRoot, 'brand')");
  });

  it("registers the introduced web units", async () => {
    const units = await readFile(path.join(root, "..", "..", "docs", "units", "web.md"), "utf8");
    expect(units).toContain("## Web UI");
    expect(units).toContain("`AppButton`");
    expect(units).toContain("`LessonCard`");
    expect(units).toContain("`ProgressController`");
  });

  it("keeps generated PocketBase definitions marked as generated", async () => {
    const generated = await readFile(path.join(root, "src", "lib", "pocketbase", "generated.ts"), "utf8");
    expect(generated).toContain("@generated using pocketbase-typegen");
    expect(generated).toContain("export const Collections");
  });
});
