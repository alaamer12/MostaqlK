import type { APIRoute } from "astro";
import { absoluteUrl } from "../lib/metadata/seo";
import { createPocketBaseClient } from "../lib/pocketbase/client";
import { Collections, type LessonsResponse } from "../lib/pocketbase/generated";

export const prerender = false;

function escapeXml(value: string): string {
  return value.replace(/[<>&"']/g, (character) => ({
    "<": "&lt;",
    ">": "&gt;",
    "&": "&amp;",
    '"': "&quot;",
    "'": "&apos;",
  })[character] ?? character);
}

export const GET: APIRoute = async () => {
  const staticRoutes = [
    { path: "/", priority: "1.0" },
    { path: "/lessons", priority: "0.9" },
    { path: "/download", priority: "0.9" },
    { path: "/about", priority: "0.7" },
    { path: "/contact", priority: "0.7" },
    { path: "/faq", priority: "0.7" },
    { path: "/privacy", priority: "0.3" },
    { path: "/terms", priority: "0.3" },
    { path: "/cookies", priority: "0.3" },
  ];

  try {
    const client = createPocketBaseClient();
    const lessons = await client.collection(Collections.Lessons).getFullList<LessonsResponse>({
      filter: "status = 'published'",
      sort: "sort",
    });
    const entries = [
      ...staticRoutes.map((route) => `<url><loc>${escapeXml(absoluteUrl(route.path))}</loc><priority>${route.priority}</priority></url>`),
      ...lessons.map((lesson) => `<url><loc>${escapeXml(absoluteUrl(`/watch/${lesson.slug}`))}</loc>${lesson.publishedAt ? `<lastmod>${escapeXml(lesson.publishedAt)}</lastmod>` : ""}<priority>0.8</priority></url>`),
    ];
    const xml = `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">${entries.join("")}</urlset>`;
    return new Response(xml, {
      headers: {
        "Content-Type": "application/xml; charset=utf-8",
        "Cache-Control": "public, max-age=300",
      },
    });
  } catch {
    return new Response("Sitemap temporarily unavailable", {
      status: 503,
      headers: { "Cache-Control": "no-store" },
    });
  }
};
