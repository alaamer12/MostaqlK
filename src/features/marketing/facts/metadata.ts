import {
  absoluteUrl,
  breadcrumbSchema,
  buildSeo,
  organizationSchema,
  type SeoOutput,
} from "../../../lib/metadata/seo";
import { downloadFaqs } from "../content/download";
import type { DownloadFact, VerifiedRelease } from "./types";

const homeTitle = "تعلم العمل الحر: دروس عملية وتطبيق Windows";
const homeDescription =
  "تعلم العمل الحر مع مستقلك: دروس قصيرة عملية في مستقل ونفذلي وأب وورك وحريف، وتطبيق Windows لرصد مشاريع مستقل.";
const aboutTitle = "عن مستقلك: أكاديمية عربية للعمل الحر";
const aboutDescription =
  "عن مستقلك: تعرّف على رسالتنا في تعليم العمل الحر، ومبادئ المحتوى، وحدود أكاديمية المنصات الأربع وتطبيق Windows.";
const downloadTitle = "تحميل تطبيق مستقلك لـ Windows x64";

function webPageSchema(name: string, description: string, path: string) {
  return {
    "@context": "https://schema.org",
    "@type": "WebPage",
    name,
    description,
    url: absoluteUrl(path),
    inLanguage: "ar",
    isPartOf: {
      "@type": "WebSite",
      name: "مستقلك",
      url: absoluteUrl("/"),
    },
  };
}

function webSiteSchema() {
  return {
    "@context": "https://schema.org",
    "@type": "WebSite",
    name: "مستقلك",
    alternateName: "MostaqlK",
    url: absoluteUrl("/"),
    inLanguage: "ar",
    publisher: organizationSchema(),
  };
}

function softwareApplicationSchema(release: VerifiedRelease) {
  return {
    "@context": "https://schema.org",
    "@type": "SoftwareApplication",
    name: "MostaqlK",
    applicationCategory: "BusinessApplication",
    operatingSystem: "Windows 10, Windows 11 (x64)",
    softwareVersion: release.version,
    downloadUrl: release.exe.url,
    url: absoluteUrl("/download"),
    inLanguage: "ar",
    description:
      "تطبيق Windows لرصد مشاريع مستقل وحفظ تفاصيلها محلياً، مع حزم portable بصيغتي EXE وZIP.",
    publisher: organizationSchema(),
  };
}

function downloadFaqSchema() {
  return {
    "@context": "https://schema.org",
    "@type": "FAQPage",
    mainEntity: downloadFaqs.map((faq) => ({
      "@type": "Question",
      name: faq.question,
      acceptedAnswer: {
        "@type": "Answer",
        text: faq.answer,
      },
    })),
  };
}

export function homeMetadata(): SeoOutput {
  return buildSeo({
    title: homeTitle,
    description: homeDescription,
    path: "/",
    structuredData: [
      organizationSchema(),
      webSiteSchema(),
      webPageSchema(homeTitle, homeDescription, "/"),
    ],
  });
}

export function aboutMetadata(): SeoOutput {
  return buildSeo({
    title: aboutTitle,
    description: aboutDescription,
    path: "/about",
    structuredData: [
      organizationSchema(),
      webPageSchema(aboutTitle, aboutDescription, "/about"),
      breadcrumbSchema([
        { name: "الرئيسية", path: "/" },
        { name: "عن مستقلك", path: "/about" },
      ]),
    ],
  });
}

export function downloadMetadata(fact: DownloadFact): SeoOutput {
  const availableDescription =
    "تحميل تطبيق مستقلك MostaqlK لـ Windows x64، مع ملفات portable وبيانات الحجم والتحقق من SHA-256.";
  const unavailableDescription =
    "تحميل تطبيق مستقلك MostaqlK لـ Windows x64. لا يتوفر سجل إصدار مكتمل حالياً؛ تعرّف على المتطلبات والتحقق من الملفات.";
  const fallbackDescription = fact.status === "ready" ? availableDescription : unavailableDescription;
  const versionedDescription =
    fact.status === "ready"
      ? `تحميل تطبيق مستقلك MostaqlK ${fact.data.version} لـ Windows x64، مع ملفات portable وبيانات الحجم والتحقق من SHA-256.`
      : unavailableDescription;
  const description = versionedDescription.length <= 160 ? versionedDescription : fallbackDescription;
  const structuredData: Record<string, unknown>[] = [
    organizationSchema(),
    webPageSchema(downloadTitle, description, "/download"),
    breadcrumbSchema([
      { name: "الرئيسية", path: "/" },
      { name: "تحميل التطبيق", path: "/download" },
    ]),
    downloadFaqSchema(),
  ];
  if (fact.status === "ready") {
    structuredData.push(softwareApplicationSchema(fact.data));
  }
  return buildSeo({
    title: downloadTitle,
    description,
    path: "/download",
    noindex: fact.status !== "ready",
    structuredData,
  });
}
