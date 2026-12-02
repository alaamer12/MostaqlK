# Admin UI build fixer

## Goal

Fix the Admin-owned Razor/C# compilation defects reported in `.repertoire/progress/phase2-admin-full-build.log` without changing backend, Engine, Program, contracts, packages, routes, chart positions, states, accessibility behavior, tests, or real service calls.

Skills used: `using-agent-skills` and `implement` (read in full before editing).

## Changes

### `src/MostaqlK.Admin/Components/AdminFilterBar.razor`

- Replaced malformed inline `@onchange` lambdas containing nested string literals with named `ChangeEventArgs` handlers at lines 7, 17, 21, and 27.
- Added null-safe handlers at lines 54-64. Source and cohort fallback strings and UTC date parsing semantics are unchanged.

### `src/MostaqlK.Admin/Components/AdminPageFilters.razor`

- Replaced every malformed inline `Set("key", ...)` callback at lines 14, 27, 33-34, 38-42, 47, 51, 55-56, 60-61, and 65-66 with named `ChangeEventArgs` handlers.
- Added the 15 key-specific handlers at lines 129-143 and the shared value conversion at line 145. Each handler still calls `Set(key, value)` and `FilterChanged`; no filter key or scope changed.

### `src/MostaqlK.Admin/Components/AdminChartPanel.razor`

- Replaced the chart width literal at line 47 with the `ChartWidth` constant declared at line 85, avoiding the reported Razor expression parse site while preserving `100%` width.
- Fixed the switch-expression fallback at line 120 from `_ = []` to `_ => []`.
- Disambiguated all chart types at lines 202-205 with `ApexCharts.ChartType`.
- Replaced axis-title `Title` objects with `AxisTitle` at lines 242, 274-275, and 279.
- Fixed the decimal distribution maximum at line 378 by using a decimal empty fallback and taking `.Max()` before `Math.Max`.

### `src/MostaqlK.Admin/Pages/Account/Login.razor`

- Removed the `[SupplyParameterFromForm]` property initializer that caused BL0008; `Model` is now nullable at lines 29-30.
- Added the null-coalescing `FormModel` accessor at line 35 and initialized it during `OnInitialized` at line 42.
- Pointed the SSR `EditForm`, MudBlazor bindings, and sign-in call at `FormModel` at lines 13-18 and 54-55. The existing `Model.Email`/`Model.Password` form field names, return-URL validation, Identity call, and failure behavior remain intact.

## API grounding

Installed package XML used:

- `C:\Users\karim\.nuget\packages\blazor-apexcharts\8.0.0\lib\net10.0\Blazor-ApexCharts.xml`
  - `ApexChart<T>.Width`/`Height`: lines 60-65.
  - `ApexChart<T>.ChartId`: lines 460-462.
  - `XAxis.Title`: lines 7490-7492.
  - `YAxis.Title`, `SeriesName`, and `Opposite`: lines 8152-8165 and 8187-8189.
  - `AxisTitle` and `AxisTitle.Text`: lines 8193-8219.
  - `ChartType`: line 8341.
  - Package README chart usage: lines 75-93.
- `C:\Users\karim\.nuget\packages\mudblazor\9.14.0\lib\net10.0\MudBlazor.xml`
  - `MudComponentBase.UserAttributes`: lines 2559-2565.
  - `MudDialog.Visible`/`VisibleChanged`: lines 16101-16114.
  - `MudDialogProvider.DefaultFocus`: lines 16353-16359.
  - `MudNumericField<T>.Min`/`Max`/`Step`: lines 21497-21520.
  - `DialogOptions` accessibility and behavior properties: lines 35701-35780.
  - `MudBlazor.Align` and `MudBlazor.Size`: lines 31927 and 32908.
- `_Imports.razor` was reviewed: the removed `MudBlazor.LabelPosition` alias is absent, and the remaining `Color`, `Align`, `Size`, and ApexCharts `Theme` aliases resolve to installed types. No import edit was needed.

## Static verification

- Read all 37 owned Razor files fully.
- Scanned every owned `@code` block for balanced `()`, `[]`, and `{}` while ignoring strings/comments: 0 delimiter errors.
- Searched for the old malformed event-callback forms, unqualified `ChartType`, `new Title` axis assignments, `_ = []`, `LabelPosition`, and the Login model initializer: no remaining matches.
- Checked named Razor event handlers: 50 method handlers resolved; the remaining `ResetRequested` match is the declared `EventCallback` parameter, not a missing method.
- Counted 13 `@page` directives: 11 frozen Admin navigation routes plus the root redirect and login page.
- Counted 20 `new("chart-...")` definitions in `AdminPageCatalog.cs`.
- No build, test, publish, restore, network, credential, or real-data operation was run.

## Not changed / blockers

- No package or project-file edits, Engine edits, backend/Program/contract edits, route removals, chart removals, test removals, or component stubs.
- No new reusable UI unit was introduced, so `docs/UNITS.md` did not need an update.
- Compiler confirmation is intentionally pending the parent's serialized Admin build. Static checks found no remaining instance of the reported UI-owned error patterns; any residual compiler diagnostic requires that parent build.
