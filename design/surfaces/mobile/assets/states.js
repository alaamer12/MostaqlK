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
		// The v4 app screens (home/projects/search/more tabs + pushed
		// profile/notifications/project-details/info/saved screens).
		"home": {
			states: {
				// Bespoke: the page renders .pf-skel rows inside its own feed —
				// chrome stays put, only the arriving region shimmers.
				loading: { label: "Loading (skeleton)" },
				error: {
					label: "Load error",
					surface: {
						kind: "full", alert: true, icon: "fa-triangle-exclamation",
						title: "تعذر تحميل المشاريع",
						detail: "فشل الاتصال بالمنصات — تحقق من الشبكة ثم أعد المحاولة.",
						action: "?", actionLabel: "إعادة المحاولة",
					},
				},
				offline: {
					label: "Offline (archive)",
					surface: {
						kind: "hint", icon: "fa-wifi-slash",
						text: "لا يوجد اتصال — يتم عرض الأرشيف المحلي حتى عودة الشبكة.",
						action: "?", actionLabel: "إعادة المحاولة",
					},
				},
				"polling-stopped": { label: "Polling stopped" },
				"sources-open": { label: "Source sheet" },
				"pipeline-open": { label: "Pipeline sheet" },
				"scores-off": { label: "Scores hidden" },
				"me-initials": { label: "Avatar: initials" },
				"me-none": { label: "Avatar: none" },
			},
		},
		"projects": {
			states: {
				// Bespoke: skeleton rows inside the feed list only.
				loading: { label: "Loading (skeleton)" },
				error: {
					label: "Load error",
					surface: {
						kind: "full", alert: true, icon: "fa-triangle-exclamation",
						title: "تعذر تحديث المشاريع",
						detail: "حدث خطأ أثناء جلب المشاريع من المنصات.",
						action: "?", actionLabel: "إعادة المحاولة",
					},
				},
				empty: { label: "Empty feed" },
				"filters-open": { label: "Filters sheet" },
				"scores-off": { label: "Scores hidden" },
			},
		},
		"search": { states: {} },
		"more": { states: {} },
		"profile": {
			states: {
				guest: { label: "Guest / no profile" },
			},
		},
		"notifications": {
			states: {
				empty: { label: "Empty inbox" },
			},
		},
		"saved": {
			states: {
				empty: { label: "Empty saved" },
			},
		},
		"project-details": {
			states: {
				"not-found": { label: "Project not found" },
			},
		},
		"info": { states: {} },
		"onboarding": { states: {} },
		"profile-edit": { states: {} },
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
				'">' +
				(cfg.icon
					? '<span class="pf-st-hint-icon"><i class="fa-solid ' + cfg.icon + '"></i></span>'
					: "") +
				'<span class="pf-st-hint-text">' +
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
				'<div class="pf-st-illus">' +
				(cfg.icon ? '<i class="fa-solid ' + cfg.icon + '"></i>' : "") +
				"</div>" +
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

	/* ---------- States toolbox — review aid, not product UI ----------
	   A floating pill on every screen that mounts [data-pf-host] and declares
	   states. Lists "default" + each declared state; picking one writes
	   ?state= through the same URL path the gallery chips use. */
	(function toolbox() {
		if (!document.querySelector("[data-pf-host]")) return;
		var states = registry.states || {};
		var ids = Object.keys(states);
		if (!ids.length) return;

		var hasNav = !!document.querySelector(".bottom-nav");
		var fabBottom = hasNav ? "96px" : "22px";

		var fab = document.createElement("button");
		fab.type = "button";
		fab.className = "pf-toolbox-fab";
		fab.textContent = "States";
		fab.style.bottom = fabBottom;
		fab.setAttribute("aria-expanded", "false");

		var scrim = document.createElement("div");
		scrim.className = "pf-toolbox-scrim";

		var sheet = document.createElement("div");
		sheet.className = "pf-toolbox-sheet";

		function row(label, id, isDefault) {
			var b = document.createElement("button");
			b.type = "button";
			b.className = "pf-toolbox-row" + (!isDefault && PF.state === id ? " on" : "") + (isDefault && !PF.state ? " on" : "");
			b.innerHTML =
				"<span>" + label + '</span><span class="pf-tick">' +
				((isDefault && !PF.state) || (!isDefault && PF.state === id) ? "✓" : "") +
				"</span>";
			b.addEventListener("click", function () {
				var p = new URLSearchParams(location.search);
				if (isDefault) p.delete("state");
				else p.set("state", id);
				location.search = p.toString();
			});
			return b;
		}

		var grip = document.createElement("div");
		grip.className = "pf-toolbox-grip";
		sheet.appendChild(grip);

		var title = document.createElement("div");
		title.className = "pf-toolbox-title";
		title.textContent = "حالات الصفحة — " + PF.page;
		sheet.appendChild(title);
		sheet.appendChild(row("الافتراضي", "", true));
		ids.forEach(function (id) {
			sheet.appendChild(row(states[id].label || id, id, false));
		});
		var note = document.createElement("div");
		note.className = "pf-toolbox-note";
		note.textContent = "تجربة فقط — نفس روابط ?state= بتاعة المعرض.";
		sheet.appendChild(note);

		function setOpen(open) {
			sheet.classList.toggle("open", open);
			scrim.classList.toggle("open", open);
			fab.setAttribute("aria-expanded", String(open));
		}
		fab.addEventListener("click", function () { setOpen(!sheet.classList.contains("open")); });
		scrim.addEventListener("click", function () { setOpen(false); });

		document.body.appendChild(fab);
		document.body.appendChild(scrim);
		document.body.appendChild(sheet);
	})();
})();
