import type { ListResult } from "../domain/models";
import type {
  AppReleasesResponse,
  ExperienceLevelsResponse,
  InterestTopicsResponse,
  LessonChaptersResponse,
  LessonTopicsResponse,
  LessonsResponse,
  PlatformsResponse,
  ReleaseArtifactsResponse,
  StaffResponse,
  TypedPocketBase,
} from "../pocketbase/generated";
import { Collections } from "../pocketbase/generated";
import type {
  ChapterInput,
  ExperienceLevelInput,
  InterestInput,
  LessonInput,
  LessonTopicInput,
  PlatformInput,
  ReleaseArtifactInput,
  ReleaseInput,
} from "../validation/schemas";
import { AppError, normalizePocketBaseError } from "../errors";

export type StudioLesson = LessonsResponse<{
  platform: PlatformsResponse;
  interest: InterestTopicsResponse;
  topics: LessonTopicsResponse[];
  level: ExperienceLevelsResponse;
  author?: StaffResponse;
}>;

export interface StudioLessonFiles {
  poster?: File;
  mediaFile?: File;
}

export class StudioRepository {
  constructor(private readonly client: TypedPocketBase) {}

  async listLessons(options: {
    page: number;
    perPage: number;
    status?: "draft" | "published";
    search?: string;
  }): Promise<ListResult<StudioLesson>> {
    const conditions: string[] = [];
    const params: Record<string, string> = {};
    if (options.status) {
      conditions.push("status = {:status}");
      params.status = options.status;
    }
    if (options.search) {
      conditions.push("(title ~ {:search} || slug ~ {:search})");
      params.search = options.search;
    }
    try {
      return await this.client.collection(Collections.Lessons).getList<StudioLesson>(
        options.page,
        options.perPage,
        {
          filter: conditions.length > 0 ? this.client.filter(conditions.join(" && "), params) : "",
          sort: "-publishedAt,sort",
          expand: "platform,interest,topics,level,author",
        },
      );
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async getLesson(id: string): Promise<StudioLesson> {
    try {
      return await this.client.collection(Collections.Lessons).getOne<StudioLesson>(id, {
        expand: "platform,interest,topics,level,author",
      });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async saveLesson(
    id: string | null,
    input: LessonInput,
    authorId: string,
    files: StudioLessonFiles = {},
  ): Promise<StudioLesson> {
    if (input.status === "published" && !input.publishedAt) {
      throw new AppError("validation", "النشر يتطلب تاريخ نشر.", {
        status: 400,
        fieldErrors: { publishedAt: "أدخل تاريخ النشر." },
      });
    }
    if (input.mediaKind === "upload" && (!files.mediaFile || files.mediaFile.size === 0)) {
      throw new AppError("validation", "ارفع ملف الفيديو أو اختر وسيطاً خارجياً.", {
        status: 400,
        fieldErrors: { mediaFile: "ملف الفيديو مطلوب." },
      });
    }
    if (input.mediaKind === "external" && !input.mediaUrl) {
      throw new AppError("validation", "أدخل رابط فيديو HTTPS.", {
        status: 400,
        fieldErrors: { mediaUrl: "رابط HTTPS مطلوب." },
      });
    }

    const data: Record<string, unknown> = {
      title: input.title,
      seoTitle: input.seoTitle,
      headline: input.headline ?? "",
      slug: input.slug,
      summary: input.summary,
      metaDescription: input.metaDescription,
      content: input.content,
      durationSec: input.durationSec,
      status: input.status,
      platform: input.platform,
      interest: input.interest,
      topics: input.topics,
      level: input.level,
      mediaKind: input.mediaKind,
      mediaUrl: input.mediaKind === "external" ? input.mediaUrl : "",
      transcript: input.transcript ?? "",
      publishedAt: input.publishedAt ?? "",
      sort: input.sort,
    };
    if (input.mediaKind !== "upload") {
      data.mediaFile = "";
    }
    if (files.poster && files.poster.size > 0) {
      data.poster = files.poster;
    }
    if (files.mediaFile && files.mediaFile.size > 0) {
      data.mediaFile = files.mediaFile;
    }
    if (!id) {
      data.author = authorId;
    }

    try {
      if (id) {
        return await this.client.collection(Collections.Lessons).update<StudioLesson>(id, data, {
          expand: "platform,interest,topics,level,author",
        });
      }
      return await this.client.collection(Collections.Lessons).create<StudioLesson>(data, {
        expand: "platform,interest,topics,level,author",
      });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async deleteLesson(id: string): Promise<void> {
    try {
      await this.client.collection(Collections.Lessons).delete(id);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async listChapters(lessonId: string): Promise<LessonChaptersResponse[]> {
    try {
      return await this.client.collection(Collections.LessonChapters).getFullList<LessonChaptersResponse>({
        filter: this.client.filter("lesson = {:lesson}", { lesson: lessonId }),
        sort: "sort",
      });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async saveChapter(id: string | null, input: ChapterInput): Promise<LessonChaptersResponse> {
    try {
      if (id) {
        return await this.client.collection(Collections.LessonChapters).update<LessonChaptersResponse>(id, input);
      }
      return await this.client.collection(Collections.LessonChapters).create<LessonChaptersResponse>(input);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async deleteChapter(id: string): Promise<void> {
    try {
      await this.client.collection(Collections.LessonChapters).delete(id);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async listPlatforms(): Promise<PlatformsResponse[]> {
    try {
      return await this.client.collection(Collections.Platforms).getFullList<PlatformsResponse>({ sort: "sort" });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async savePlatform(id: string | null, input: PlatformInput): Promise<PlatformsResponse> {
    try {
      return id
        ? await this.client.collection(Collections.Platforms).update<PlatformsResponse>(id, input)
        : await this.client.collection(Collections.Platforms).create<PlatformsResponse>(input);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async deletePlatform(id: string): Promise<void> {
    try {
      await this.client.collection(Collections.Platforms).delete(id);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async listInterests(): Promise<InterestTopicsResponse[]> {
    try {
      return await this.client.collection(Collections.InterestTopics).getFullList<InterestTopicsResponse>({ sort: "sort" });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async saveInterest(id: string | null, input: InterestInput): Promise<InterestTopicsResponse> {
    try {
      return id
        ? await this.client.collection(Collections.InterestTopics).update<InterestTopicsResponse>(id, input)
        : await this.client.collection(Collections.InterestTopics).create<InterestTopicsResponse>(input);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async deleteInterest(id: string): Promise<void> {
    try {
      await this.client.collection(Collections.InterestTopics).delete(id);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async listTopics(): Promise<LessonTopicsResponse[]> {
    try {
      return await this.client.collection(Collections.LessonTopics).getFullList<LessonTopicsResponse>({ sort: "sort" });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async saveTopic(id: string | null, input: LessonTopicInput): Promise<LessonTopicsResponse> {
    try {
      return id
        ? await this.client.collection(Collections.LessonTopics).update<LessonTopicsResponse>(id, input)
        : await this.client.collection(Collections.LessonTopics).create<LessonTopicsResponse>(input);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async deleteTopic(id: string): Promise<void> {
    try {
      await this.client.collection(Collections.LessonTopics).delete(id);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async listLevels(): Promise<ExperienceLevelsResponse[]> {
    try {
      return await this.client.collection(Collections.ExperienceLevels).getFullList<ExperienceLevelsResponse>({ sort: "sort" });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async saveLevel(id: string | null, input: ExperienceLevelInput): Promise<ExperienceLevelsResponse> {
    try {
      return id
        ? await this.client.collection(Collections.ExperienceLevels).update<ExperienceLevelsResponse>(id, input)
        : await this.client.collection(Collections.ExperienceLevels).create<ExperienceLevelsResponse>(input);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async deleteLevel(id: string): Promise<void> {
    try {
      await this.client.collection(Collections.ExperienceLevels).delete(id);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async listReleases(): Promise<AppReleasesResponse[]> {
    try {
      return await this.client.collection(Collections.AppReleases).getFullList<AppReleasesResponse>({ sort: "-publishedAt,sort" });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async getRelease(id: string): Promise<AppReleasesResponse> {
    try {
      return await this.client.collection(Collections.AppReleases).getOne<AppReleasesResponse>(id);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async saveRelease(id: string | null, input: ReleaseInput): Promise<AppReleasesResponse> {
    if (input.status === "published" && !input.publishedAt) {
      throw new AppError("validation", "النشر يتطلب تاريخ نشر.", {
        status: 400,
        fieldErrors: { publishedAt: "أدخل تاريخ النشر." },
      });
    }
    try {
      return id
        ? await this.client.collection(Collections.AppReleases).update<AppReleasesResponse>(id, input)
        : await this.client.collection(Collections.AppReleases).create<AppReleasesResponse>(input);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async deleteRelease(id: string): Promise<void> {
    try {
      await this.client.collection(Collections.AppReleases).delete(id);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async listArtifacts(releaseId: string): Promise<ReleaseArtifactsResponse[]> {
    try {
      return await this.client.collection(Collections.ReleaseArtifacts).getFullList<ReleaseArtifactsResponse>({
        filter: this.client.filter("release = {:release}", { release: releaseId }),
        sort: "sort",
      });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async saveArtifact(id: string | null, input: ReleaseArtifactInput): Promise<ReleaseArtifactsResponse> {
    try {
      return id
        ? await this.client.collection(Collections.ReleaseArtifacts).update<ReleaseArtifactsResponse>(id, input)
        : await this.client.collection(Collections.ReleaseArtifacts).create<ReleaseArtifactsResponse>(input);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async deleteArtifact(id: string): Promise<void> {
    try {
      await this.client.collection(Collections.ReleaseArtifacts).delete(id);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }
}
