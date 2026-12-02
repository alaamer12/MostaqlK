import type {
  LearnerPreferencesResponse,
  LessonActivityResponse,
  LessonBookmarksResponse,
  LessonsResponse,
} from "../pocketbase/generated";
import { Collections } from "../pocketbase/generated";
import type { TypedPocketBase } from "../pocketbase/generated";
import type { OnboardingInput, ProgressInput } from "../validation/schemas";
import { AppError, normalizePocketBaseError } from "../errors";

export type ActivityWithLesson = LessonActivityResponse<{ lesson: LessonsResponse }>;
export type BookmarkWithLesson = LessonBookmarksResponse<{ lesson: LessonsResponse }>;

export class LearnerRepository {
  constructor(private readonly client: TypedPocketBase) {}

  async getPreferences(userId: string): Promise<LearnerPreferencesResponse | null> {
    try {
      return await this.client.collection(Collections.LearnerPreferences).getFirstListItem<LearnerPreferencesResponse>(
        this.client.filter("user = {:user}", { user: userId }),
      );
    } catch (error) {
      const normalized = normalizePocketBaseError(error);
      if (normalized.code === "not_found") {
        return null;
      }
      throw normalized;
    }
  }

  async savePreferences(userId: string, input: OnboardingInput): Promise<LearnerPreferencesResponse> {
    const existing = await this.getPreferences(userId);
    const data: Record<string, unknown> = {
      user: userId,
      platforms: input.platforms,
      interests: input.interests,
      topics: input.topics,
      onboardingCompletedAt: new Date().toISOString(),
    };
    if (input.level) {
      data.level = input.level;
    }

    try {
      if (existing) {
        return await this.client.collection(Collections.LearnerPreferences).update<LearnerPreferencesResponse>(
          existing.id,
          data,
        );
      }
      return await this.client.collection(Collections.LearnerPreferences).create<LearnerPreferencesResponse>(data);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async getActivity(userId: string, lessonId: string): Promise<LessonActivityResponse | null> {
    try {
      return await this.client.collection(Collections.LessonActivity).getFirstListItem<LessonActivityResponse>(
        this.client.filter("user = {:user} && lesson = {:lesson}", { user: userId, lesson: lessonId }),
      );
    } catch (error) {
      const normalized = normalizePocketBaseError(error);
      if (normalized.code === "not_found") {
        return null;
      }
      throw normalized;
    }
  }

  async upsertProgress(userId: string, input: ProgressInput): Promise<LessonActivityResponse> {
    const lesson = await this.client.collection(Collections.Lessons).getOne<LessonsResponse>(input.lessonId);
    if (lesson.status !== "published") {
      throw new AppError("forbidden", "التقدم متاح فقط للدروس المنشورة.", { status: 403 });
    }
    if (input.positionSec > lesson.durationSec) {
      throw new AppError("validation", "موضع التشغيل يتجاوز مدة الدرس.", { status: 400 });
    }

    const existing = await this.getActivity(userId, input.lessonId);
    const now = new Date().toISOString();
    const completed = input.status === "completed";
    const data = {
      user: userId,
      lesson: input.lessonId,
      status: input.status,
      positionSec: completed ? lesson.durationSec : input.status === "not_started" ? 0 : input.positionSec,
      lastViewedAt: now,
      completedAt: completed ? now : "",
    };

    try {
      if (existing) {
        return await this.client.collection(Collections.LessonActivity).update<LessonActivityResponse>(
          existing.id,
          data,
        );
      }
      return await this.client.collection(Collections.LessonActivity).create<LessonActivityResponse>(data);
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async getBookmark(userId: string, lessonId: string): Promise<LessonBookmarksResponse | null> {
    try {
      return await this.client.collection(Collections.LessonBookmarks).getFirstListItem<LessonBookmarksResponse>(
        this.client.filter("user = {:user} && lesson = {:lesson}", { user: userId, lesson: lessonId }),
      );
    } catch (error) {
      const normalized = normalizePocketBaseError(error);
      if (normalized.code === "not_found") {
        return null;
      }
      throw normalized;
    }
  }

  async toggleBookmark(userId: string, lessonId: string): Promise<{ bookmarked: boolean }> {
    const existing = await this.getBookmark(userId, lessonId);
    try {
      if (existing) {
        await this.client.collection(Collections.LessonBookmarks).delete(existing.id);
        return { bookmarked: false };
      }
      await this.client.collection(Collections.LessonBookmarks).create<LessonBookmarksResponse>({
        user: userId,
        lesson: lessonId,
      });
      return { bookmarked: true };
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async getHistory(userId: string): Promise<ActivityWithLesson[]> {
    try {
      return await this.client.collection(Collections.LessonActivity).getFullList<ActivityWithLesson>({
        filter: this.client.filter("user = {:user}", { user: userId }),
        sort: "-lastViewedAt",
        expand: "lesson",
      });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async getBookmarks(userId: string): Promise<BookmarkWithLesson[]> {
    try {
      return await this.client.collection(Collections.LessonBookmarks).getFullList<BookmarkWithLesson>({
        filter: this.client.filter("user = {:user}", { user: userId }),
        sort: "-created",
        expand: "lesson",
      });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }
}
