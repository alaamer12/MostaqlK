import { defineConfig, devices } from "@playwright/test";
import { envOr } from "./scripts/env.mjs";

export default defineConfig({
  testDir: "./tests/e2e",
  timeout: 60_000,
  expect: { timeout: 10_000 },
  fullyParallel: false,
  workers: 1,
  reporter: [["list"], ["html", { open: "never" }]],
  globalSetup: "./tests/e2e/global-setup.mjs",
  use: {
    baseURL: envOr("E2E_BASE_URL", "http://127.0.0.1:4321"),
    channel: "chrome",
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    video: "off",
    ...devices["Desktop Chrome"],
  },
});
