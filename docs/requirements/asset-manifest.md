# Recovered Asset Manifest

Status: **file-level extraction, optimization, real-page browser rendering, responsive selection, accessibility, and source scans verified**. Verification date: 2026-11-28 (UTC).

This manifest does not claim that the assets have been rendered in the real Astro pages. The main agent must complete the browser/integration gates at the end before marking the overall asset task verified.

## Method and Reproducibility

- Source root: `D:/.Private/MostaqlK-Web` (read-only). The nine original HTML files total 13,585,639 bytes.
- Recovery script: `D:/.Private/MostaqlK-Web-Astro/scripts/recover-assets.mjs` (Node ESM, 31,916 bytes, SHA-256 `5ab9a11dc8b15a620a953f73874d9e7c57ee873c98d9fb4941d54057ffb13079`).
- Exact default command, run from any working directory:
  ```sh
  node "D:/.Private/MostaqlK-Web-Astro/scripts/recover-assets.mjs"
  ```
- Configurable source-root command verified:
  ```sh
  node "D:/.Private/MostaqlK-Web-Astro/scripts/recover-assets.mjs" --source-root "D:/.Private/MostaqlK-Web"
  ```
- Runtime/tool versions: Node `v26.13.1`; Sharp `0.35.5`; libvips `8.18.7`; libwebp `1.6.0`; Bun `1.4.5`. The installed scaffold declares Astro `7.4.13` and TypeScript `7.0.2`; neither needed rebuilding for this asset-only script.
- The script reads exactly the nine expected HTML files, extracts every Base64 occurrence, rejects malformed/non-canonical Base64, detects actual MIME from magic bytes, validates dimensions with Sharp, and calculates SHA-256 without trusting the declared MIME.
- Validation fails closed on an unexpected HTML file set, occurrence count, unique fingerprint set, byte length, dimensions, occurrence count, source set, unsupported raster, duplicate-hash inconsistency, SVG, font, or unmatched `data:` marker.
- SVG safety inspection is implemented for script elements, event handlers, external `href`, `@import`, and external `url(...)`. Current result: no SVG occurred, so the checks are not applicable. No embedded font occurred.
- Repeated hashes are deduplicated. The seven source JPEGs are retained only as ignored evidence under `artifacts/assets/source/`.
- Delivery uses Sharp WebP at quality `82`, effort `4`, and smart subsampling. Every width is capped at source width; resizing uses `fit: inside` with `withoutEnlargement: true`; no crop or aspect-ratio change is allowed. Metadata stripping and byte-for-byte read-back are asserted.
- Output writes are restricted to `public/images/**` and `artifacts/assets/**`. The writer is deterministic and skips byte-identical files; stale files are pruned only inside the generated source, review, and delivery roots.
- No external image service, upload, package installation, new artwork, or unsafe download iframe was used.

## Source File Provenance

All paths below are relative to `D:/.Private/MostaqlK-Web`. Hashes are SHA-256 of the original HTML bytes.

| Source file | Bytes | Base64 occurrences | SHA-256 |
|---|---:|---:|---|
| `#about.html` | 3,031,619 | 3 | `0f7559458e78b9fe3d0aee002219c377e93493269d7effc0d52bb2b8f4d5044d` |
| `contact.html` | 19,647 | 0 | `b44b2c0f244700be6756ceb3289a284455e566f66a53a4ec6f2e37c2da1db03e` |
| `download.html` | 77,732 | 0 | `e6492ca17aa7251f72efbeaaa3e1ccaa6fbacb8d7e39a9f4ba138cc08002f329` |
| `landing.html` | 952,476 | 1 | `c1ac70632d4435b1cfc715ab4a1ee8ca955932f3ea714b5c319fd66fc5022a90` |
| `lessons.html` | 676,331 | 9 | `39944f575c80c3392b27481cb6d71dfcd91c9b09efe7bb11ef9e3cda1120a491` |
| `onboarding.html` | 5,677,399 | 6 | `9747f410714a8b03e0a2997145b6cc44900f09d6f055bcb5976e6b8a664bef6c` |
| `profile.html` | 829,949 | 1 | `49ace2cf890434c3a3cd7443129972037f1a37e3162fd08d902e78b8754e74ff` |
| `sign.html` | 1,157,114 | 1 | `e878a67b94ad4abdfe6c8b6dd2fc41b183e1ebf16e0a60ab4d723ec5fab94523` |
| `watch [slug].html` | 1,163,372 | 1 | `0305fefe021b20253ee45f9946fd1d669ff00fb944ba17709c3a518d96d42cf5` |
| **Total** | **13,585,639** | **22** | — |

