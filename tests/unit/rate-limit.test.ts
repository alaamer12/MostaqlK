import { afterEach, describe, expect, it, vi } from "vitest";
import { consumeRateLimit } from "../../src/lib/security/rate-limit";

describe("rate limiting", () => {
  afterEach(() => vi.useRealTimers());

  it("allows the configured number and blocks until the window resets", () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-11-28T00:00:00Z"));
    expect(consumeRateLimit("test-bucket", 2, 1000).allowed).toBe(true);
    expect(consumeRateLimit("test-bucket", 2, 1000).allowed).toBe(true);
    expect(consumeRateLimit("test-bucket", 2, 1000)).toEqual({ allowed: false, retryAfterSec: 1 });
    vi.advanceTimersByTime(1000);
    expect(consumeRateLimit("test-bucket", 2, 1000).allowed).toBe(true);
  });
});
