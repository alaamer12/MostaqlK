# Platform API Documentation

> Machine-facing HTTP surface of `apps/admin`. Humans read the Blazor admin; consumers read this.

| Document | Contents |
|---|---|
| [`API-CONTRACT.md`](API-CONTRACT.md) | Canonical contract: `T1`–`T4` matrix, glossary, verb semantics, error model (RFC 9457), pagination/filtering, security pillars, temporal types, compatibility policy |
| [`../../apps/admin/src/MostaqlK.Admin/Api/Contracts/platform-api-v1.openapi.yaml`](../../apps/admin/src/MostaqlK.Admin/Api/Contracts/platform-api-v1.openapi.yaml) | OpenAPI 3.1 SSOT — wire shape, schemas, security schemes, problem-details responses |

**Bot-side spec:** [`../features/telegram-bot.md`](../features/telegram-bot.md) — the first consumer
(`apps/telegram`).

**Architecture decision:** [`../decisions/platform-api-and-telegram-bot-architecture.md`](../decisions/platform-api-and-telegram-bot-architecture.md).
