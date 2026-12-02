import type { ListResult } from "pocketbase";
import type { TypedPocketBase } from "../../../lib/pocketbase/generated";
import type { OnboardingOptions } from "../../../lib/repositories/taxonomy.repository";
import { TaxonomyRepository } from "../../../lib/repositories/taxonomy.repository";
import type {
  LessonCatalogItem,
  LessonExpanded,
  LessonQuery,
} from "../../../lib/repositories/lesson.repository";
import { LessonRepository, toCatalogItem } from "../../../lib/repositories/lesson.repository";
import { AppError, normalizePocketBaseError } from "../../../lib/errors";
import { isPlatformCode } from "../lib/presentation";

const perPage = 6;
const sorts = ["recommended", "newest", "shortest"] as const;
const levels = ["beginner", "developing", "professional"] as const;
const slugPattern = /^[a-z0-9-]{3,100}$/;

export interface NormalizedCatalogQuery {
  search: string;
  platformSlug?: string;
  topicSlug?: string;
  levelCode?: string;
  sort: LessonQuery["sort"];
  page: number;
  perPage: number;
}

export interface CatalogActiveFilter {
  key: "search" | "platform" | "topic" | "level" | "sort" | "page";
  label: string;
  removeHref: string;
}

export interface CatalogFactSuccess {
  branch: "success";
  query: NormalizedCatalogQuery;
  result: ListResult<LessonExpanded>;
  items: LessonCatalogItem[];
  taxonomy: OnboardingOptions | null;
  partial: boolean;
  notes: string[];
  activeFilters: CatalogActiveFilter[];
}

export interface CatalogFactError {
  branch: "error";
  message: string;
  retryPath: string;
}

export type CatalogFact = CatalogFactSuccess | CatalogFactError;

const sortLabels: Record<LessonQuery["sort"], string> = {
  recommended: "الترتيب المقترح",
  newest: "الأحدث أولاً",
  shortest: "الأقصر مدة",
};

export function catalogQueryParams(query: NormalizedCatalogQuery): Record<string, string> {
  const params = new URLSearchParams();
  if (query.search) params.set("search", query.search);
  if (query.platformSlug) params.set("platform", query.platformSlug);
  if (query.topicSlug) params.set("topic", query.topicSlug);
  if (query.levelCode) params.set("level", query.levelCode);
  if (query.sort !== "recommended") params.set("sort", query.sort);
  if (query.page > 1) params.set("page", String(query.page));
  return Object.fromEntries(params.entries());
}

export function catalogHasFilters(query: NormalizedCatalogQuery): boolean {
  return Boolean(
    query.search
    || query.platformSlug
    || query.topicSlug
    || query.levelCode
    || query.sort !== "recommended"
    || query.page > 1,
  );
}

function catalogHref(
  query: NormalizedCatalogQuery,
  omit?: CatalogActiveFilter["key"],
): string {
  const params = new URLSearchParams(catalogQueryParams(query));
  if (omit === "page") params.delete("page");
  else if (omit) params.delete(omit === "platform" ? "platform" : omit === "topic" ? "topic" : omit === "level" ? "level" : omit);
  const search = params.toString();
  return search ? `/lessons?${search}` : "/lessons";
}

function activeFilters(
  query: NormalizedCatalogQuery,
  taxonomy: OnboardingOptions | null,
): CatalogActiveFilter[] {
  const filters: CatalogActiveFilter[] = [];
  if (query.search) {
    filters.push({ key: "search", label: `بحث: ${query.search}`, removeHref: catalogHref(query, "search") });
  }
  if (query.platformSlug) {
    const name = taxonomy?.platforms.find((platform) => platform.slug === query.platformSlug)?.nameAr;
    filters.push({ key: "platform", label: `المنصة: ${name ?? query.platformSlug}`, removeHref: catalogHref(query, "platform") });
  }
  if (query.topicSlug) {
    const name = taxonomy?.topics.find((topic) => topic.slug === query.topicSlug)?.nameAr;
    filters.push({ key: "topic", label: `الموضوع: ${name ?? query.topicSlug}`, removeHref: catalogHref(query, "topic") });
  }
  if (query.levelCode) {
    const name = taxonomy?.levels.find((level) => level.code === query.levelCode)?.nameAr;
    filters.push({ key: "level", label: `المستوى: ${name ?? query.levelCode}`, removeHref: catalogHref(query, "level") });
  }
  if (query.sort !== "recommended") {
    filters.push({ key: "sort", label: `الترتيب: ${sortLabels[query.sort]}`, removeHref: catalogHref(query, "sort") });
  }
  if (query.page > 1) {
    filters.push({ key: "page", label: `صفحة ${query.page}`, removeHref: catalogHref(query, "page") });
  }
  return filters;
}

