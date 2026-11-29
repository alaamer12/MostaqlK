import { describe, expect, it } from "vitest";
import { assertCsrf, safeReturnPath } from "../../src/lib/session/session";
import { AppError } from "../../src/lib/errors";

describe("session security helpers", () => {
  it("accepts only same-origin local return paths", () => {
    expect(safeReturnPath("/watch/lesson?from=home")).toBe("/watch/lesson?from=home");
    expect(safeReturnPath("//evil.example")).toBe("/profile");
    expect(safeReturnPath("/\\evil.example")).toBe("/profile");
    expect(safeReturnPath("/%2f%2fevil.example")).toBe("/profile");
    expect(safeReturnPath("https://evil.example")).toBe("/profile");
  });

  it("rejects missing or mismatched CSRF tokens", () => {
    const token = "a".repeat(43);
    expect(() => assertCsrf(token, token)).not.toThrow();
    expect(() => assertCsrf(token, "b".repeat(43))).toThrow(AppError);
    expect(() => assertCsrf(token, null)).toThrow(AppError);
  });
});
