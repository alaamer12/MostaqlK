# Mobile Product Scope (`Android / iOS MAUI`)

> Standalone touch product scope (versions & channels:
> [`../../../releases.md`](../../../releases.md)). Mobile has its own layout
> grammar, screen set, and release pace separate from Desktop.

## Navigation & Core Screens (`canary`)

Mobile replaces Desktop's rail + side radar with a native **4-tab RTL
`TabBar`** (`الرئيسية`, `المشاريع`, `البحث`, `المزيد`) governed by
[`ADR-0020`](../../../decisions/adr/maui/ADR-0020-mobile-data-first-composition.md):

1. **`Dashboard` (الرئيسية):** 148px central `ScraperPowerButton`, 4-column
   live `DashboardDailyStats`, compact `DashboardProjectCard` matches, and
   `RecentScanRow` scan history.
2. **`Projects` (المشاريع):** Streamlined vertical `ProjectCardMobileLayout`
   feed with horizontal filter chips, swipe gestures, and multi-platform
   identity bar (`app.html` v4 spec).
3. **`Search` (البحث):** Multi-layer search shell featuring sticky input,
   keyword chips, right-opening RTL Layer-1 filter drawer, Layer-2 sort/range
   bottom sheets, and zero-results sticker.
4. **`More` (المزيد):** Accordion settings cards, platform switches,
   destructive purge bottom sheet, Profile entry, and About/Legal links.
5. **Fullscreen Push Views (`TabBar` hidden):** `ProjectDetailsMobileLayout`
   (sticky bottom bookmark + external CTA bar), `ProfileMobileLayout`, and
   6-step `OnboardingPage`.

## Mobile-Specific Planned Scope (`planned`)

- LAN QR pairing with Desktop + two-way `DiffEngine` peer sync and OS push
  notifications (FCM / APNs) documented in
  [`../../../features/planned-roadmap.md`](../../../features/planned-roadmap.md).
- On-device verification of `AndroidWebViewTokenMint` (`ADR-0018`).
