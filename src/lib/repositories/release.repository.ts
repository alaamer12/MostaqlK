import type {
  AppReleasesResponse,
  ReleaseArtifactsResponse,
} from "../pocketbase/generated";
import { Collections } from "../pocketbase/generated";
import type { TypedPocketBase } from "../pocketbase/generated";
import { normalizePocketBaseError } from "../errors";

export interface ReleaseDownload {
  release: AppReleasesResponse;
  artifacts: ReleaseArtifactsResponse[];
}

export class ReleaseRepository {
  constructor(private readonly client: TypedPocketBase) {}

  async getLatestPublished(): Promise<ReleaseDownload> {
    try {
      const release = await this.client.collection(Collections.AppReleases).getFirstListItem<AppReleasesResponse>(
        "status = 'published'",
        { sort: "-publishedAt,sort" },
      );
      const artifacts = await this.client.collection(Collections.ReleaseArtifacts).getFullList<ReleaseArtifactsResponse>({
        filter: this.client.filter("release = {:release}", { release: release.id }),
        sort: "sort",
      });
      return { release, artifacts };
    } catch (error) {
      throw normalizePocketBaseError(error);
    }
  }
}
