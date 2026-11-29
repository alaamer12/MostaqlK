import type { PlatformsCodeOptions, ReleaseArtifactsKindOptions } from "../../../lib/pocketbase/generated";
import type { LessonCatalogItem } from "../../../lib/repositories/lesson.repository";

export type DataBranch<T> =
  | { status: "ready"; data: T }
  | { status: "empty"; messageAr: string }
  | { status: "error"; messageAr: string };

export interface PlatformSummary {
  code: PlatformsCodeOptions;
  nameAr: string;
  slug: string;
  descriptionAr: string;
}

export interface LessonPreviewData {
  items: LessonCatalogItem[];
  totalItems: number;
}

export interface ReleaseSummary {
  version: string;
  publishedAt: string;
}

export interface HomeFact {
  platforms: DataBranch<PlatformSummary[]>;
  lessons: DataBranch<LessonPreviewData>;
  release: DataBranch<ReleaseSummary>;
}

export interface AboutFact {
  platforms: DataBranch<PlatformSummary[]>;
}

export interface VerifiedArtifact {
  kind: ReleaseArtifactsKindOptions;
  fileName: string;
  url: string;
  sizeBytes: number;
  sha256: string;
}

export interface VerifiedRelease {
  version: string;
  slug: string;
  publishedAt: string;
  notesAr: string;
  exe: VerifiedArtifact;
  zip: VerifiedArtifact;
}

export type DownloadFact = DataBranch<VerifiedRelease>;
