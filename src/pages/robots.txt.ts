import type { APIRoute } from "astro";
import { absoluteUrl } from "../lib/metadata/seo";

export const prerender = false;

export const GET: APIRoute = () => {
  const body = [
    "User-agent: *",
    "Allow: /",
    "Disallow: /studio",
    "Disallow: /profile",
    "Disallow: /account",
    "Disallow: /onboarding",
    "Disallow: /signin",
    "Disallow: /signup",
    "Disallow: /forgot-password",
    "Disallow: /401",
    "Disallow: /403",
    "Disallow: /404",
    "Disallow: /500",
    "Disallow: /session-expired",
    "Disallow: /offline",
    "Disallow: /maintenance",
    "Disallow: /api/",
    "",
    `Sitemap: ${absoluteUrl("/sitemap.xml")}`,
    "",
  ].join("\n");
  return new Response(body, {
    headers: {
      "Content-Type": "text/plain; charset=utf-8",
      "Cache-Control": "public, max-age=3600",
    },
  });
};
