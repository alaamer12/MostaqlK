// The single raw-env seam for apps/web build/dev/test scripts (.mjs) and
// tooling configs. Runtime app code must NOT import this — server config
// flows through astro:env (src/lib/env/server.ts) and src/lib/env/mode.ts.
// Registry of every variable lives in
// packages/MostaqlK.Foundation/Core/Environment/EnvironmentRegistry.cs;
// keep names in sync (the ENV_DRIFT gate checks parity).

/** Reads a variable; undefined when unset or empty. */
export function env(name) {
  const raw = process.env[name];
  return raw === undefined || raw === "" ? undefined : raw;
}

/** Reads a variable with a fallback for unset/empty. */
export function envOr(name, fallback) {
  return env(name) ?? fallback;
}
