---
name: Mobile Project Details
url: mobile://project-details?projectId=[id]
access: public
---

# Mobile Project Details

Full-screen pushed detail view (`ProjectDetailsPage.xaml` ->
`Layouts/ProjectDetailsMobileLayout.xaml`, `RowDefinitions="82,*,76"`) with
Android `BottomNavigationView` suppressed.

**Status:** `canary`

## Inside

- Sticky 82dp header with `<back navigation>` and `<project status badge>`
- Scrollable body with `<facts grid>`, `<project description>`,
  `<mobile-adapted owner card>`, `<wrapped skills>`, and `<attachments>`
- Sticky 76dp bottom action bar with `<bookmark button>` and
  `<external SourceLinkButton CTA>`
