import { SITE_URL } from "../env/server";

export interface SeoInput {
  title: string;
  description: string;
  path: string;
  noindex?: boolean;
  ogType?: "website" | "article";
  publishedTime?: string;
  structuredData?: Record<string, unknown> | Array<Record<string, unknown>>;
}

export interface SeoOutput {
  title: string;
  description: string;
  canonical: string;
  noindex: boolean;
  ogType: "website" | "article";
  publishedTime?: string;
  structuredData?: Record<string, unknown> | Array<Record<string, unknown>>;
  ogImage: string;
}

export function absoluteUrl(path: string): string {
  return new URL(path, `${SITE_URL.replace(/\/$/, "")}/`).toString();
}

export function buildSeo(input: SeoInput): SeoOutput {
  const output: SeoOutput = {
    title: input.title,
    description: input.description,
    canonical: absoluteUrl(input.path),
    noindex: input.noindex ?? false,
    ogType: input.ogType ?? "website",
    ogImage: absoluteUrl("/opengraph-image.png"),
  };
  if (input.publishedTime) {
    output.publishedTime = input.publishedTime;
  }
  if (input.structuredData) {
    output.structuredData = input.structuredData;
  }
  return output;
}

export function serializeJsonLd(value: unknown): string {
  return JSON.stringify(value).replace(/[<>&\u2028\u2029]/g, (character) => {
    const codes: Record<string, string> = {
      "<": "\\u003c",
      ">": "\\u003e",
      "&": "\\u0026",
      "\u2028": "\\u2028",
      "\u2029": "\\u2029",
    };
    return codes[character] ?? character;
  });
}

export function organizationSchema() {
  return {
    "@context": "https://schema.org",
    "@type": "Organization",
    name: "مستقلك",
    alternateName: "MostaqlK",
    url: absoluteUrl("/"),
    logo: absoluteUrl("/images/brand/mostaqlk-mark-512.png"),
    description: "أكاديمية عربية للعمل الحر وتطبيق Windows لمتابعة فرص العمل.",
    sameAs: ["https://github.com/alaamer12/MostaqlK"],
  };
}

export function breadcrumbSchema(items: Array<{ name: string; path: string }>) {
  return {
    "@context": "https://schema.org",
    "@type": "BreadcrumbList",
    itemListElement: items.map((item, index) => ({
      "@type": "ListItem",
      position: index + 1,
      name: item.name,
      item: absoluteUrl(item.path),
    })),
  };
}

export function lessonSchema(input: {
  title: string;
  description: string;
  path: string;
  durationSec: number;
  platform: string;
  topic: string;
  publishedAt: string;
}) {
  return {
    "@context": "https://schema.org",
    "@type": "LearningResource",
    name: input.title,
    description: input.description,
    url: absoluteUrl(input.path),
    inLanguage: "ar",
    learningResourceType: "درس قصير",
    isAccessibleForFree: true,
    duration: `PT${input.durationSec}S`,
    datePublished: input.publishedAt,
    teaches: [input.platform, input.topic],
    provider: {
      "@type": "Organization",
      name: "مستقلك",
      url: absoluteUrl("/"),
    },
  };
}
