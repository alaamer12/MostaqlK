import type {
  ExperienceLevelsResponse,
  InterestTopicsResponse,
  LessonTopicsResponse,
  PlatformsResponse,
} from "../pocketbase/generated";
import { Collections } from "../pocketbase/generated";
import type { TypedPocketBase } from "../pocketbase/generated";
import { normalizePocketBaseError } from "../errors";

export interface OnboardingOptions {
  platforms: PlatformsResponse[];
  interests: InterestTopicsResponse[];
  topics: LessonTopicsResponse[];
  levels: ExperienceLevelsResponse[];
}

export class TaxonomyRepository {
  constructor(private readonly client: TypedPocketBase) {}

  async getOnboardingOptions(): Promise<OnboardingOptions> {
    try {
      const [platforms, interests, topics, levels] = await Promise.all([
        this.client.collection(Collections.Platforms).getFullList<PlatformsResponse>({
          filter: "active = true",
          sort: "sort",
        }),
        this.client.collection(Collections.InterestTopics).getFullList<InterestTopicsResponse>({
          filter: "active = true",
          sort: "sort",
        }),
        this.client.collection(Collections.LessonTopics).getFullList<LessonTopicsResponse>({
          filter: "active = true",
          sort: "sort",
        }),
        this.client.collection(Collections.ExperienceLevels).getFullList<ExperienceLevelsResponse>({
          filter: "active = true",
          sort: "sort",
        }),
      ]);
      return { platforms, interests, topics, levels };
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }

  async listPlatforms(): Promise<PlatformsResponse[]> {
    try {
      return await this.client.collection(Collections.Platforms).getFullList<PlatformsResponse>({
        filter: "active = true",
        sort: "sort",
      });
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }
}
