# MostaqlK Admin — UI Stack & Charting Architecture

> **Target Stack:** **.NET 10 Blazor (Interactive Server)** + **`MudBlazor`** (UI Shell, Layout, Forms, DataGrids) + **`Blazor-ApexCharts`** (v8.x, Interactive Data Visualizations).
> **Design System:** Calm Sea Tonal Ramp (`#15333E` Rail, `#EAF1F3` Canvas, `#F6FAFB` Surface, `#1C6B7C` Accent, `Plus Jakarta Sans` + `JetBrains Mono`).

---

## 1. UI Component Library Evaluation

The `MostaqlK.Admin` dashboard requires **fast Developer Experience (DX)**, a clean out-of-the-box visual aesthetic without heavy custom CSS utility wrangling, and support for **11 analytical pages** containing advanced visualizations (24×7 Heatmaps, Bubble/Scatter Matrices, Survival Curves, BoxPlots, and Funnels).

| Library | Developer Experience (DX) | Out-of-the-Box Aesthetic | Built-in Charting Fit | Licensing |
| :--- | :--- | :--- | :--- | :--- |
| **MudBlazor** | **Fastest & cleanest** (pure C# API, strong docs) | High — easy to map Calm Sea tokens via `MudTheme` | Basic only (no Heatmap, Scatter, or BoxPlot) | Free (MIT) |
| **Syncfusion Blazor** | Fast, though heavier API surface | High (Fluent, Material, Tailwind themes) | **Complete** (Heatmap, Scatter, BoxPlot, Enterprise Grid) | Free Community License (< \$1M revenue) |
| **Radzen Blazor** | Very fast and direct | Practical / enterprise-leaning | Moderate (no native Heatmap) | Free (MIT) |
| **Fluent UI Blazor** | Clean and lightweight | High (Microsoft / Azure style) | None (requires external charting library) | Free (MIT) |
| **Telerik UI for Blazor** | Excellent | Excellent | Complete | Commercial (Paid) |

### Architectural Decision

* **Primary Stack (Selected): `MudBlazor` + `Blazor-ApexCharts`**
  * **MudBlazor** powers the application shell: collapsible sidebar rail, top bar, segmented state switcher, data tables, filters, and settings forms.
  * **Blazor-ApexCharts** powers all market intelligence visualizations. It is widely recommended within the MudBlazor ecosystem as the go-to charting companion and officially supports **.NET 10**.
* **Fallback Alternative:** **`Syncfusion Blazor`** if a single-vendor suite is ever preferred over combining two libraries.

---

## 2. Analytics Catalog to `Blazor-ApexCharts` Mapping

`Blazor-ApexCharts` (v8.0+ / ApexCharts core 8.8) covers **100%** of the visualizations specified in `mostaqlk_complete_market_intelligence_analytics_catalog.md`:

| `MostaqlK.Admin` Analytics Feature | `Blazor-ApexCharts` Chart Type | Notes |
| :--- | :--- | :--- |
| **24×7 Activity Heatmap** (`/admin/timing`) | `Heatmap` | Custom color ranges + Canvas renderer for smooth performance |
| **Blue-Ocean Opportunity Matrix** (`/admin/skills`) | `Bubble` / `Scatter` | Bubble size = project volume, color = fill rate |
| **Survival Curves & Proposal Velocity** (`/admin/lifecycle`) | `Line` (`Stepline` for Kaplan-Meier) & `Area` | Supports vertical annotations for the *Golden Window* cutoff |
| **Time-to-Hire ($P_{25}, P_{50}, P_{75}, P_{90}$)** (`/admin/lifecycle`) | `BoxPlot` / `RangeBar` | Native quantile distribution visualization |
| **Status Conversion Funnel** (`/admin/lifecycle`) | `Funnel` | Supported natively (added in v7.1.0+) |
| **Bidder Quality Mix & Tier Migration** (`/admin/freelancers`, `/admin/economics`) | `Bar` / `Area` (100% Stacked) | Clear tier-by-tier composition breakdown |
| **Seriousness Score Distribution** (`/admin/scoring`) | `Histogram` / `Bar` | Native histogram support |
| **Posted vs. Awarded GMV & DOM Drift** (`/admin/economics`, `/admin/telemetry`) | `Mixed` (Bar + Line) & Sparklines | Multi-axis support for volume vs. rate percentages |

### Licensing & Performance Notes

* **Free Core:** All chart types, customization options, Canvas rendering, and real-time updates are **100% free with no watermarks**. Commercial licensing applies only to 7 optional enterprise add-ons (e.g., `ContextMenu`, `Storyboard`, `Ink`, `Link/Crossfilter`), none of which are required for `MostaqlK.Admin`.
* **Canvas Renderer:** Setting `Chart.Renderer` to `Auto` or `Canvas` keeps dense charts (such as the 24×7 Heatmap or high-density Scatter plots) responsive without bloating the DOM.

---

## 3. Compatibility & Integration with `MudBlazor`

`MudBlazor` and `Blazor-ApexCharts` work together cleanly in **Blazor Interactive Server** with no CSS or JavaScript conflicts.

### Resolving Enum Name Collisions

Both libraries define 5 identically named enums: `Color`, `Align`, `Size`, `LabelPosition`, and `Theme`. To prevent ambiguous reference compiler errors across `.razor` pages, add global aliases once in `Components/_Imports.razor`:

```razor
@using MudBlazor
@using ApexCharts

@* Resolve enum naming collisions cleanly *@
@using Color = MudBlazor.Color
@using Align = MudBlazor.Align
@using Size = MudBlazor.Size
@using LabelPosition = MudBlazor.LabelPosition
@using Theme = ApexCharts.Theme
```

---

## 4. The 3-Layer Chart Customization Model

There is no proprietary query language required to control `Blazor-ApexCharts`. Full customization is achieved through **three complementary layers**, depending on how fine-grained the requirement is:

### Layer 1: Strongly-Typed C# Configuration (~90% of use cases)

Every `ApexCharts.js` option is exposed via strongly-typed C# classes inside `ApexChartOptions<T>`. This covers Calm Sea palette colors, `Plus Jakarta Sans` typography, stroke curves, vertical/horizontal annotations, and built-in visual effects like **line glow (`DropShadow`)**:

```csharp
var options = new ApexChartOptions<VelocityPoint>
{
    Chart = new Chart
    {
        FontFamily = "'Plus Jakarta Sans', sans-serif",
        DropShadow = new DropShadow
        {
            Enabled = true,
            Top = 0,
            Left = 0,
            Blur = 6,
            Color = "#7ED4E2",
            Opacity = 0.65
        }
    },
    Stroke = new Stroke
    {
        Curve = Curve.Smooth,
        Width = 3
    },
    Colors = new List<string> { "#1C6B7C", "#7ED4E2" }
};
```

### Layer 2: CSS Targeting on SVG Elements (Per-Series Visual Polish)

When using the default SVG renderer, charts render as standard DOM SVG nodes with predictable class names (`.apexcharts-series`, `.apexcharts-line`, etc.). Individual series can be styled directly in CSS—for example, applying a glow effect to **only one specific line**:

```css
/* Apply glow exclusively to the "Awarded" series path */
.apexcharts-series[seriesName="Awarded"] path {
    filter: drop-shadow(0 0 8px rgba(126, 212, 226, 0.85));
}
```

> **Note:** CSS SVG filters apply to the SVG renderer. For charts switched to the `Canvas` renderer for high data density, rely on Layer 1 (`DropShadow` in C#).

### Layer 3: Inline JavaScript Formatters & Razor Interactivity

For browser-side dynamic formatting (such as currency axes or custom data labels), `Blazor-ApexCharts` allows passing small JavaScript formatter functions directly inside C# options:

```csharp
options.Yaxis = new List<YAxis>
{
    new YAxis
    {
        Labels = new YAxisLabels
        {
            Formatter = @"function (val) { return '$' + val.toFixed(0); }"
        }
    }
};
```

For rich hover cards and user interactions, **no JavaScript is needed**:

* **Custom Razor Tooltips:** Use `<ApexPointTooltip>` to render arbitrary Razor/HTML markup (e.g., showing `project_count`, `median_budget_usd`, and `fill_rate_pct` together on hover).
* **C# Click Events:** Bind `OnDataPointSelection` to trigger Blazor C# handlers directly (e.g., filtering a `MudDataGrid` or navigating to a project detail view when clicking a chart point).

### Customization Boundaries

The only scenario beyond `Blazor-ApexCharts` is inventing a completely non-standard chart geometry or bespoke 60fps physics animations (which would require raw `D3.js` or custom HTML5 Canvas). All standard and analytical visualizations in `MostaqlK.Admin` are fully covered by the three layers above.

---

## 5. MudBlazor Styling Architecture & CSS Strategy

MudBlazor's styling engine generates `:root` CSS variables automatically from C# (`--mud-palette-primary`, `--mud-drawer-width-left`, etc.). Styling in `MostaqlK.Admin` follows **four clear layers**, avoiding CSS specificity conflicts while preserving fast DX.

### Layer 1: Global `MudTheme` in C# (~80% of styling)

Define the **Calm Sea** design tokens once in a `MudTheme` object and pass it to `<MudThemeProvider Theme="_mostaqlkTheme" />` in `MainLayout.razor`. Updating a color or dimension here propagates across all 11 admin pages automatically:

```csharp
private readonly MudTheme _mostaqlkTheme = new()
{
    PaletteLight = new PaletteLight()
    {
        Primary = "#1C6B7C",          // Calm Ocean Accent
        PrimaryDarken = "#155766",    // Hover
        Background = "#EAF1F3",       // Sea-Mist Canvas
        Surface = "#F6FAFB",          // Sea-Foam Paper
        DrawerBackground = "#15333E", // Deep Calm Sea Rail
        DrawerText = "#DFECEF",
        DrawerIcon = "#8FAFB8",
        TextPrimary = "#16323B",
        TextSecondary = "#46636C",
        LinesDefault = "rgba(21, 52, 62, 0.08)"
    },
    LayoutProperties = new LayoutProperties()
    {
        DrawerWidthLeft = "280px",
        DrawerMiniWidthLeft = "76px",
        AppbarHeight = "68px",
        DefaultBorderRadius = "12px"
    },
    Typography = new Typography()
    {
        Default = new DefaultTypography()
        {
            FontFamily = ["Plus Jakarta Sans", "sans-serif"],
            FontSize = "15.5px"
        }
    }
};
```

### Layer 2: Component Props & Built-in Utility Classes (`.razor` markup)

Use MudBlazor parameters and built-in spacing/flex utilities directly in `.razor` files without writing CSS:

* **Component Parameters:** `<MudPaper Elevation="0" Outlined="true">` for flat, zero-glare surfaces; `<MudGrid>` and `<MudItem lg="6" xs="12">` for responsive layouts.
* **Built-in Utilities:** `pa-6`, `px-4`, `mb-4`, `gap-6`, `d-flex`, `align-center`, `justify-space-between`, `rounded-xl`.
* **One-off Inline `Style` / `Class`:** Reserved for rare, single-element tweaks (e.g., `Style="max-width: 68ch;"`). Avoid repeating inline styles across pages.

### Layer 3: Global CSS (`wwwroot/app.css`)

Use `app.css` for reusable custom design elements that `MudTheme` does not expose—such as flat tonal placeholder zones (`.wf-zone`), custom scrollbars, or removing default uppercase button text. MudBlazor's `:root` variables can be referenced directly (`var(--mud-palette-primary)`):

```css
/* wwwroot/app.css — available globally without ::deep */
.wf-zone {
    background-color: #E2ECEF;
    border-radius: 16px;
    padding: 28px;
}
```

### Layer 4: Scoped CSS (`Component.razor.css` + `::deep`)

Blazor CSS isolation keeps styles strictly scoped to a single component. Because MudBlazor components render internal child elements, wrap the component in a standard HTML container (`<div>`) and use the `::deep` combinator to target internal `.mud-*` classes:

```css
/* AdminSidebar.razor.css — scoped only to the sidebar */
.sidebar-wrap ::deep .mud-nav-link.active {
    background-color: #234E5D;
    border-radius: 12px;
    font-weight: 700;
}
```

### Comparison: MudBlazor Native vs. Inline `.razor` vs. External CSS

| Approach | Where It Lives | Best Used For | Trade-Offs |
| :--- | :--- | :--- | :--- |
| **MudBlazor Native (`MudTheme` + Props)** | C# + `.razor` attributes | **80% of UI:** palette, fonts, layout, spacing, cards, grids | Limited to properties exposed by MudBlazor |
| **Inline `.razor` (`Style` / `Class`)** | Directly on tags in `.razor` | Rare one-off tweaks (`max-width`, quick utility classes) | Hard to maintain if repeated; no `:hover` or `@media` |
| **Global CSS (`wwwroot/app.css`)** | Single global stylesheet | Reusable custom patterns (`.wf-zone`, scrollbars, global overrides) | Applies globally; requires clean naming |
| **Scoped CSS (`*.razor.css`)** | Per-component stylesheet | Page-specific visual overrides (e.g., active sidebar pill) | Requires `::deep` inside a wrapper element for `.mud-*` |

### Note on Tailwind CSS

MudBlazor's `<MudGrid>` and built-in utility classes cover the responsive layout needs of the `MostaqlK.Admin` wireframe, so **Tailwind CSS is not required**. If Tailwind is ever added alongside MudBlazor, disable Tailwind Preflight (`corePlugins: { preflight: false }`) to prevent it from resetting MudBlazor's base styles.

### Golden Rule for `MostaqlK.Admin` Styling

1. Put all brand colors, fonts, and shell dimensions in **`MudTheme`**.
2. Use **MudBlazor Props & Utility Classes** inside `.razor` for layout and spacing.
3. Add reusable custom surfaces/tokens to **`wwwroot/app.css`**.
4. Use **`*.razor.css` with `::deep`** only for isolated, component-specific overrides.