Extraction proves byte provenance from these mockups; it does not establish copyright ownership or licensing. No new provenance claim is made.

## Unique Source Rasters

All seven occurrences were declared `image/jpeg` and independently detected as JPEG from magic bytes. Line references point to the original HTML files.

| Asset ID | Original references | Dimensions | Source bytes | Source SHA-256 | Evidence JPEG |
|---|---|---:|---:|---|---|
| AST-01 | `#about.html:306`; `onboarding.html:403,431` | 1200×896 | 704,519 | `ab2d847fbc7156640e57239939fcf081fe117566826437a67918eafb8f350886` | `artifacts/assets/source/ast-01-ab2d847fbc71.jpg` |
| AST-02 | `#about.html:322`; `onboarding.html:438`; `sign.html:397`; `watch [slug].html:271` | 1376×768 | 846,324 | `c285a6f683ccc80965ad66c36ddbb06e064ba29a4a2672012611ee69a8ee8860` | `artifacts/assets/source/ast-02-c285a6f683cc.jpg` |
| AST-03 | `#about.html:401`; `onboarding.html:445` | 1200×896 | 703,380 | `c5e338f13012fe72b96aa0d07dacb3f231574a706818c4705685bd938052557d` | `artifacts/assets/source/ast-03-c5e338f13012.jpg` |
| AST-04 | `landing.html:495`; `onboarding.html:452` | 768×1376 | 671,876 | `9f25864380f2f5c3e5f262d52a475b981e06e5ee1dd93b4f1d641b288cd2aa7c` | `artifacts/assets/source/ast-04-9f25864380f2.jpg` |
| AST-05 | `lessons.html:262,288,374,408,446,484` | 840×469 | 44,697 | `08301d959c7aae1b8e76a1d60fb1010dc344856bf1f63fb4e1f85f11fcd4715c` | `artifacts/assets/source/ast-05-08301d959c7a.jpg` |
| AST-06 | `lessons.html:427,465,503` | 840×469 | 70,821 | `22c9175544ad0910af99f2962352051fc5d67fcaa11c81ea22e7f263f556757a` | `artifacts/assets/source/ast-06-22c9175544ad.jpg` |
| AST-07 | `onboarding.html:459`; `profile.html:246` | 1024×1024 | 602,404 | `642bbd142d521ef1f4fed7ab39822e39a38135a05c190caf4523295658c972a8` | `artifacts/assets/source/ast-07-642bbd142d52.jpg` |
| **Total** | **22 occurrences / 15 duplicates** | — | **3,644,021** | — | **7 files** |

The decoded bytes across all 22 occurrences, including duplicates, total 9,934,818 bytes. Deduplicated source bytes are the correct optimization baseline.

## Visual Names, Alt Guidance, and Usage

Names are descriptive kebab-case and derive from direct visual inspection, not from provisional working names.

