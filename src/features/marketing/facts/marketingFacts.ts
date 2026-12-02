import { AppError } from "../../../lib/errors";
import type { TypedPocketBase } from "../../../lib/pocketbase/generated";
import type {
  ReleaseArtifactsResponse,
} from "../../../lib/pocketbase/generated";
import {
  LessonRepository,
  toCatalogItem,
} from "../../../lib/repositories/lesson.repository";
import {
  ReleaseRepository,
  type ReleaseDownload,
} from "../../../lib/repositories/release.repository";
import { TaxonomyRepository } from "../../../lib/repositories/taxonomy.repository";
import type {
  AboutFact,
  DataBranch,
  DownloadFact,
  HomeFact,
  PlatformSummary,
  ReleaseSummary,
  VerifiedArtifact,
  VerifiedRelease,
} from "./types";

const platformError = "تعذّر تحميل منصات الأكاديمية الآن. يمكنك تصفح مكتبة الدروس مباشرة.";
const lessonError = "تعذّر تحميل معاينة الدروس الآن. أعد المحاولة أو تصفح مكتبة الدروس.";
const releaseError = "تعذّر التحقق من الإصدار المنشور الآن، لذلك لا نعرض روابط ملفات غير مؤكدة.";
const releaseUnavailable = "لا يوجد إصدار Windows منشور ومكتمل البيانات حالياً.";

async function readPlatforms(pb: TypedPocketBase): Promise<DataBranch<PlatformSummary[]>> {
  try {
    const records = await new TaxonomyRepository(pb).listPlatforms();
    const platforms = records
      .filter((record) => record.active !== false && record.nameAr.trim().length > 0 && record.slug.trim().length > 0)
      .map((record) => ({
        code: record.code,
        nameAr: record.nameAr,
        slug: record.slug,
        descriptionAr: record.descriptionAr?.trim() ?? "",
      }));
    return platforms.length > 0
      ? { status: "ready", data: platforms }
      : { status: "empty", messageAr: "لا توجد منصات أكاديمية منشورة حالياً." };
  } catch {
    return { status: "error", messageAr: platformError };
  }
}

async function readLessons(pb: TypedPocketBase): Promise<DataBranch<{ items: ReturnType<typeof toCatalogItem>[]; totalItems: number }>> {
  try {
    const result = await new LessonRepository(pb).list({
      page: 1,
      perPage: 6,
      sort: "recommended",
    });
    const items = result.items.map(toCatalogItem);
    return items.length > 0
      ? { status: "ready", data: { items, totalItems: result.totalItems } }
      : { status: "empty", messageAr: "لا توجد دروس منشورة لعرضها حالياً." };
  } catch {
    return { status: "error", messageAr: lessonError };
  }
}

function isSemanticVersion(version: string): boolean {
  return /^[0-9]+\.[0-9]+\.[0-9]+$/.test(version);
}

function isPublishedAt(value: string): boolean {
  return value.trim().length > 0 && Number.isFinite(Date.parse(value));
}

function isVerifiedFileName(fileName: string, extension: "exe" | "zip"): boolean {
  return /^[A-Za-z0-9][A-Za-z0-9._-]{4,179}$/.test(fileName) && fileName.endsWith(`.${extension}`);
}

function isVerifiedArtifact(
  artifact: ReleaseArtifactsResponse,
  kind: "windows-x64-portable-exe" | "windows-x64-portable-zip",
  releaseId: string,
  version: string,
): artifact is ReleaseArtifactsResponse & VerifiedArtifact {
  if (artifact.kind !== kind || artifact.release !== releaseId) return false;
  if (!Number.isSafeInteger(artifact.sizeBytes) || artifact.sizeBytes <= 0) return false;
  if (!/^[a-f0-9]{64}$/.test(artifact.sha256)) return false;

  const extension = kind.endsWith("-exe") ? "exe" : "zip";
  if (!isVerifiedFileName(artifact.fileName, extension)) return false;

  try {
    const url = new URL(artifact.url);
    const expectedPath = `/alaamer12/MostaqlK/releases/download/v${version}/${artifact.fileName}`;
    return (
      url.protocol === "https:" &&
      url.hostname === "github.com" &&
      url.port === "" &&
      url.username === "" &&
      url.password === "" &&
      url.search === "" &&
      url.hash === "" &&
      url.pathname === expectedPath
    );
  } catch {
    return false;
  }
}

export function verifyReleaseDownload(download: ReleaseDownload): VerifiedRelease | null {
  const { release, artifacts } = download;
  if (
    release.status !== "published" ||
    release.windowsSupported !== true ||
    !isSemanticVersion(release.version) ||
    !/^[a-z0-9-]{3,60}$/.test(release.slug) ||
    !isPublishedAt(release.publishedAt) ||
    release.notesAr.trim().length === 0
  ) {
    return null;
  }

  const exeRecords = artifacts.filter((artifact) => artifact.kind === "windows-x64-portable-exe");
  const zipRecords = artifacts.filter((artifact) => artifact.kind === "windows-x64-portable-zip");
  if (exeRecords.length !== 1 || zipRecords.length !== 1) return null;

  const exe = exeRecords[0];
  const zip = zipRecords[0];
  if (!exe || !zip) return null;
  if (!isVerifiedArtifact(exe, "windows-x64-portable-exe", release.id, release.version)) return null;
  if (!isVerifiedArtifact(zip, "windows-x64-portable-zip", release.id, release.version)) return null;

  return {
    version: release.version,
    slug: release.slug,
    publishedAt: release.publishedAt,
    notesAr: release.notesAr,
    exe: {
      kind: exe.kind,
      fileName: exe.fileName,
      url: exe.url,
      sizeBytes: exe.sizeBytes,
      sha256: exe.sha256,
    },
    zip: {
      kind: zip.kind,
      fileName: zip.fileName,
      url: zip.url,
      sizeBytes: zip.sizeBytes,
      sha256: zip.sha256,
    },
  };
}

export async function getDownloadFact(pb: TypedPocketBase): Promise<DownloadFact> {
  try {
    const download = await new ReleaseRepository(pb).getLatestPublished();
    const verified = verifyReleaseDownload(download);
    return verified
      ? { status: "ready", data: verified }
      : { status: "empty", messageAr: releaseUnavailable };
  } catch (error) {
    if (error instanceof AppError && error.code === "not_found") {
      return { status: "empty", messageAr: releaseUnavailable };
    }
    return { status: "error", messageAr: releaseError };
  }
}

function toReleaseSummary(fact: DownloadFact): DataBranch<ReleaseSummary> {
  if (fact.status !== "ready") return fact;
  return {
    status: "ready",
    data: { version: fact.data.version, publishedAt: fact.data.publishedAt },
  };
}

export async function getHomeFact(pb: TypedPocketBase): Promise<HomeFact> {
  const [platforms, lessons, release] = await Promise.all([
    readPlatforms(pb),
    readLessons(pb),
    getDownloadFact(pb),
  ]);
  return { platforms, lessons, release: toReleaseSummary(release) };
}

export async function getAboutFact(pb: TypedPocketBase): Promise<AboutFact> {
  return { platforms: await readPlatforms(pb) };
}
