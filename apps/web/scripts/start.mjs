import DOMPurify from "isomorphic-dompurify";
import { marked } from "marked";
import { envOr } from "./env.mjs";

const warmup = await marked.parse("# MostaqlK\n\nServer-side Markdown sanitizer warmup.", {
  async: false,
  gfm: true,
});
DOMPurify.sanitize(warmup);

const pbUrl = envOr("PB_URL", "http://127.0.0.1:8090");
const publicReadPaths = [
  "/api/health",
  "/api/collections/platforms/records?perPage=1",
  "/api/collections/interest_topics/records?perPage=1",
  "/api/collections/lesson_topics/records?perPage=1",
  "/api/collections/experience_levels/records?perPage=1",
  "/api/collections/lessons/records?perPage=1",
  "/api/collections/lesson_chapters/records?perPage=1",
  "/api/collections/app_releases/records?perPage=1",
  "/api/collections/release_artifacts/records?perPage=1",
];
await Promise.allSettled(publicReadPaths.map(async (path) => {
  const response = await fetch(`${pbUrl.replace(/\/$/, "")}${path}`, {
    signal: AbortSignal.timeout(3000),
  });
  await response.arrayBuffer();
}));

await import("../dist/server/entry.mjs");
