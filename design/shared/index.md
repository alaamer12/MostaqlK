# Shared Design Studio Kit

> Single canonical reference for MostaqlK's two-axis color/surface tokens,
> common UI state styles, and interactive URL parameter helpers shared across
> prototype surfaces.

| File                                             | Scope                                                                                               |
| ------------------------------------------------ | --------------------------------------------------------------------------------------------------- |
| [`css/tokens.css`](css/tokens.css)               | Two-axis CSS custom properties (`data-source` hue × `.dark` neutral scale + invariant state colors) |
| [`css/states.css`](css/states.css)               | Shared loading skeleton, empty/error banner, and reduced-motion helper rules                        |
| [`js/studio-controls.js`](js/studio-controls.js) | Shared query-parameter parser (`?source=`, `?theme=`, `?channel=`) and `localStorage` persistence   |