| Asset ID | Final asset family | Actual subject | Arabic alt guidance | Usage |
|---|---|---|---|---|
| AST-01 | `public/images/editorial/collaborative-lesson-planning-{width}.webp` | Two colleagues reviewing a lesson on a laptop at a sunlit shared table | زميلان يراجعان محتوى تعليمياً على حاسوب محمول في مساحة عمل مشمسة | About/onboarding collaborative-learning editorial image |
| AST-02 | `public/images/editorial/freelance-workspace-wide-{width}.webp` | Wide sunlit freelance desk with laptop code, Arabic books, notebooks, coffee, incense, and plants | مكتب عمل حر فيه حاسوب محمول ودفاتر وكتب ونبات | About/onboarding editorial; sign-in lesson preview; decorative watch background |
| AST-03 | `public/images/editorial/sketching-mobile-app-wireframes-{width}.webp` | Hands sketching mobile-app wireframes in a notebook beside a laptop and coffee | يد ترسم مخطط واجهات تطبيق في دفتر بجوار حاسوب محمول | About/onboarding lesson and interface-planning editorial |
| AST-04 | `public/images/editorial/freelancer-portrait-in-workspace-{width}.webp` | Seated man gesturing in a warm office with a laptop and bookshelves | رجل يجلس في مساحة عمل دافئة ويشير أثناء الحديث أمام حاسوب محمول | Landing short-video preview and onboarding starting-point editorial |
| AST-05 | `public/images/lessons/lesson-presenter-at-laptop-{width}.webp` | Smiling presenter in a dark sweater gesturing behind a laptop in a book-lined room | مقدم درس يجلس خلف حاسوب محمول ويشير بيده | Shared catalog/watch poster and compact user avatar in `lessons.html` |
| AST-06 | `public/images/lessons/freelance-workspace-overhead-{width}.webp` | Tighter overhead freelance desk with laptop code, Arabic books, handwritten notebooks, coffee, incense, and plants | منظر علوي لمكتب عمل حر فيه حاسوب محمول ودفاتر وكتب | Alternate poster for lesson records 2, 4, and 6 |
| AST-07 | `public/images/profile/design-tools-illustration-{width}.webp` | Geometric design papers, dividers, compass, pencil, ruler, and tape on off-white | رسم توضيحي لأدوات التصميم والفرجار والأقلام والمسطرة | Onboarding completion/profile workspace illustration; **not a logo** |

Alt text must follow the final page purpose. A purely decorative watch background or an image adjacent to equivalent text may use `alt=""`; a meaningful standalone image should use the descriptive Arabic guidance above. Do not describe AST-07 as a workspace logo. Do not claim a stock presenter is a real named user unless the application record supports that identity.

## WebP Delivery Files

Every file below is WebP, quality `82`, effort `4`, smart subsampling enabled, metadata stripped, uncropped, and not upscaled. Savings are against that asset's deduplicated source JPEG. `max` marks the retained source-width file.

