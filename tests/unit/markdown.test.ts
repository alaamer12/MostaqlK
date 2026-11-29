import { describe, expect, it } from "vitest";
import { renderMarkdown } from "../../src/lib/content/markdown";

describe("renderMarkdown", () => {
  it("removes the first H1 by default and keeps safe heading structure", async () => {
    const html = await renderMarkdown("# عنوان الدرس\n\n## قسم عملي\n\nنص **واضح**.");
    expect(html).not.toContain("<h1");
    expect(html).toContain("<h2>قسم عملي</h2>");
    expect(html).toContain("<strong>واضح</strong>");
  });

  it("strips scripts, event handlers, unsafe URLs, frames, and inline styles", async () => {
    const html = await renderMarkdown(
      '<script>alert(1)</script><img src="x" onerror="alert(2)"><iframe src="https://example.test"></iframe><a href="javascript:alert(3)">رابط</a><p style="color:red">نص</p>',
    );
    expect(html).not.toContain("<script");
    expect(html).not.toContain("onerror");
    expect(html).not.toContain("<iframe");
    expect(html).not.toContain("javascript:");
    expect(html).not.toContain("style=");
  });

  it("keeps safe HTTPS links and local images", async () => {
    const html = await renderMarkdown('[مرجع](https://example.test)\n\n![صورة](/images/lessons/lesson-presenter-at-laptop-840.webp)');
    expect(html).toContain('href="https://example.test"');
    expect(html).toContain('src="/images/lessons/lesson-presenter-at-laptop-840.webp"');
  });
});
