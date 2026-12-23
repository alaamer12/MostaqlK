import type {
  AppReleasesResponse,
  ExperienceLevelsResponse,
  InterestTopicsResponse,
  LearnerPreferencesResponse,
  LessonActivityResponse,
  LessonActivityStatusOptions,
  LessonChaptersResponse,
  LessonsResponse,
  LessonTopicsResponse,
  PlatformsCodeOptions,
  PlatformsResponse,
  ReleaseArtifactsKindOptions,
  ReleaseArtifactsResponse,
  TypedPocketBase,
  UsersResponse,
} from "../pocketbase/generated";

export type DataClient = TypedPocketBase;

// Vendor-neutral pagination shape owned by the domain layer. Structurally
// identical to the PocketBase `ListResult<T>` returned by the repositories,
// so adapter results assign without mapping.
export interface ListResult<T> {
  items: T[];
  page: number;
  perPage: number;
  totalItems: number;
  totalPages: number;
}

export type LessonRecord = LessonsResponse;
export type LessonActivityRecord = LessonActivityResponse;
export type LessonActivityStatus = LessonActivityStatusOptions;
export type LessonChapterRecord = LessonChaptersResponse;
export type LessonTopicRecord = LessonTopicsResponse;
export type LearnerPreferencesRecord = LearnerPreferencesResponse;
export type PlatformRecord = PlatformsResponse;
export type PlatformCode = PlatformsCodeOptions;
export type InterestTopicRecord = InterestTopicsResponse;
export type ExperienceLevelRecord = ExperienceLevelsResponse;
export type ReleaseRecord = AppReleasesResponse;
export type ReleaseArtifactRecord = ReleaseArtifactsResponse;
export type ArtifactKind = ReleaseArtifactsKindOptions;
export type UserRecord = UsersResponse;