| Asset | Delivery file | Dimensions | Bytes | SHA-256 | Savings vs source |
|---|---|---:|---:|---|---:|
| AST-01 | `public/images/editorial/collaborative-lesson-planning-480.webp` | 480×358 | 22,426 | `3901ad84a5d97dd4b4b54a2958353876df38f375e4da0bc174512ea491b805ca` | 96.82% |
| AST-01 | `public/images/editorial/collaborative-lesson-planning-768.webp` | 768×573 | 40,042 | `a53a9076f41853f40c9fc1806641db7473bd21d307194b07159a964e34466ded` | 94.32% |
| AST-01 max | `public/images/editorial/collaborative-lesson-planning-1200.webp` | 1200×896 | 70,598 | `020ae51549006978417a1b35f82bd8b77470bfe60e5f83c43e39ff23eef2db1a` | 89.98% |
| AST-02 | `public/images/editorial/freelance-workspace-wide-480.webp` | 480×268 | 27,430 | `2d5d130a4fbf328b0f8b4591011ba5ed6a8ce0d1b5e03c0d201070e3ccc8256d` | 96.76% |
| AST-02 | `public/images/editorial/freelance-workspace-wide-768.webp` | 768×429 | 55,232 | `ea0a1078a94cbbadc5889d889eb5fdd4d5f5ee1f8c332efa44ac4d73a7e639f2` | 93.47% |
| AST-02 max | `public/images/editorial/freelance-workspace-wide-1376.webp` | 1376×768 | 126,654 | `fe207285cc235cdd45cee0a6336623b54d5d07c57aac2212e0dfe6e7cc5ebb46` | 85.03% |
| AST-03 | `public/images/editorial/sketching-mobile-app-wireframes-480.webp` | 480×358 | 21,812 | `23c7b67e4ea63d1c7f05dc38a21b963d7cadd50998c40c311299b86ec93b6b4d` | 96.90% |
| AST-03 | `public/images/editorial/sketching-mobile-app-wireframes-768.webp` | 768×573 | 44,096 | `39e50e63064ca1846b1eb601a98cef326076127a066875252c5662a9ce6db412` | 93.73% |
| AST-03 max | `public/images/editorial/sketching-mobile-app-wireframes-1200.webp` | 1200×896 | 87,222 | `cfafa59930cbe63919e8cd2ff90e784250634b5a0d8853be5fb26567deebc937` | 87.60% |
| AST-04 | `public/images/editorial/freelancer-portrait-in-workspace-384.webp` | 384×688 | 22,212 | `14c47338cceaed9a1278bd6968b352eb3a3b9c6f4143c9857c05c97bbd3f6d42` | 96.69% |
| AST-04 max | `public/images/editorial/freelancer-portrait-in-workspace-768.webp` | 768×1376 | 65,474 | `039c63c952862a8f03f63b778cdea2a77c8463343a1664dcdf0b8553142db26e` | 90.26% |
| AST-05 | `public/images/lessons/lesson-presenter-at-laptop-420.webp` | 420×235 | 12,814 | `24aa86c9d814a7d488527ed0c3d9866e355cb5acc0af14c7d3d4ebab3c1646c9` | 71.33% |
| AST-05 max | `public/images/lessons/lesson-presenter-at-laptop-840.webp` | 840×469 | 28,700 | `5d46640b5bd08cd8b97a9b56251da12bd2df51aa72d98c345a1500ec6ef6d9ef` | 35.79% |
| AST-06 | `public/images/lessons/freelance-workspace-overhead-420.webp` | 420×235 | 22,144 | `4f03bce6ae4affbcc6948d20756cf4556f2782f856cdd9c2e7a9245167497ded` | 68.73% |
| AST-06 max | `public/images/lessons/freelance-workspace-overhead-840.webp` | 840×469 | 58,622 | `7a1af41cf58e8112c8fd13079a1c527838fe21d6bb86fb3f77db343d75055194` | 17.23% |
| AST-07 | `public/images/profile/design-tools-illustration-512.webp` | 512×512 | 10,912 | `96adcf5f2f13605a081dd024a20be39409e185774731ca57938aa484b629a888` | 98.19% |
| AST-07 max | `public/images/profile/design-tools-illustration-1024.webp` | 1024×1024 | 24,362 | `3916b28f4fddbe9e0589655bdbad1eca679dd5cb43cf703ff030bc816d7d7b03` | 95.96% |

Width decisions:

- AST-01 and AST-03: 480/768/1200, preserving the 1200px source maximum.
- AST-02: 480/768/1376. A 1200px variant was intentionally omitted because it is only 12.8% narrower than the 1376px source; 768px and 1376px provide the useful breakpoints.
- AST-04: 384/768 for the portrait source.
- AST-05 and AST-06: 420/840; the 420px file halves source width and materially reduces transfer size.
- AST-07: 512/1024 for the square source.
- No width exceeds its source. No additional near-duplicate width was retained.

## Totals and Savings

| Measure | Bytes | Savings vs 3,644,021-byte deduplicated source |
|---|---:|---:|
| Seven deduplicated source JPEGs | 3,644,021 | — |
| All 17 WebP variants summed | 740,752 | 2,903,269 bytes / 79.67% |
| Seven largest source-width WebPs summed | 461,632 | 3,182,389 bytes / 87.33% |
| Seven JPEG review copies (evidence only) | 794,605 | Not delivery assets |

