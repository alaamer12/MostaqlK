import type { ListResult } from "pocketbase";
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
export type { ListResult };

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

