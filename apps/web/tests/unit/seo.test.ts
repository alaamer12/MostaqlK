import { describe, expect, it } from "vitest";
import {
  absoluteUrl,
  breadcrumbSchema,
  buildSeo,
  lessonSchema,
  serializeJsonLd,
} from "../../src/lib/metadata/seo";

describe("SEO metadata", () => {
  it("builds an absolute canonical and social image", () => {
    const seo = buildSeo({ title: "دروس العمل الحر", description: "وصف", path: "/lessons" });
    expect(seo.canonical).toBe("http://127.0.0.1:4321/lessons");
    expect(seo.ogImage).toBe("http://127.0.0.1:4321/opengraph-image.png");
    expect(seo.noindex).toBe(false);
  });

  it("preserves noindex for private routes", () => {
    expect(buildSeo({ title: "حسابي", description: "وصف", path: "/profile", noindex: true }).noindex).toBe(true);
  });

  it("escapes JSON-LD script terminators", () => {
    const serialized = serializeJsonLd({ value: "</script><script>alert(1)</script>&" });
    expect(serialized).not.toContain("</script>");
    expect(serialized).toContain("\\u003c/script\\u003e");
    expect(serialized).toContain("\\u0026");
  });

  it("builds lesson duration and breadcrumb positions", () => {
    const lesson = lessonSchema({
      title: "درس",
      description: "وصف",
      path: "/watch/test",
      durationSec: 135,
      platform: "مستقل",
      topic: "كتابة العروض",
      publishedAt: "2026-09-02T00:00:00Z",
    });
    expect(lesson.duration).toBe("PT135S");
    expect(lesson.isAccessibleForFree).toBe(true);
    const breadcrumb = breadcrumbSchema([{ name: "الرئيسية", path: "/" }, { name: "درس", path: "/watch/test" }]);
    expect(breadcrumb.itemListElement.map((item) => item.position)).toEqual([1, 2]);
  });

  it("normalizes the site URL", () => {
    expect(absoluteUrl("/about")).toBe("http://127.0.0.1:4321/about");
  });
});
