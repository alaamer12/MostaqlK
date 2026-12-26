import { APP_ENV, MOSTAQLK_ENV } from "./server";

/**
 * Canonical deployment mode for the web surface. `MOSTAQLK_ENV` is the
 * project mode variable and wins when set; `APP_ENV` (astro:env secret
 * channel) is the toolchain alias accepted at the boundary only — two names
 * never denote two modes. Mirrors the .NET
 * `EnvironmentMode`/`EnvironmentCapabilities` matrix in
 * packages/MostaqlK.Foundation/Core/Environment — keep the two in sync.
 */
export type EnvironmentMode = "dev" | "test" | "staging" | "production";

const MODE_BY_APP_ENV: Record<string, EnvironmentMode> = {
  development: "dev",
  dev: "dev",
  local: "dev",
  test: "test",
  tests: "test",
  staging: "staging",
  stage: "staging",
  stg: "staging",
  production: "production",
  prod: "production",
};

export function parseMode(raw: string | undefined): EnvironmentMode | null {
  if (!raw) return null;
  return MODE_BY_APP_ENV[raw.trim().toLowerCase()] ?? null;
}

/** Active mode; MOSTAQLK_ENV wins over APP_ENV, unknown values fall back to production (safest). */
export const MODE: EnvironmentMode = parseMode(MOSTAQLK_ENV) ?? parseMode(APP_ENV) ?? "production";

export interface EnvironmentCapabilities {
  readonly isProductionBehavior: boolean;
  readonly canUseDevShortcuts: boolean;
  readonly canUseTestMocks: boolean;
  readonly canUseLocalSeededData: boolean;
  readonly shouldRateLimitAuth: boolean;
  readonly shouldExposeErrorDebug: boolean;
  readonly allowLoopbackWildcardCors: boolean;
  readonly allowLoopbackOrigins: boolean;
  readonly useSecureCookies: boolean;
  readonly canOverrideFeatureFlags: boolean;
}

const CAPABILITIES: Record<EnvironmentMode, EnvironmentCapabilities> = {
  dev: {
    isProductionBehavior: false,
    canUseDevShortcuts: true,
    canUseTestMocks: true,
    canUseLocalSeededData: true,
    shouldRateLimitAuth: false,
    shouldExposeErrorDebug: true,
    allowLoopbackWildcardCors: true,
    allowLoopbackOrigins: true,
    useSecureCookies: false,
    canOverrideFeatureFlags: true,
  },
  test: {
    isProductionBehavior: false,
    canUseDevShortcuts: true,
    canUseTestMocks: true,
    canUseLocalSeededData: true,
    shouldRateLimitAuth: false,
    shouldExposeErrorDebug: true,
    allowLoopbackWildcardCors: true,
    allowLoopbackOrigins: true,
    useSecureCookies: false,
    canOverrideFeatureFlags: true,
  },
  staging: {
    isProductionBehavior: true,
    canUseDevShortcuts: false,
    canUseTestMocks: false,
    canUseLocalSeededData: true,
    shouldRateLimitAuth: true,
    shouldExposeErrorDebug: false,
    allowLoopbackWildcardCors: false,
    allowLoopbackOrigins: false,
    useSecureCookies: true,
    canOverrideFeatureFlags: false,
  },
  production: {
    isProductionBehavior: true,
    canUseDevShortcuts: false,
    canUseTestMocks: false,
    canUseLocalSeededData: false,
    shouldRateLimitAuth: true,
    shouldExposeErrorDebug: false,
    allowLoopbackWildcardCors: false,
    allowLoopbackOrigins: false,
    useSecureCookies: true,
    canOverrideFeatureFlags: false,
  },
};

export const capabilities: EnvironmentCapabilities = CAPABILITIES[MODE];

export const isDev = () => MODE === "dev";
export const isTest = () => MODE === "test";
export const isStaging = () => MODE === "staging";
export const isProd = () => MODE === "production";
export const isProductionBehavior = () => capabilities.isProductionBehavior;
export const canUseDevShortcuts = () => capabilities.canUseDevShortcuts;
export const canUseTestMocks = () => capabilities.canUseTestMocks;
export const canUseLocalSeededData = () => capabilities.canUseLocalSeededData;
export const shouldRateLimitAuth = () => capabilities.shouldRateLimitAuth;
export const shouldExposeErrorDebug = () => capabilities.shouldExposeErrorDebug;
export const allowLoopbackWildcardCors = () => capabilities.allowLoopbackWildcardCors;
export const allowLoopbackOrigins = () => capabilities.allowLoopbackOrigins;
export const useSecureCookies = () => capabilities.useSecureCookies;
export const canOverrideFeatureFlags = () => capabilities.canOverrideFeatureFlags;
