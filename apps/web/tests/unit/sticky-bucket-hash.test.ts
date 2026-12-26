import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import { BUCKET_COUNT, computePermille, isInRollout } from "../../src/lib/flags/stickyBucketHash";

interface VectorFile {
  algorithm: string;
  material: string;
  vectors: { flagKey: string; subject: string; permille: number }[];
}

const vectorsPath = resolve(__dirname, "../../../../tests/fixtures/ff-sticky-bucket-vectors.json");
const vectors = JSON.parse(readFileSync(vectorsPath, "utf8")) as VectorFile;

describe("stickyBucketHash golden vectors", () => {
  it("pins the shared C#/TS formula metadata", () => {
    expect(vectors.algorithm).toBe("sha256-first8-be-mod-10000");
    expect(vectors.material).toBe("{flagKey}|{subject}");
    expect(vectors.vectors.length).toBeGreaterThanOrEqual(10);
  });

  it.each(vectors.vectors.map((v, i) => [i, v] as const))(
    "vector %i: %s|%s -> %d",
    async (_index, vector) => {
      const permille = await computePermille(vector.flagKey, vector.subject);
      expect(permille).toBe(vector.permille);
      expect(permille).toBeGreaterThanOrEqual(0);
      expect(permille).toBeLessThan(BUCKET_COUNT);
    },
  );

  it("isInRollout is monotonic in permille", async () => {
    const flagKey = vectors.vectors[0]!.flagKey;
    const subject = vectors.vectors[0]!.subject;
    const permille = vectors.vectors[0]!.permille;
    expect(await isInRollout(flagKey, subject, permille)).toBe(false);
    expect(await isInRollout(flagKey, subject, permille + 1)).toBe(true);
    expect(await isInRollout(flagKey, subject, BUCKET_COUNT)).toBe(true);
    expect(await isInRollout(flagKey, subject, 0)).toBe(false);
  });

  it("rejects empty inputs", async () => {
    await expect(computePermille("", "s")).rejects.toThrow();
    await expect(computePermille("k", "")).rejects.toThrow();
  });
});
