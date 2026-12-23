import { APP_ENV } from "./server";

/**
 * Canonical deployment mode for the web surface. `APP_ENV` is the project
 * mode variable (astro:env secret channel); `MOSTAQLK_ENV` is accepted as an
 * alias at the boundary only — two names never denote two modes.
 * Mirrors the .NET `EnvironmentMode`/`EnvironmentCapabilities` matrix in
 * packages/MostaqlK.Foundation/Core/Environment — keep the two in sync.
 */
export type EnvironmentMode = "dev" | "test" | "staging" | "production";

const MODE_BY_APP_ENV: Record<string, EnvironmentMode> = {
  development: "dev",
  dev: "dev",
  local: "dev",
  test: "test",
  staging: "staging",
  stage: "staging",
  production: "production",
  prod: "production",
};

export function parseMode(raw: string | undefined): EnvironmentMode | null {
  if (!raw) return null;
  return MODE_BY_APP_ENV[raw.trim().toLowerCase()] ?? null;
}

/** Active mode; unknown APP_ENV values fall back to production (safest). */
export const MODE: EnvironmentMode = parseMode(APP_ENV) ?? "production";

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