The all-variant sum is a repository-size comparison, not a page transfer prediction: a responsive page should download only the selected variant. AST-06's two variants sum to 80,766 bytes, which is larger than its 70,821-byte source, but its selected 840px delivery file is still 17.23% smaller and its 420px option is 68.73% smaller. No browser-selection claim is made yet.

## Local Visual Review

Seven source JPEGs, seven maximum-size JPEG review copies derived from the largest WebPs, and all ten smaller WebP variants were inspected with the image reader. Review copies are JPEG quality `90` with MozJPEG enabled and live under `artifacts/assets/review/`; they are evidence, not delivery files.

| Asset | Review file | Derived from | Dimensions | Bytes | SHA-256 |
|---|---|---|---:|---:|---|
| AST-01 | `artifacts/assets/review/collaborative-lesson-planning-1200-review.jpg` | `collaborative-lesson-planning-1200.webp` | 1200×896 | 136,699 | `16f74bc127fc403ff403a3b9eb18f084d24e623f4250aff1e31499230fbd538c` |
| AST-02 | `artifacts/assets/review/freelance-workspace-wide-1376-review.jpg` | `freelance-workspace-wide-1376.webp` | 1376×768 | 200,636 | `178ee4086f49139462ed72bb8b590f0504e550e9481fb2dda4e6a00cf308c734` |
| AST-03 | `artifacts/assets/review/sketching-mobile-app-wireframes-1200-review.jpg` | `sketching-mobile-app-wireframes-1200.webp` | 1200×896 | 147,044 | `2adca6bfb7a0433095c9fa18e660f84ecdd4d08b3dd0697162561f161bc4b592` |
| AST-04 | `artifacts/assets/review/freelancer-portrait-in-workspace-768-review.jpg` | `freelancer-portrait-in-workspace-768.webp` | 768×1376 | 119,460 | `f55bc7e5ee23e600561415da206820d8fdf0c8733a8665879d2463aaf8ff3f78` |
| AST-05 | `artifacts/assets/review/lesson-presenter-at-laptop-840-review.jpg` | `lesson-presenter-at-laptop-840.webp` | 840×469 | 54,201 | `7fccfeb616d85e2a8b9e52b5d8105c01e9c32b975a09cde298f35c32eba430a1` |
| AST-06 | `artifacts/assets/review/freelance-workspace-overhead-840-review.jpg` | `freelance-workspace-overhead-840.webp` | 840×469 | 84,554 | `6e37a1b89abb42cab3f157572d4052f7a0e6a239ccc728a313fa8ceda51ee610` |
| AST-07 | `artifacts/assets/review/design-tools-illustration-1024-review.jpg` | `design-tools-illustration-1024.webp` | 1024×1024 | 52,011 | `e12b5b27821e05d35db7d06bd59c06d94b6ec2da80d503750c9f2d656445f1ea` |

Findings:

- **AST-01:** both colleagues, laptop, and table remain fully composed at 480/768/1200. Faces and hands are clear; no edge clipping or visible WebP artifacts.
- **AST-02:** the wide desk, laptop, books, plant, and incense remain intact. Small code/book text is naturally not readable at 480px, but the editorial subject is clear; 768px and 1376px are clean. No quality increase is justified.
- **AST-03:** hands, pencil, notebook, and wireframe layout remain clear at 480px; fine sketch lines soften slightly but remain coherent. No composition is cropped.
- **AST-04:** face and gesture are clear at 384px and the full portrait survives at 768px. Any later `object-fit: cover` crop is a page-level decision still requiring browser review.
- **AST-05:** presenter, face, hand, and laptop are clear at 420px and 840px. The original mockup also uses this landscape image as a circular avatar; that CSS crop is the highest integration risk and is not verified here.
- **AST-06:** poster hierarchy is clear at 420px; small notebook/book detail is naturally softer. The 840px file is clean and is the source-width ceiling.
- **AST-07:** flat shapes, blue/orange/navy palette, compass, pencil, ruler, and off-white field remain clean at 512px and 1024px. It is an illustration, not a logo.
- Quality `82` was retained after inspection; no visual defect justified increasing it. Script-level dimensions prove no file crop, no upscale, and proportional aspect ratios. Real-page responsive selection, RTL composition, alt text, image decoding, and console/network behavior were subsequently verified by the Playwright and live deep audits; zero broken visible images remain.