function normalizedQuery(
  url: URL,
  taxonomy: OnboardingOptions | null,
  notes: string[],
): NormalizedCatalogQuery {
  const rawSearch = (url.searchParams.get("search") ?? "").trim();
  const rawPlatform = url.searchParams.get("platform") ?? "";
  const rawTopic = url.searchParams.get("topic") ?? "";
  const rawLevel = url.searchParams.get("level") ?? "";
  const rawSort = url.searchParams.get("sort") ?? "recommended";
  const rawPage = url.searchParams.get("page");

  const query: NormalizedCatalogQuery = {
    search: "",
    sort: "recommended",
    page: 1,
    perPage,
  };

  if (rawSearch) {
    if (rawSearch.length <= 100 && !/[\u0000-\u001f\u007f]/.test(rawSearch)) {
      query.search = rawSearch;
    } else {
      notes.push("تم تجاهل نص البحث لأنه يتجاوز الحد المسموح أو يحتوي محارف غير صالحة.");
    }
  }

  if (rawPlatform) {
    if (isPlatformCode(rawPlatform) && (!taxonomy || taxonomy.platforms.some((platform) => platform.slug === rawPlatform))) {
      query.platformSlug = rawPlatform;
    } else {
      notes.push("تم تجاهل قيمة المنصة لأنها غير معتمدة أو غير متاحة.");
    }
  }

  if (rawTopic) {
    if (taxonomy && slugPattern.test(rawTopic) && taxonomy.topics.some((topic) => topic.slug === rawTopic)) {
      query.topicSlug = rawTopic;
    } else {
      notes.push("تم تجاهل موضوع التصفية لأنه غير موجود أو تعذر التحقق منه.");
    }
  }

  if (rawLevel) {
    if ((levels as readonly string[]).includes(rawLevel) && (!taxonomy || taxonomy.levels.some((level) => level.code === rawLevel))) {
      query.levelCode = rawLevel;
    } else {
      notes.push("تم تجاهل مستوى الخبرة لأنه غير معتمد أو غير متاح.");
    }
  }

  if ((sorts as readonly string[]).includes(rawSort)) {
    query.sort = rawSort as LessonQuery["sort"];
  } else if (rawSort) {
    notes.push("تم تجاهل طريقة الترتيب غير الصالحة واستُخدم الترتيب المقترح.");
  }

  if (rawPage) {
    if (/^\d+$/.test(rawPage)) {
      const page = Number(rawPage);
      if (Number.isSafeInteger(page) && page >= 1 && page <= 10_000) {
        query.page = page;
      } else {
        notes.push("تم تجاهل رقم الصفحة غير الصالح وتمت العودة إلى الصفحة الأولى.");
      }
    } else {
      notes.push("تم تجاهل رقم الصفحة غير الصالح وتمت العودة إلى الصفحة الأولى.");
    }
  }

  return query;
}

export async function getCatalogFact(client: TypedPocketBase, url: URL): Promise<CatalogFact> {
  const notes: string[] = [];
  let taxonomy: OnboardingOptions | null = null;
  let partial = false;

  try {
    taxonomy = await new TaxonomyRepository(client).getOnboardingOptions();
    if (!taxonomy.platforms.length || !taxonomy.topics.length || !taxonomy.levels.length) {
      partial = true;
      notes.push("بعض خيارات التصفية غير مكتملة حالياً؛ تبقى نتائج البحث المتاحة قابلة للاستخدام.");
    }
  } catch {
    partial = true;
    notes.push("تعذر تحميل بعض خيارات التصفية. يمكنك استخدام البحث والترتيب، ثم إعادة المحاولة لاحقاً.");
  }

  const query = normalizedQuery(url, taxonomy, notes);
  const repository = new LessonRepository(client);
  let result: ListResult<LessonExpanded>;

  try {
    result = await repository.list(query);
  } catch (error) {
    const normalized = normalizePocketBaseError(error);
    return {
      branch: "error",
      message: normalized instanceof AppError ? normalized.message : "تعذر تحميل دروس العمل الحر الآن.",
      retryPath: `${url.pathname}${url.search}`,
    };
  }

  if (result.totalPages > 0 && query.page > result.totalPages) {
    query.page = result.totalPages;
    notes.push(`الصفحة المطلوبة غير موجودة؛ تم عرض الصفحة ${result.totalPages} بدلاً منها.`);
    try {
      result = await repository.list(query);
    } catch (error) {
      const normalized = normalizePocketBaseError(error);
      return {
        branch: "error",
        message: normalized instanceof AppError ? normalized.message : "تعذر تحديث نتائج الدروس الآن.",
        retryPath: `${url.pathname}${url.search}`,
      };
    }
  }

  return {
    branch: "success",
    query,
    result,
    items: result.items.map(toCatalogItem),
    taxonomy,
    partial,
    notes,
    activeFilters: activeFilters(query, taxonomy),
  };
}
