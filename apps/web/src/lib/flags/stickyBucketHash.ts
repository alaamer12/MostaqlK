/**
 * Deterministic sticky-bucketing hash — the TypeScript half of the shared
 * /ff golden vectors (`tests/fixtures/ff-sticky-bucket-vectors.json`).
 * Must stay byte-identical to
 * `packages/MostaqlK.Foundation/Core/FeatureFlags/StickyBucketHash.cs`:
 * SHA-256 over UTF-8 "{flagKey}|{subject}", first 8 bytes big-endian,
 * modulo 10_000.
 */

export const BUCKET_COUNT = 10_000;

/**
 * Returns the subject's sticky bucket for `flagKey` in `0..9999`.
 * Async because WebCrypto `subtle.digest` is the only SHA-256 available
 * in every runtime this code targets (browser + bun).
 */
export async function computePermille(flagKey: string, subject: string): Promise<number> {
  if (flagKey.length === 0 || subject.length === 0) {
    throw new Error("flagKey and subject must be non-empty");
  }
  const material = new TextEncoder().encode(`${flagKey}|${subject}`);
  const digest = await crypto.subtle.digest("SHA-256", material);
  const view = new DataView(digest);
  // First 8 bytes, big-endian, as an unsigned 64-bit value — modulo 2^53-safe
  // split: read two u32 halves and combine (value < 2^64; JS numbers lose
  // precision above 2^53, so compute the modulo arithmetically instead).
  const high = view.getUint32(0);
  const low = view.getUint32(4);
  // bits mod 10000 == (high*2^32 + low) mod 10000; 2^32 mod 10000 = 7296.
  return (high * 7296 + low) % BUCKET_COUNT;
}

/** True when the subject's bucket falls inside a `permille` rollout (0..10000). */
export async function isInRollout(flagKey: string, subject: string, permille: number): Promise<boolean> {
  const bounded = Math.min(permille, BUCKET_COUNT);
  return (await computePermille(flagKey, subject)) < bounded;
}