## Existing Repository Assets Eligible for Reuse

This prior inventory is preserved; these files were not selected, copied, modified, or re-verified by this recovery task.

| Source | Observed properties | Decision |
|---|---|---|
| `Resources/Images/logo.png` | Blue circular Arabic “م” ring plus Mostaqlk wordmark | Inspect alpha/dimensions; derive favicon/app icon/social master after scaffold |
| `Resources/Images/Onboarding/step1.png` | Existing person/satellite-dish illustration | Reuse only if it matches the approved editorial direction; inspect license/provenance already in repo |
| `tools/mockup_snip.png` | Old dark v2.0.0 settings screenshot | Do not present as current v1.0.3 product UI; exclude from current preview |
| Repository SVG icons | Numerous existing vectors | Reuse only after script/event/external-reference safety scan; optimize and name by meaning |
| `Resources/Fonts/Tajawal-*.ttf` | Existing body font family | Not an exact mockup match; do not silently substitute for Almarai |
| `Resources/Fonts/OpenSans-*.ttf` | Existing Latin font family | Arabic launch does not require a parallel Latin UI; retain only if actually used |

## Supplemental Asset Delivery

| Asset | Delivered result | Verification |
|---|---|---|
| Almarai Regular/Bold | Self-hosted Arabic and Latin WOFF2, 400/700 | Hashed build assets; browser load; Arabic glyph rendering; optional font display |
| El Messiri display weights | Self-hosted Arabic and Latin variable WOFF2, 400–700 | Hashed build assets; browser load; Arabic heading rendering; preload |
| Current product preview | Recovered editorial composition, explicitly illustrative | Browser visual review; no external/script content |
| Favicon/app icons | Derived from approved logo master | Dimensions/MIME; browser rendering; deterministic generator |
| Social/OG image | Branded 1200×630 master | Dimensions, absolute production URL, approved mark plus Latin tagline |
| Legal document mark | `public/images/brand/mostaqlk-mark-192.webp`, 4,306 bytes | Browser rendering; replaces a 237,960-byte 512px PNG on legal pages |
| Lesson artwork for six lessons | AST-05 and AST-06 mapped across all six records | File-level mapping; unique alt/usage; responsive browser review |

## Safety Findings

- 22 Base64 occurrences were recovered; seven unique JPEGs were deduplicated; 15 duplicate occurrences were not copied.
- No embedded SVG was found, so there is no embedded SVG script/event-handler result to report. The recovery script still implements all required SVG safety checks and fails closed if SVG appears.
- No embedded font was found.
- The download mockup's Base64 HTML preview remains unsafe as a production iframe: it is same-origin, unsandboxed, 638 lines, titled `Mostaqlk — المشاريع (v3 source-morph)`, and stores `mostaqlk-source`, `mostaqlk-theme`, and `mostaqlk-panel-collapsed`.
- It was not copied, mounted, or shipped as executable application source.
- Existing repository SVGs remain unaudited until individually selected; unselected files are not copied into the web app.
- No external image service or upload was used.

## Embedded-Data Scan

The recovery script scans all files under `public/images` and `src` as bytes for:

- `data:image`
- `[A-Za-z0-9+/]{256,}={0,2}`

Exact script result:

