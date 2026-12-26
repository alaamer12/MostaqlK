import node from "@astrojs/node";
import { defineConfig, envField } from "astro/config";

export default defineConfig({
  output: "server",
  adapter: node({
    mode: "standalone",
    staticHeaders: true,
  }),
  compressHTML: true,
  security: {
    checkOrigin: true,
  },
  image: {
    service: { entrypoint: "astro/assets/services/sharp" },
  },
  vite: {
    build: {
      assetsInlineLimit: 0,
    },
  },
  env: {
    validateSecrets: true,
    schema: {
      APP_ENV: envField.enum({
        context: "server",
        access: "secret",
        values: [
          "development",
          "dev",
          "local",
          "test",
          "tests",
          "staging",
          "stage",
          "stg",
          "production",
          "prod",
        ],
        default: "development",
      }),
      // Canonical project mode — wins over APP_ENV when both are set
      // (same precedence as MOSTAQLK_ENV on the .NET surfaces).
      MOSTAQLK_ENV: envField.string({
        context: "server",
        access: "secret",
        optional: true,
        max: 32,
      }),
      // Release channel stamp for cookie/identity isolation: stable | canary.
      APP_CHANNEL: envField.string({
        context: "server",
        access: "secret",
        optional: true,
        default: "stable",
        max: 16,
      }),
      SITE_URL: envField.string({
        context: "server",
        access: "secret",
        default: "http://127.0.0.1:4321",
        url: true,
      }),
      PB_URL: envField.string({
        context: "server",
        access: "secret",
        default: "http://127.0.0.1:8090",
        url: true,
      }),
      PB_SUPERUSER_EMAIL: envField.string({
        context: "server",
        access: "secret",
        optional: true,
        min: 3,
        max: 320,
      }),
      PB_SUPERUSER_PASSWORD: envField.string({
        context: "server",
        access: "secret",
        optional: true,
        min: 8,
        max: 1024,
      }),
      SESSION_SECRET: envField.string({
        context: "server",
        access: "secret",
        optional: true,
        min: 32,
        max: 256,
      }),
      SESSION_COOKIE_NAME: envField.string({
        context: "server",
        access: "secret",
        default: "mostaqlk_session",
        min: 1,
        max: 128,
      }),
      SESSION_COOKIE_SECURE: envField.boolean({
        context: "server",
        access: "secret",
        default: false,
      }),
      SMTP_HOST: envField.string({
        context: "server",
        access: "secret",
        optional: true,
        max: 255,
      }),
      SMTP_PORT: envField.number({
        context: "server",
        access: "secret",
        default: 1025,
        min: 1,
        max: 65535,
        int: true,
      }),
      SMTP_SECURE: envField.boolean({
        context: "server",
        access: "secret",
        default: false,
      }),
      SMTP_USER: envField.string({
        context: "server",
        access: "secret",
        optional: true,
        max: 320,
      }),
      SMTP_PASSWORD: envField.string({
        context: "server",
        access: "secret",
        optional: true,
        max: 1024,
      }),
      SMTP_FROM: envField.string({
        context: "server",
        access: "secret",
        default: "MostaqlK <no-reply@localhost>",
        min: 3,
        max: 320,
      }),
      CONTACT_RECIPIENT: envField.string({
        context: "server",
        access: "secret",
        optional: true,
        max: 320,
      }),
      LOG_LEVEL: envField.enum({
        context: "server",
        access: "secret",
        values: ["debug", "info", "warn", "error"],
        default: "info",
      }),
    },
  },
});
