import { describe, expect, it } from "vitest";
import { formatDuration } from "../../src/lib/repositories/lesson.repository";

describe("formatDuration", () => {
  it("formats canonical lesson durations without rounding away seconds", () => {
    expect(formatDuration(135)).toBe("2:15");
    expect(formatDuration(190)).toBe("3:10");
    expect(formatDuration(45)).toBe("0:45");
  });
});
