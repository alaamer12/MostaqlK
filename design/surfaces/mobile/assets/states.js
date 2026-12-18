/* playfile state kit — the loading / empty / error surfaces of every screen.

   Contract (references/shared-kits.md + references/url-state.md):
   - window.PF_STATES maps page -> { states: { id: { label, surface? } } }.
     Page name = filename without .html. index.html reads the same table to
     build its state chips, so strip and URL can never disagree.
   - ?state=<id> forces the surface on cold open; invalid values fall to the
     default render silently. Click paths write the URL and render through the
     same code — never a second path.
   - Surfaces come from states.css (.pf-st-*). A skeleton occupies the box the
     arriving content will occupy; chrome never shimmers. Declare only states
     the request can genuinely produce. */
(() => {
	if (window.__pfStates) return;
	window.__pfStates = true;

	/* ==================== THE REGISTRY — fill this in ====================
	   page -> states. Page name = filename without .html. This ONE table
	   drives both ?state= resolution (below) and the gallery's chips
	   (index.html reads window.PF_STATES). Declare only states the screen
	   can genuinely produce; `surface` configs let the kit draw them.

	   surface kinds (drawn by this file, styled by states.css):
	     { kind: "hint",    text, action?, actionLabel?, danger? }
	     { kind: "shimmer", blocks? }
	     { kind: "full",    title, detail, action?, actionLabel?, alert? }

	   States WITHOUT `surface` are bespoke: the screen reads PF.state() inside
	   its own render(). `action`/`data-pf-goto` values starting with "?" write
	   the URL; anything else navigates. */
	window.PF_STATES = window.PF_STATES || {
		// MostaqlK mobile surface — page name = filename without .html.
		// Two families share this folder: the four *-baseline parity screens
		// (dashboard/projects/search/more) and the v4 app screens
		// (v4-home/v4-projects/v4-search/v4-more, split from the old app.html).
		dashboard: {
			states: {
				stopped: { label: "Polling stopped" },
			},
		},
		projects: {
			states: {
				empty: { label: "Empty feed" },
			},
		},
		search: {
			states: {
				results: { label: "Results" },
				empty: { label: "No results" },
			},
		},
		more: { states: {} },
		"v4-home": {
			states: {
				"polling-stopped": { label: "Polling stopped" },
				"sources-open": { label: "Source sheet" },
				"pipeline-open": { label: "Pipeline sheet" },
				"scores-off": { label: "Scores hidden" },
				"me-initials": { label: "Avatar: initials" },
				"me-none": { label: "Avatar: none" },
			},
		},
		"v4-projects": {
			states: {
				empty: { label: "Empty feed" },
				"filters-open": { label: "Filters sheet" },
				"scores-off": { label: "Scores hidden" },
			},
		},
		"v4-search": { states: {} },
		"v4-more": { states: {} },
		"v4-profile": {
			states: {
				guest: { label: "Guest / no profile" },
			},
		},
		"v4-notifications": {
			states: {
				empty: { label: "Empty inbox" },
			},
		},
		"v4-saved": {
			states: {
				empty: { label: "Empty saved" },
			},
		},
	};
	/* ================== end registry — per project ================== */

	var params = new URLSearchParams(location.search);
	var page =
		(location.pathname.split("/").pop() || "index").replace(/\.html$/, "") ||
		"index";
	var registry = (window.PF_STATES || {})[page] || { states: {} };

	/* ---------- helpers every screen may use ---------- */

	// ?filled=<seed> is SEEDED — the same link must draw the same data forever.
	// Bare ?filled uses the default seed; ?filled=17 is a different draw.
	function mulberry(seed) {
		return function () {
			seed |= 0;
			seed = (seed + 0x6d2b79f5) | 0;
			var t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
			t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
			return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
		};
	}
	var filledParam = params.get("filled");
	// bare ?filled -> seed 1; ?filled=17 -> seed 17; absent -> seed 0 (unused).
	var rng = mulberry(
		filledParam === null ? 0 : parseInt(filledParam, 10) || 1,
	);

	// Theme: param first, then remembered identity, then the document default.
	// Screens call PF.applyTheme() after defining their theme mechanism, or use
	// the data-pf-theme hook in feedback.js.
	// Project contract: the remembered theme key is the studio's
	// 'mostaqlk-theme' (same key every screen's pre-paint script reads);
	// ?theme=light|dark still wins on cold open.
	var THEME_KEY = "mostaqlk-theme";

	window.PF = {
		page: page,
		params: params,
		registry: registry,
		state: registry.states[params.get("state") || ""]
			? params.get("state")
			: "",
		filled: !!filledParam,
		rng: rng,
		theme: params.get("theme") || localStorage.getItem(THEME_KEY) || "",
		rememberTheme: function (t) {
			localStorage.setItem(THEME_KEY, t);
		},
	};

	/* ---------- surface renderers (classes live in states.css) ---------- */

	var host = () =>
		document.querySelector("[data-pf-host]") ||
		document.querySelector(".pf-frame") ||
		document.querySelector("main") ||
		document.body;

	function el(html) {
		var d = document.createElement("div");
		d.innerHTML = html;
		return d.firstElementChild;
	}

	function drawHint(cfg) {
		return el(
			'<p class="pf-st-hint' +
				(cfg.danger ? " bad" : "") +
				'"><span class="pf-st-hint-text">' +
				(cfg.text || "") +
				"</span>" +
				(cfg.action
					? '<button class="pf-st-action" data-pf-goto="' + cfg.action + '">' +
						(cfg.actionLabel || "Try again") +
						"</button>"
					: "") +
				"</p>",
		);
	}

	function drawShimmer(cfg) {
		var n = cfg.blocks || 4;
		var html = '<div class="pf-st-shimmer">';
		for (var i = 0; i < n; i++) html += '<span class="pf-st-shim"></span>';
		return el(html + "</div>");
	}

	function drawFull(cfg) {
		return el(
			'<div class="pf-st-full" role="' +
				(cfg.alert ? "alertdialog" : "status") +
				'"><div class="pf-st-full-inner">' +
				'<div class="pf-st-illus"></div>' +
				'<p class="pf-st-full-title">' +
				(cfg.title || "") +
				'</p><p class="pf-st-full-detail">' +
				(cfg.detail || "") +
				"</p>" +
				(cfg.action
					? '<button class="pf-st-action" data-pf-goto="' + cfg.action + '">' +
						(cfg.actionLabel || "Try again") +
						"</button>"
					: "") +
				"</div></div>",
		);
	}

	var DRAW = { hint: drawHint, shimmer: drawShimmer, full: drawFull };

	function drawSurface(cfg) {
		var s = cfg && cfg.surface;
		if (!s || !DRAW[s.kind]) return false;
		var node = DRAW[s.kind](s);
		var h = host();
		h.appendChild(node);
		h.classList.add("pf-st-active");
		return true;
	}

	/* Retry/action buttons inside surfaces navigate or re-render through the
	   same URL path — never a private code path. */
	document.addEventListener("click", function (e) {
		var b = e.target.closest("[data-pf-goto]");
		if (!b) return;
		var href = b.getAttribute("data-pf-goto");
		if (href.charAt(0) === "?") {
			location.search = href.slice(1);
		} else {
			location.href = href;
		}
	});

	/* Auto-draw: a declared state with a surface config renders itself on load.
	   States without `surface` are the screen's own job — it reads PF.state()
	   inside render(). */
	if (PF.state && registry.states[PF.state].surface) {
		drawSurface(registry.states[PF.state]);
	}
})();
