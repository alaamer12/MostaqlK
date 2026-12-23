import type { ListResult } from "../domain/models";
import type {
  ExperienceLevelsResponse,
  InterestTopicsResponse,
  LessonChaptersResponse,
  LessonTopicsResponse,
  LessonsResponse,
  PlatformsResponse,
  StaffResponse,
} from "../pocketbase/generated";
import { Collections } from "../pocketbase/generated";
import type { TypedPocketBase } from "../pocketbase/generated";
import { normalizePocketBaseError } from "../errors";

export type LessonExpanded = LessonsResponse<{
  platform: PlatformsResponse;
  interest: InterestTopicsResponse;
  topics: LessonTopicsResponse[];
  level: ExperienceLevelsResponse;
  author?: StaffResponse;
}>;

export interface LessonQuery {
  page: number;
  perPage: number;
  platformSlug?: string;
  topicSlug?: string;
  levelCode?: string;
  search?: string;
  sort: "recommended" | "newest" | "shortest";
}

export interface LessonCatalogItem {
  id: string;
  slug: string;
  title: string;
  summary: string;
  durationSec: number;
  platformCode: string;
  platformNameAr: string;
  topicNamesAr: string[];
  levelNameAr: string;
}

const sortMap: Record<LessonQuery["sort"], string> = {
  recommended: "sort,publishedAt",
  newest: "-publishedAt,sort",
  shortest: "durationSec,sort",
};

export function toCatalogItem(lesson: LessonExpanded): LessonCatalogItem {
  return {
    id: lesson.id,
    slug: lesson.slug,
    title: lesson.title,
    summary: lesson.summary,
    durationSec: lesson.durationSec,
    platformCode: lesson.expand.platform.code,
    platformNameAr: lesson.expand.platform.nameAr,
    topicNamesAr: lesson.expand.topics.map((topic) => topic.nameAr),
    levelNameAr: lesson.expand.level.nameAr,
  };
}

export function formatDuration(totalSeconds: number): string {
  const minutes = Math.floor(totalSeconds / 60);
  const seconds = totalSeconds % 60;
  return minutes > 0
    ? `${minutes}:${String(seconds).padStart(2, "0")}`
    : `0:${String(seconds).padStart(2, "0")}`;
}

export class LessonRepository {
  constructor(private readonly client: TypedPocketBase) {}

  async list(query: LessonQuery): Promise<ListResult<LessonExpanded>> {
    const conditions = ["status = 'published'"];
    const params: Record<string, string> = {};
    if (query.platformSlug) {
      conditions.push("platform.slug = {:platform}");
      params.platform = query.platformSlug;
    }
    if (query.topicSlug) {
      conditions.push("topics.slug = {:topic}");
      params.topic = query.topicSlug;
    }
    if (query.levelCode) {
      conditions.push("level.code = {:level}");
      params.level = query.levelCode;
    }
    if (query.search) {
      conditions.push("(title ~ {:search} || summary ~ {:search} || content ~ {:search})");
      params.search = query.search;
    }

    try {
      return await this.client.collection(Collections.Lessons).getList<LessonExpanded>(
        query.page,
        query.perPage,
        {
          filter: this.client.filter(conditions.join(" && "), params),
          sort: sortMap[query.sort],
          expand: "platform,interest,topics,level,author",
        },
      );
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async getBySlug(slug: string): Promise<LessonExpanded> {
    try {
      return await this.client.collection(Collections.Lessons).getFirstListItem<LessonExpanded>(
        this.client.filter("slug = {:slug} && status = 'published'", { slug }),
        { expand: "platform,interest,topics,level,author" },
      );
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async getPublishedById(id: string): Promise<LessonsResponse> {
    try {
      return await this.client.collection(Collections.Lessons).getOne<LessonsResponse>(id);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async getChapters(lessonId: string): Promise<Array<{
    id: string;
    title: string;
    body: string;
    startSec: number;
    sort: number;
  }>> {
    try {
      const chapters = await this.client.collection(Collections.LessonChapters).getFullList<LessonChaptersResponse>({
        filter: this.client.filter("lesson = {:lesson}", { lesson: lessonId }),
        sort: "sort",
      });
      return chapters.map(({ id, title, body, startSec, sort }) => ({
        id,
        title,
        body,
        startSec,
        sort,
      }));
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }
}
