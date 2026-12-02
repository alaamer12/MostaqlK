import { normalizePocketBaseError } from "../../../lib/errors";
import type { TypedPocketBase } from "../../../lib/pocketbase/generated";
import { AccountRepository } from "../../../lib/repositories/account.repository";
import {
  LearnerRepository,
  type ActivityWithLesson,
  type BookmarkWithLesson,
} from "../../../lib/repositories/learner.repository";
import {
  TaxonomyRepository,
  type OnboardingOptions,
} from "../../../lib/repositories/taxonomy.repository";
import type {
  LearnerPreferencesResponse,
  PlatformsResponse,
  UsersResponse,
} from "../../../lib/pocketbase/generated";

interface FactResult<T> {
  data: T | null;
  error: string | null;
}

async function settle<T>(promise: Promise<T>): Promise<FactResult<T>> {
  try {
    return { data: await promise, error: null };
  } catch (error) {
    return { data: null, error: normalizePocketBaseError(error).message };
  }
}

export interface OnboardingFact {
  options: OnboardingOptions | null;
  preferences: LearnerPreferencesResponse | null;
  optionsError: string | null;
  preferencesError: string | null;
}

export interface ProfileFact {
  learner: UsersResponse | null;
  preferences: LearnerPreferencesResponse | null;
  options: OnboardingOptions | null;
  history: ActivityWithLesson[];
  bookmarks: BookmarkWithLesson[];
  learnerError: string | null;
  preferencesError: string | null;
  optionsError: string | null;
  historyError: string | null;
  bookmarksError: string | null;
}

export interface HistoryFact {
  history: ActivityWithLesson[];
  bookmarks: BookmarkWithLesson[];
  platforms: PlatformsResponse[];
  historyError: string | null;
  bookmarksError: string | null;
  platformsError: string | null;
}

export async function getOnboardingFact(
  pb: TypedPocketBase,
  userId: string,
): Promise<OnboardingFact> {
  const taxonomy = new TaxonomyRepository(pb);
  const learners = new LearnerRepository(pb);
  const [options, preferences] = await Promise.all([
    settle(taxonomy.getOnboardingOptions()),
    settle(learners.getPreferences(userId)),
  ]);
  return {
    options: options.data,
    preferences: preferences.data,
    optionsError: options.error,
    preferencesError: preferences.error,
  };
}

export async function getProfileFact(
  pb: TypedPocketBase,
  userId: string,
): Promise<ProfileFact> {
  const accounts = new AccountRepository(pb);
  const learners = new LearnerRepository(pb);
  const taxonomy = new TaxonomyRepository(pb);
  const [learner, preferences, options, history, bookmarks] = await Promise.all([
    settle(accounts.getLearner(userId)),
    settle(learners.getPreferences(userId)),
    settle(taxonomy.getOnboardingOptions()),
    settle(learners.getHistory(userId)),
    settle(learners.getBookmarks(userId)),
  ]);
  return {
    learner: learner.data,
    preferences: preferences.data,
    options: options.data,
    history: history.data ?? [],
    bookmarks: bookmarks.data ?? [],
    learnerError: learner.error,
    preferencesError: preferences.error,
    optionsError: options.error,
    historyError: history.error,
    bookmarksError: bookmarks.error,
  };
}

export async function getHistoryFact(
  pb: TypedPocketBase,
  userId: string,
): Promise<HistoryFact> {
  const learners = new LearnerRepository(pb);
  const taxonomy = new TaxonomyRepository(pb);
  const [history, bookmarks, options] = await Promise.all([
    settle(learners.getHistory(userId)),
    settle(learners.getBookmarks(userId)),
    settle(taxonomy.getOnboardingOptions()),
  ]);
  return {
    history: history.data ?? [],
    bookmarks: bookmarks.data ?? [],
    platforms: options.data?.platforms ?? [],
    historyError: history.error,
    bookmarksError: bookmarks.error,
    platformsError: options.error,
  };
}
