# Production Deployment

This site runs as two services: Astro's Node standalone server and PocketBase. No target host was supplied, so the procedures below are host-neutral and do not claim a specific cloud or container runtime.

## Runtime requirements

- Node.js 22.23.4 or newer. The verified development runtime was Node 26.13.1.
- Bun 1.4.5 for dependency installation, migrations, type generation, assets, and tests.
- PocketBase 0.40.6 for the host OS and architecture. The binary is local tooling and is not committed.
- Persistent storage for both Astro runtime state (if session storage is used) and PocketBase `pb_data`.
- HTTPS at the public reverse proxy. PocketBase and Astro listen on loopback/private interfaces.

## Build order

Run from the repository root:

```sh
bun install --frozen-lockfile
bun run db:install
bun run db:migrate
bun run db:typegen
bun run assets:recover
bun run assets:brand
bun run typecheck
bun run test
bun run test:db
bun run build
```

`db:migrate` uses `PB_DATA_DIR` (default `pb_data/dev`). `db:typegen` reads the migrated `data.db` from the same directory. The generated file is committed source output; never hand-edit it.

For CI, use a clean disposable `PB_DATA_DIR`, run migrations and type generation, and fail if the generated file changes unexpectedly.

## Environment

Astro's Node adapter does not load `.env` files automatically at runtime. Supply environment variables through the service manager/container orchestrator. Do not put secrets in public variables or client bundles.

| Variable | Required | Purpose |
|---|---:|---|
| `APP_ENV` | yes | `production` in production |
| `SITE_URL` | yes | Absolute public HTTPS origin, no trailing path |
| `PB_URL` | yes | Private PocketBase origin, e.g. `http://127.0.0.1:8090` |
| `SESSION_SECRET` | yes | At least 32 random characters; server-only |
| `SESSION_COOKIE_NAME` | yes | `__Host-mostaqlk_session` behind HTTPS |
| `SESSION_COOKIE_SECURE` | yes | `true` behind HTTPS |
| `SMTP_HOST` | for contact delivery | Private SMTP host |
| `SMTP_PORT` | for contact delivery | SMTP port |
| `SMTP_SECURE` | for contact delivery | `true` for implicit TLS, otherwise false |
| `SMTP_USER` / `SMTP_PASSWORD` | if SMTP requires auth | Server-only SMTP credentials |
| `SMTP_FROM` | for contact delivery | Verified sender identity |
| `CONTACT_RECIPIENT` | for contact delivery | Private support inbox |
| `PB_SUPERUSER_EMAIL` / `PB_SUPERUSER_PASSWORD` | for account deletion | Server-only privileged credentials; never public |
| `LOG_LEVEL` | no | `debug`, `info`, `warn`, or `error` |

Generate `SESSION_SECRET` with a cryptographically secure random generator. Rotate it together with existing sessions when compromise is suspected.

## Service startup

PocketBase:

```sh
PB_DATA_DIR=/var/lib/mostaqlk/pb_data \
PB_HTTP=127.0.0.1:8090 \
bun run db:serve
```

Astro:

```sh
NODE_ENV=production \
HOST=127.0.0.1 \
PORT=4321 \
bun run start
```

The standalone entrypoint is `dist/server/entry.mjs`. Use `bun run start` in production; the launcher prewarms the Markdown sanitizer and the public PocketBase read paths before importing that entrypoint so the first public lesson response meets the crawler latency budget. Prewarming is best-effort and never prevents Astro from starting when PocketBase is temporarily unavailable. Use a process supervisor with restart-on-failure and log rotation. Do not expose PocketBase's dashboard on the public internet. Restrict it by private network/VPN and strong unique superuser credentials; enable MFA where supported by the deployed administrative access path.

## Reverse proxy and headers

Terminate HTTPS at the reverse proxy and forward to Astro on loopback. Forward WebSockets only if a future realtime feature needs them. Preserve the original host so Astro origin checks and absolute metadata remain correct.

The application sets CSP, `X-Content-Type-Options`, `Referrer-Policy`, `X-Frame-Options`, `Cross-Origin-Resource-Policy`, `X-Permitted-Cross-Domain-Policies`, and `Permissions-Policy`. Validate the CSP against the final deployment because reverse proxies and media hosts may require narrowly scoped additions. Do not solve CSP failures by enabling arbitrary remote scripts.

PocketBase media and API traffic must stay private. Public lesson media can be delivered through a controlled media route/proxy if the deployment requires a separate public media origin.

## Performance and caching

- Hashed `_astro` CSS/JS/font assets are served with `Cache-Control: public, max-age=31536000, immutable`.
- Public images use ETag revalidation; add a CDN with versioned URLs if stronger image caching is required.
- Enable Brotli/gzip at the reverse proxy for HTML, CSS, JS, JSON, and XML.
- Keep the three Arabic font preloads and the minimal six-face WOFF2 manifest. `font-display: optional` intentionally favors stable layout over a late first-visit font swap.
- Do not add a client framework or bundle-wide hydration to this server-rendered site without a measured requirement.

## Database and file persistence

`pb_data/data.db`, `pb_data/storage`, settings, and backups all require persistent storage. Never place the production database on an ephemeral container filesystem.

Migrations are explicit. Do not allow Dashboard edits to become the production schema source. If emergency Dashboard changes are unavoidable, capture them with `migrate collections`, review the generated migration, and include it in the next deployment.

Uploaded lesson posters/videos live in PocketBase storage and must be included in backup/restore and volume sizing.

## Backup and restore

1. Put the site in maintenance mode or stop writes.
2. Stop PocketBase cleanly.
3. Copy the entire `pb_data` directory, including `data.db`, `storage`, and settings.
4. Encrypt the backup, record the application/schema version, and store it off-host.
5. Test restores regularly against an isolated environment.
6. Restart PocketBase, run `migrate up`, then verify `/api/health` and representative public/private reads.

Astro's signed session cookie does not contain a server-side session database in the default configuration, but filesystem session storage may be enabled by the adapter. Include any Astro runtime session directory in backups if that setting is changed.

## Contact delivery

A contact submission is successful only after the PocketBase row is persisted and SMTP accepts the message. If SMTP fails after persistence, the UI states that the message was saved but the email notification failed and asks the user not to resubmit blindly; operators should inspect both the contact row and mail logs. Rate limiting and the honeypot reduce abuse but do not replace backend validation.

Use a local SMTP catcher for automated tests. Live production credentials were not available during development and must be supplied by the operator.

## Health and observability

- `GET /api/health` checks Astro and PocketBase without creating a session.
- PocketBase's own `/api/health` is private.
- Monitor HTTP status, latency, database availability, disk usage, backup age, and failed contact delivery.
- Do not log session cookies, PocketBase tokens, passwords, SMTP credentials, or superuser credentials.
- Set log retention appropriate to the host and privacy policy.

## Security checklist

- [ ] HTTPS enforced; Secure HttpOnly SameSite session cookie enabled.
- [ ] `SESSION_SECRET` is random, server-only, and not committed.
- [ ] Superuser credentials are server-only, unique, rotated, and not exposed through Astro.
- [ ] PocketBase dashboard/admin is private and restricted.
- [ ] Collection rules and hooks are deployed with migrations.
- [ ] `pb_data` and uploaded files are persistent and backed up.
- [ ] SMTP sender and support recipient are verified.
- [ ] No public environment variable contains a privileged secret.
- [ ] Browser HTML/JS scans find no privileged token or credential.
- [ ] CSP, origin checks, rate limits, and noindex rules are verified in production.
