/* playfile feedback kit — wires every affordance in review screens:
   toasts, bottom sheets, dropdown menus, confirm dialogs.
   Screens DECLARE via data attributes; the kit wires. New pattern needed?
   Add it here once — never paste a second copy into a screen. */
(() => {
	if (window.__pfFeedback) return;
	window.__pfFeedback = true;

	var frame =
		document.querySelector("[data-pf-frame]") ||
		document.querySelector(".pf-frame") ||
		document.body;
	var ICONS = {}; // add project glyphs here if a sheet/menu needs them

	/* ---------- toast ---------- */
	var toastEl, toastTimer;
	function toast(msg, danger) {
		if (!toastEl) {
			toastEl = document.createElement("div");
			toastEl.className = "pf-fb-toast";
			frame.appendChild(toastEl);
		}
		toastEl.textContent = msg;
		toastEl.classList.toggle("danger", !!danger);
		requestAnimationFrame(() => toastEl.classList.add("show"));
		clearTimeout(toastTimer);
		toastTimer = setTimeout(() => toastEl.classList.remove("show"), 2600);
	}

	/* ---------- overlay plumbing (sheets + menus share one backdrop) ---------- */
	var backdrop;
	function ensureBackdrop() {
		if (backdrop) return backdrop;
		backdrop = document.createElement("div");
		backdrop.className = "pf-fb-backdrop";
		backdrop.addEventListener("click", closeOverlays);
		frame.appendChild(backdrop);
		return backdrop;
	}
	function closeOverlays() {
		if (backdrop) backdrop.classList.remove("open");
		document
			.querySelectorAll(".pf-fb-sheet.open, .pf-fb-menu.open")
			.forEach((n) => n.classList.remove("open"));
	}
	function openOverlay(node) {
		ensureBackdrop().classList.add("open");
		node.classList.add("open");
	}

	/* ---------- confirm dialog ---------- */
	function confirmDialog(message, onYes) {
		var wrap = document.createElement("div");
		wrap.className = "pf-fb-confirm-wrap";
		wrap.innerHTML =
			'<div class="pf-fb-confirm" role="alertdialog">' +
			'<p class="pf-fb-confirm-msg"></p>' +
			'<div class="pf-fb-confirm-actions">' +
			'<button class="pf-fb-confirm-no" type="button">Cancel</button>' +
			'<button class="pf-fb-confirm-yes" type="button">Confirm</button>' +
			"</div></div>";
		wrap.querySelector(".pf-fb-confirm-msg").textContent = message;
		frame.appendChild(wrap);
		requestAnimationFrame(() => wrap.classList.add("open"));
		function done(yes) {
			wrap.classList.remove("open");
			setTimeout(() => wrap.remove(), 200);
			if (yes && onYes) onYes();
		}
		wrap.querySelector(".pf-fb-confirm-no").onclick = () => done(false);
		wrap.querySelector(".pf-fb-confirm-yes").onclick = () => done(true);
		wrap.addEventListener("click", (e) => {
			if (e.target === wrap) done(false);
		});
	}

	/* ---------- declarative wiring ---------- */
	document.addEventListener("click", (e) => {
		// data-pf="toast:message" | "toast!:danger message"
		var t = e.target.closest("[data-pf]");
		if (t) {
			var spec = t.getAttribute("data-pf") || "";
			if (spec.indexOf("toast") === 0) {
				var danger = spec.charAt(5) === "!";
				toast(spec.slice(danger ? 6 : 5).replace(/^:/, ""), danger);
			}
		}

		// data-pf-sheet="id" opens; [data-pf-close] closes any open overlay
		var s = e.target.closest("[data-pf-sheet]");
		if (s) {
			var sheet = document.getElementById(s.getAttribute("data-pf-sheet"));
			if (sheet) {
				sheet.classList.add("pf-fb-sheet");
				openOverlay(sheet);
			}
		}
		var m = e.target.closest("[data-pf-menu]");
		if (m) {
			var menu = document.getElementById(m.getAttribute("data-pf-menu"));
			if (menu) {
				menu.classList.add("pf-fb-menu");
				openOverlay(menu);
			}
		}
		if (e.target.closest("[data-pf-close]")) closeOverlays();

		// data-pf-confirm="message" + optional data-pf-onconfirm="fnName"
		var c = e.target.closest("[data-pf-confirm]");
		if (c) {
			var msg = c.getAttribute("data-pf-confirm");
			var fn = c.getAttribute("data-pf-onconfirm");
			confirmDialog(msg, fn ? () => window[fn] && window[fn]() : null);
		}
	});

	/* Escape closes overlays — the one global key the kit owns. */
	document.addEventListener("keydown", (e) => {
		if (e.key === "Escape") closeOverlays();
	});

	window.PF_FEEDBACK = { toast: toast, close: closeOverlays };
})();
