import { marked } from "marked";
import DOMPurify from "isomorphic-dompurify";

const allowedTags = [
  "p", "br", "hr", "strong", "em", "del", "s",
  "h2", "h3", "h4", "h5", "h6",
  "ul", "ol", "li", "blockquote", "pre", "code",
  "a", "img", "table", "thead", "tbody", "tr", "th", "td",
];

export async function renderMarkdown(
  markdown: string,
  options: { stripFirstH1?: boolean } = {},
): Promise<string> {
  const source = options.stripFirstH1 === false
    ? markdown
    : markdown.replace(/^\uFEFF?#\s+.+?(?:\r?\n|$)/, "");
  const html = await marked.parse(source, {
    async: false,
    gfm: true,
    breaks: false,
  });
  return DOMPurify.sanitize(html, {
    ALLOWED_TAGS: allowedTags,
    ALLOWED_ATTR: ["href", "title", "alt", "src", "width", "height", "loading"],
    ALLOWED_URI_REGEXP: /^(?:(?:https?:\/\/|\/|#))/i,
    FORBID_TAGS: ["style", "script", "iframe", "object", "embed", "form", "input", "button", "textarea", "select", "option", "link", "meta", "base"],
    FORBID_ATTR: ["style", "id", "class"],
  });
}
