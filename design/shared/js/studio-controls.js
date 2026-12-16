export function readStudioParams(search = window.location.search) {
  const params = new URLSearchParams(search);
  return {
    source: params.get('source') || localStorage.getItem('mostaqlk-source') || 'mostaql',
    theme: params.get('theme') || localStorage.getItem('mostaqlk-theme') || 'light',
    channel: params.get('channel') || 'all',
  };
}

export function buildPreviewUrl(basePath, { source, theme, extraQuery }) {
  const url = new URL(basePath, window.location.href);
  if (source) url.searchParams.set('source', source);
  if (theme) url.searchParams.set('theme', theme);
  if (extraQuery) {
    const extra = new URLSearchParams(extraQuery);
    for (const [k, v] of extra.entries()) {
      url.searchParams.set(k, v);
    }
  }
  return url.pathname + url.search;
}
