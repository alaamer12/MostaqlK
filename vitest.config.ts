import { fileURLToPath } from "node:url";
import { getViteConfig } from "astro/config";
import { defineConfig, mergeConfig, type ConfigEnv } from "vitest/config";

export default defineConfig((env: ConfigEnv) => mergeConfig(
  getViteConfig({})(env),
  defineConfig({
    resolve: {
      alias: {
        "astro:env/server": fileURLToPath(new URL("./tests/unit/astro-env-server.ts", import.meta.url)),
      },
    },
    test: {
      environment: "node",
      include: ["tests/unit/**/*.test.ts"],
      restoreMocks: true,
    },
  }),
));
