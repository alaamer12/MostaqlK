import type { APIRoute } from "astro";
import { PB_URL } from "../../lib/env/server";

export const prerender = false;

export const GET: APIRoute = async () => {
  try {
    const response = await fetch(`${PB_URL.replace(/\/$/, "")}/api/health`, {
      signal: AbortSignal.timeout(3000),
    });
    if (!response.ok) {
      return Response.json({ status: "error", database: "unavailable" }, {
        status: 503,
        headers: { "Cache-Control": "no-store" },
      });
    }
    return Response.json(
      { status: "ok", database: "ok", timestamp: new Date().toISOString() },
      { headers: { "Cache-Control": "no-store" } },
    );
  } catch {
    return Response.json({ status: "error", database: "unavailable" }, {
      status: 503,
      headers: { "Cache-Control": "no-store" },
    });
  }
};
