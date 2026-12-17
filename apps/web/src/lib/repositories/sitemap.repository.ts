import { createPocketBaseClient } from "../pocketbase/client";
import { Collections, type LessonsResponse } from "../pocketbase/generated";

export interface PublishedLessonSlugEntry {
  slug: string;
  publishedAt: string;
}

export async function listPublishedLessonSlugs(): Promise<PublishedLessonSlugEntry[]> {
  const client = createPocketBaseClient();
  const lessons = await client.collection(Collections.Lessons).getFullList<LessonsResponse>({
    filter: "status = 'published'",
    sort: "sort",
  });
  return lessons.map((lesson) => ({
    slug: lesson.slug,
    publishedAt: lesson.publishedAt,
  }));
}

