# profile-mobile-layout-implementer

## Asked to do
Create the two mobile-side files for the v4 profile entry form — `Features/Profile/Views/Layouts/ProfileMobileLayout.xaml`
and `.xaml.cs` — matching the binding surface of the Windows layout the parent had already written, with no
other file touched.

## Done
- `Features/Profile/Views/Layouts/ProfileMobileLayout.xaml` (209 lines) — single-column profile form: header
  band («ملفي» + hint + source chip), shimmer loading state, the «ما لا تعرفه المنصة عنك» section, skill chips
  with a × remove affordance, the add-skill row, the two explanatory paragraphs, the three in-place editable
  fact cells stacked vertically, the status line, and the footer save row.
- `Features/Profile/Views/Layouts/ProfileMobileLayout.xaml.cs` (22 lines) — parameterless ctor + view-model ctor,
  back-to-projects handler.

## Units reused
`ds:PressableButton`, `ds:ShimmerBox`. No new control was introduced; `docs/UNITS.md` was updated by the parent
in the same commit (AGENTS.md requires the row to land with the task).

## Decisions made
- No `SourceRail` and no `components:AppIcon` chevron on mobile: the mobile shell owns its own sidebar, and the
  back affordance follows `ProjectDetailsMobileLayout`'s text button instead.
- `TextMuted` for the back control rather than `BrandLink`, to stay inside the token set the parent enumerated.
- Cells stack vertically (one per row) and the skill `Entry` is fluid (`Grid` `*,Auto`) instead of the Windows
  layout's fixed `WidthRequest`, because a phone has no room for a three-column cell row.
- The sections whose data has never been read (site facts, read log, session-gated numbers, charts,
  completeness ring) are absent, not empty — R6.9/D11, the same rule the Windows layout follows.

## Verification (by the parent, after the agent returned)
- `dotnet build -f net10.0-windows10.0.19041.0` → 0 warnings, 0 errors, with XamlC compile-time binding checks
  on `x:DataType`, which is what actually proves every binding path exists.
- `powershell -File tools\quality-gate.ps1 -Build` → PASSED (5 steps): ParserTests 649/0, CrashPathTests pass,
  repo-wide format pass, canary + stable builds 0/0.
- Grep sweep of both layouts: no `AppThemeBinding`, no inline hex literal, no `"mostaql"`/`"nafezly"` literal
  in shared code.
- Line endings normalized to CRLF before staging.

## Files touched
`Features/Profile/Views/Layouts/ProfileMobileLayout.xaml`, `Features/Profile/Views/Layouts/ProfileMobileLayout.xaml.cs`
(created only — no existing file was edited by this agent).
