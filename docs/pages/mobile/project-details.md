# Mobile: Project Details (`project-details`)

> Full-screen pushed detail view (`RowDefinitions="82,*,76"`) with Android `BottomNavigationView` suppressed.

- **Host & Layout:** `ProjectDetailsPage.xaml` -> `Layouts/ProjectDetailsMobileLayout.xaml`
- **Route / Flag:** `--default-page=project-details --project-id=<id>` · **Status:** `canary`
- **Behavior:** Sticky header with back nav, scrollable facts grid + description + mobile-adapted owner card + wrapped skills + attachments, and 76dp sticky bottom action bar (bookmark + external `SourceLinkButton` CTA).
