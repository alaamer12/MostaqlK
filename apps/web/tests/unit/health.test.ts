import type { APIContext } from "astro";
import { afterEach, describe, expect, it, vi } from "vitest";
import { GET } from "../../src/pages/api/health";

const context = {} as APIContext;

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("health endpoint", () => {
  it("reports healthy dependencies without caching", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response("ok", { status: 200 })));
    const response = await GET(context);
    expect(response.status).toBe(200);
    expect(response.headers.get("Cache-Control")).toBe("no-store");
    expect(await response.json()).toMatchObject({ status: "ok", database: "ok" });
  });

  it("keeps dependency failures non-cacheable", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response("down", { status: 503 })));
    const response = await GET(context);
    expect(response.status).toBe(503);
    expect(response.headers.get("Cache-Control")).toBe("no-store");
    expect(await response.json()).toMatchObject({ status: "error", database: "unavailable" });
  });
});