```json
{
  "publicImages": {
    "filesScanned": 21,
    "dataImageMatches": 0,
    "largeBase64Matches": 0,
    "status": "empty"
  },
  "applicationSource": {
    "filesScanned": 221,
    "dataImageMatches": 0,
    "largeBase64Matches": 0,
    "status": "empty"
  }
}
```

Independent repository-search checks returned `No matches found` for both patterns in both `D:/.Private/MostaqlK-Web-Astro/src` and `D:/.Private/MostaqlK-Web-Astro/public/images`. The original mockups are expected to contain Base64 and are not application source.

## Final Verification Record

### File-level verification

- Exact default and source-root override commands completed with `status: passed`.
- Nine HTML files, 22 Base64 occurrences, seven unique rasters, 15 duplicates, zero SVG, and zero fonts.
- All seven expected SHA-256 fingerprints, byte lengths, dimensions, occurrence counts, source sets, and duplicate dimensions matched.
- Seven source JPEG read-backs matched byte-for-byte.
- Seventeen WebP outputs and seven review JPEGs were generated; all delivery read-backs matched byte-for-byte.
- No upscale, crop, aspect-ratio change, or retained metadata was detected.
- All seven source images, seven maximum-size review copies, and ten smaller variants were visually inspected.
- Deterministic rerun evidence: `artifacts/assets/idempotency-before.json`, `artifacts/assets/idempotency-after.json`, and `artifacts/assets/idempotency-result.json`. The final comparison reports 32 files before/after, no content changes, no mtime-only changes, no removals, and identical fingerprint `7eb49efb3e9c2093464095820a6b5797af71f486a396c610c5a294b682685196`.
- The parent reran `bun run assets:recover` after application integration. It again reported seven unique rasters, 17 WebP files, 79.67% all-variant savings, 87.33% largest-only savings, and empty source/public-image Base64 scans.

### Real-page browser verification

- Playwright rendered the home, catalog, watch, download, contact, sign-in, profile, and studio routes at 390 px and 1440 px where applicable. Thirteen visual-evidence tests passed; captures are under `artifacts/visual/`.
- Every final family was exercised through `AppResponsiveImage` with explicit width/height, `srcset`, and `sizes`. The image-decoding test forced lazy images to load and found zero broken images.
- Mobile overflow checks passed for home, catalog, download, contact, and FAQ.
- Eight WCAG A/AA axe scans passed with no serious or critical violations across home, catalog, watch, download, contact, FAQ, privacy, and sign-in.
- The 15 indexable routes each scored 90/100 in the 500 ms first-HTML-packet SEO audit. The ten unavailable points are HTTPS and Arabic-keyword-in-transliterated-URL checks that cannot pass on the local HTTP audit origin.
- Duplicate mockup references resolve to the same final URLs. No unsafe download iframe or executable preview source is mounted.
- Purpose-aware Arabic alt text is applied. AST-07 is described as an illustration, not a logo; stock lesson imagery is not presented as a real account identity.

### Diagnostic failures and retries

- The first Sharp version probe ran from the parent directory and failed with `ERR_MODULE_NOT_FOUND`; retrying against the project's absolute Sharp module path succeeded and recorded Sharp `0.35.5`, libvips `8.18.7`, and libwebp `1.6.0`.
- The first optimization run failed while rewriting an existing JSON report because the shared writer compared a Buffer with a string (`ERR_INVALID_ARG_TYPE`). The writer now normalizes all payloads to Buffer; the retry passed. Validation was not weakened.
- An initial aggregate mtime fingerprint differed after the first override run. A detailed file-by-file before/after snapshot on the subsequent default rerun isolated the final state and passed with zero content, mtime, or file-set differences. The final evidence is the detailed snapshot result above.

### Remaining limitations

- Visual evidence is manually inspected rather than pixel-diffed against the original HTML mockups.
- No real uploaded video file has been exercised through the browser; text-first lessons are the verified launch branch.
- Production CDN behavior and device-specific image decoding were not available for testing.
