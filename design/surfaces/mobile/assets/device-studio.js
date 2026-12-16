/* playfile device-studio kit - mounts the mobile/tablet simulator shell
   around #app-root, then runs the shell behavior. Third shared kit next to
   states.* and feedback.*; copied into a mobile/tablet surface's assets/.

   Contract (references/shared-kits.md):
   - A device screen is a plain page whose body holds <div id="app-root">; this
     kit wraps it in the studio chrome (toolbar, pan/zoom canvas, device frame,
     status bar, home indicator) and moves #app-root inside #sim-screen.
   - The shell markup and .sim-* behavior below are vendored from the starter
     template - treat them as DO NOT EDIT, like the template's own banners say.
     Screens style and script only what lives inside #app-root.
   - Reviewer chrome params (not screen states, not registry entries):
       ?device=<id>          iphone-16-pro | iphone-16-pro-max | iphone-se |
                             galaxy-s24 | pixel-9 | ipad-mini | ipad-air-11 |
                             ipad-pro-13 | galaxy-tab-s9
       ?orientation=...      portrait | landscape
     Device/orientation/framed-ness otherwise persist in localStorage
     (sim_device_studio_v3) across screens, like the remembered theme. */
(function () {
	if (window.__pfDeviceStudio) return;
	window.__pfDeviceStudio = true;

	var appRoot = document.getElementById("app-root");
	if (!appRoot) return; // not a device screen - kit stays inert

	// Surface host for the states kit + the panzoom-exclude hook the shell
	// toggles in Hand mode. Markup may already carry it; ensure it here.
	appRoot.setAttribute("data-pf-host", "");

	var tpl = document.createElement("template");
	tpl.innerHTML = `<div class="sim-shell" id="sim-shell">

    <!-- ==================== TOP STUDIO TOOLBAR ==================== -->
    <header class="sim-toolbar" id="sim-toolbar" role="toolbar" aria-label="Device Preview Controls">
      <!-- 1. Device Dropdown -->
      <div class="sim-dropdown-wrap" id="sim-device-dropdown">
        <button type="button" class="sim-btn sim-dropdown-trigger" id="sim-device-trigger" aria-haspopup="listbox" aria-expanded="false">
          <span id="sim-trigger-icon"><i data-lucide="smartphone"></i></span>
          <span id="sim-trigger-name">iPhone 16 Pro</span>
          <span class="sim-dim-badge" id="sim-trigger-dim">393×852</span>
          <i data-lucide="chevron-down"></i>
        </button>
        <div class="sim-dropdown-menu" id="sim-device-menu" role="listbox" aria-label="Select Device"></div>
      </div>

      <div class="sim-divider"></div>

      <!-- 2. Framed / Frameless -->
      <div class="sim-segmented" role="group" aria-label="Display Mode">
        <button type="button" class="sim-seg-btn sim-active" id="sim-btn-framed" title="Framed Mode (F)">
          <i data-lucide="frame"></i>
          <span>Framed</span>
        </button>
        <button type="button" class="sim-seg-btn" id="sim-btn-frameless" title="Frameless Mode (F)">
          <i data-lucide="maximize-2"></i>
          <span>Frameless</span>
        </button>
      </div>

      <div class="sim-divider"></div>

      <!-- 3. Orientation & Status Bar -->
      <div class="sim-group">
        <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-rotate" title="Rotate Orientation (R)" aria-label="Rotate Orientation">
          <i data-lucide="rotate-ccw"></i>
        </button>
        <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-statusbar" title="Toggle Status Bar (S)" aria-label="Toggle Status Bar">
          <span id="sim-statusbar-icon"><i data-lucide="panel-top"></i></span>
        </button>
      </div>

      <div class="sim-divider"></div>

      <!-- 4. Hand Tool & Zoom Controls -->
      <div class="sim-group">
        <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-hand" title="Hand / Pan Tool (Hold Space)" aria-label="Toggle Hand Mode">
          <i data-lucide="hand"></i>
        </button>
        <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-zoom-out" title="Zoom Out (-)" aria-label="Zoom Out">
          <i data-lucide="minus"></i>
        </button>

        <div class="sim-dropdown-wrap" id="sim-zoom-dropdown">
          <button type="button" class="sim-btn sim-dropdown-trigger" id="sim-zoom-trigger" aria-haspopup="listbox" aria-expanded="false" title="Zoom Level">
            <span class="sim-zoom-readout" id="sim-zoom-label">100%</span>
            <i data-lucide="chevron-down"></i>
          </button>
          <div class="sim-dropdown-menu sim-zoom-menu" id="sim-zoom-menu" role="listbox" aria-label="Select Zoom Level"></div>
        </div>

        <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-zoom-in" title="Zoom In (+)" aria-label="Zoom In">
          <i data-lucide="plus"></i>
        </button>
        <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-fit" title="Fit &amp; Center (0)" aria-label="Fit and Reset View">
          <i data-lucide="scan"></i>
        </button>
      </div>

      <div class="sim-divider"></div>

      <!-- 5. Studio Theme & Hide Toolbar -->
      <div class="sim-group">
        <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-theme" title="Toggle Studio Theme" aria-label="Toggle Studio Theme">
          <span id="sim-theme-icon"><i data-lucide="moon"></i></span>
        </button>
        <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-hide" title="Hide Toolbar (H)" aria-label="Hide Toolbar">
          <i data-lucide="eye-off"></i>
        </button>
      </div>
    </header>

    <!-- ==================== INFINITE PAN & ZOOM STAGE ==================== -->
    <main class="sim-stage" id="sim-stage">
      <!-- Panzoom Controlled Layer -->
      <div class="sim-canvas-layer" id="sim-canvas-layer">
        <!-- Isolated 90deg Rotation Layer -->
        <div class="sim-device-rotator" id="sim-device-rotator">
          <div class="sim-device" id="sim-device" data-sim-style="dynamic-island">
            <!-- Hardware Side Buttons -->
            <div class="sim-hw-btn sim-hw-vol-up"></div>
            <div class="sim-hw-btn sim-hw-vol-dn"></div>
            <div class="sim-hw-btn sim-hw-power"></div>

            <!-- Classic Device Hardware Elements (iPhone SE) -->
            <div class="sim-classic-speaker"></div>
            <div class="sim-classic-home"></div>

            <!-- Device Screen -->
            <div class="sim-screen" id="sim-screen">
              <!-- Hand-Mode Pan Overlay -->
              <div class="sim-hand-overlay" id="sim-hand-overlay"></div>

              <!-- Camera Cutout -->
              <div class="sim-cutout"></div>

              <!-- Realistic Status Bar (Strictly LTR across top edge) -->
              <div class="sim-statusbar" id="sim-statusbar" dir="ltr" aria-hidden="true">
                <span id="sim-clock">9:41</span>
                <div class="sim-status-icons">
                  <svg width="15" height="11" viewBox="0 0 15 11" fill="currentColor">
                    <rect x="0" y="7" width="2.4" height="4" rx="0.8"/>
                    <rect x="4" y="5" width="2.4" height="6" rx="0.8"/>
                    <rect x="8" y="2.5" width="2.4" height="8.5" rx="0.8"/>
                    <rect x="12" y="0" width="2.4" height="11" rx="0.8"/>
                  </svg>
                  <svg width="14" height="11" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round">
                    <path d="M5 12.55a11 11 0 0 1 14.08 0"/>
                    <path d="M8.53 16.11a6 6 0 0 1 6.95 0"/>
                    <circle cx="12" cy="19.5" r="1.2" fill="currentColor"/>
                  </svg>
                  <svg width="22" height="11" viewBox="0 0 24 12" fill="none">
                    <rect x="1" y="1" width="19" height="10" rx="2.5" stroke="currentColor" stroke-width="1.5"/>
                    <rect x="3" y="3" width="15" height="6" rx="1" fill="currentColor"/>
                    <path d="M21.5 4.2v3.6" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/>
                  </svg>
                </div>
              </div>

              <div id="sim-applroot-slot"></div>

              <!-- Home Indicator -->
              <div class="sim-home-indicator" aria-hidden="true"></div>
            </div>
          </div>
        </div>
      </div>

      <!-- Subtle Canvas Mini-HUD (Bottom-Left) -->
      <div class="sim-canvas-hud panzoom-exclude" id="sim-canvas-hud" aria-label="Canvas Status">
        <span id="sim-hud-zoom" style="font-variant-numeric: tabular-nums;">100%</span>
        <span class="sim-hud-sep"></span>
        <span class="sim-hud-mode" id="sim-hud-mode">
          <i data-lucide="mouse-pointer-2"></i>
          <span>Interact</span>
        </span>
        <span class="sim-hud-sep"></span>
        <button type="button" class="sim-hud-reset" id="sim-hud-reset" title="Reset View (0)">Reset</button>
      </div>
    </main>
  </div>

  <!-- Always-Visible High-Contrast Floating Escape Pill (Bottom-Right) -->
  <div class="sim-floating-pill panzoom-exclude" id="sim-floating-pill" role="region" aria-label="Preview Escape Controls">
    <button type="button" class="sim-pill-btn" id="sim-pill-exit-frameless">
      <i data-lucide="minimize-2"></i>
      <span>Exit Frameless</span>
    </button>
    <span class="sim-pill-divider" id="sim-pill-divider"></span>
    <button type="button" class="sim-pill-btn" id="sim-pill-show-toolbar">
      <i data-lucide="sliders-horizontal"></i>
      <span id="sim-pill-toolbar-label">Show Toolbar</span>
    </button>
  </div>
`;
	var slot = tpl.content.querySelector("#sim-applroot-slot");
	if (slot) slot.replaceWith(appRoot);
	document.body.classList.add("sim-body");
	while (tpl.content.firstChild) document.body.appendChild(tpl.content.firstChild);

	// Feedback overlays (sheets, menus, toasts, confirms) cover the whole
	// device screen, not just the app area.
	var simScreen = document.getElementById("sim-screen");
	if (simScreen) simScreen.setAttribute("data-pf-frame", "");

	/* ==================== simulator behavior ==================== */

    (function () {
      const STORAGE_KEY = 'sim_device_studio_v3';

      const DEVICES = [
        // Phones
        { id: 'iphone-16-pro',     name: 'iPhone 16 Pro',      category: 'Phones',  width: 393,  height: 852,  style: 'dynamic-island' },
        { id: 'iphone-16-pro-max', name: 'iPhone 16 Pro Max',  category: 'Phones',  width: 430,  height: 932,  style: 'dynamic-island' },
        { id: 'iphone-se',         name: 'iPhone SE',          category: 'Phones',  width: 375,  height: 667,  style: 'classic' },
        { id: 'galaxy-s24',        name: 'Galaxy S24',         category: 'Phones',  width: 360,  height: 780,  style: 'punch-hole' },
        { id: 'pixel-9',           name: 'Pixel 9',            category: 'Phones',  width: 412,  height: 915,  style: 'punch-hole' },
        // Tablets
        { id: 'ipad-mini',         name: 'iPad Mini',          category: 'Tablets', width: 744,  height: 1133, style: 'tablet' },
        { id: 'ipad-air-11',       name: 'iPad Air 11"',       category: 'Tablets', width: 820,  height: 1180, style: 'tablet' },
        { id: 'ipad-pro-13',       name: 'iPad Pro 13"',       category: 'Tablets', width: 1032, height: 1376, style: 'tablet' },
        { id: 'galaxy-tab-s9',     name: 'Galaxy Tab S9',      category: 'Tablets', width: 800,  height: 1280, style: 'tablet' }
      ];

      const ZOOM_PRESETS = [
        { value: 'auto', label: 'Auto Fit' },
        { value: '0.5',  label: '50%' },
        { value: '0.75', label: '75%' },
        { value: '1',    label: '100%' },
        { value: '1.25', label: '125%' },
        { value: '1.5',  label: '150%' },
        { value: '2',    label: '200%' }
      ];

      const DEFAULT_STATE = {
        deviceId: 'iphone-16-pro',
        orientation: 'portrait',
        statusBar: true,
        frameless: false,
        studioTheme: 'light',
        toolbarHidden: false,
        zoomMode: 'auto'
      };

      let state = loadState();

      // Playfile chrome params - reviewer controls, not screen states:
      //   ?device=<id>         pick the frame (ids in DEVICES below)
      //   ?orientation=...     portrait | landscape
      // They override the remembered studio state for this open only;
      // saveState() then remembers them like any other chrome choice.
      try {
        var qp = new URLSearchParams(location.search);
        var wantDevice = qp.get('device');
        if (wantDevice && DEVICES.some(function (d) { return d.id === wantDevice; })) {
          state.deviceId = wantDevice;
        }
        var wantOri = qp.get('orientation');
        if (wantOri === 'portrait' || wantOri === 'landscape') state.orientation = wantOri;
      } catch (_) {}
      let isRotating = false;
      let handMode = false;
      let spaceHeld = false;
      let userMovedCanvas = false;

      // DOM References
      const bodyEl            = document.body;
      const toolbarEl         = document.getElementById('sim-toolbar');
      const stageEl           = document.getElementById('sim-stage');
      const canvasLayerEl     = document.getElementById('sim-canvas-layer');
      const rotatorEl         = document.getElementById('sim-device-rotator');
      const deviceEl          = document.getElementById('sim-device');
      const screenEl          = document.getElementById('sim-screen');
      const statusbarEl       = document.getElementById('sim-statusbar');
      const appRootEl         = document.getElementById('app-root');
      const clockEl           = document.getElementById('sim-clock');

      const deviceDropWrapEl  = document.getElementById('sim-device-dropdown');
      const deviceTrigEl      = document.getElementById('sim-device-trigger');
      const deviceMenuEl      = document.getElementById('sim-device-menu');
      const triggerIconEl     = document.getElementById('sim-trigger-icon');
      const triggerNameEl     = document.getElementById('sim-trigger-name');
      const triggerDimEl      = document.getElementById('sim-trigger-dim');

      const zoomDropWrapEl    = document.getElementById('sim-zoom-dropdown');
      const zoomTrigEl        = document.getElementById('sim-zoom-trigger');
      const zoomMenuEl        = document.getElementById('sim-zoom-menu');
      const zoomLabelEl       = document.getElementById('sim-zoom-label');

      const btnFramedEl       = document.getElementById('sim-btn-framed');
      const btnFramelessEl    = document.getElementById('sim-btn-frameless');
      const btnRotateEl       = document.getElementById('sim-btn-rotate');
      const btnStatusbarEl    = document.getElementById('sim-btn-statusbar');
      const statusbarIconEl   = document.getElementById('sim-statusbar-icon');
      const btnHandEl         = document.getElementById('sim-btn-hand');
      const btnZoomOutEl      = document.getElementById('sim-btn-zoom-out');
      const btnZoomInEl       = document.getElementById('sim-btn-zoom-in');
      const btnFitEl          = document.getElementById('sim-btn-fit');
      const btnThemeEl        = document.getElementById('sim-btn-theme');
      const themeIconEl       = document.getElementById('sim-theme-icon');
      const btnHideEl         = document.getElementById('sim-btn-hide');

      const hudZoomEl         = document.getElementById('sim-hud-zoom');
      const hudModeEl         = document.getElementById('sim-hud-mode');
      const hudResetEl        = document.getElementById('sim-hud-reset');

      const floatingPillEl    = document.getElementById('sim-floating-pill');
      const pillExitFrameEl   = document.getElementById('sim-pill-exit-frameless');
      const pillDividerEl     = document.getElementById('sim-pill-divider');
      const pillShowToolEl    = document.getElementById('sim-pill-show-toolbar');
      const pillToolLabelEl   = document.getElementById('sim-pill-toolbar-label');

      // ==================== ROCK-SOLID OFFLINE FALLBACK PANZOOM ====================
      function createFallbackPanzoom(elem, initialOpts) {
        const opts = Object.assign({
          canvas: true,
          excludeClass: 'panzoom-exclude',
          minScale: 0.25,
          maxScale: 3.0,
          step: 0.15,
          disablePan: false,
          disableZoom: false
        }, initialOpts || {});

        let scale = 1;
        let panX = 0;
        let panY = 0;
        let dragging = false;
        let pointerId = null;
        let startClientX = 0;
        let startClientY = 0;
        let startPanX = 0;
        let startPanY = 0;

        const targetEl = opts.canvas && elem.parentElement ? elem.parentElement : elem;

        function clampScale(s) {
          return Math.min(opts.maxScale, Math.max(opts.minScale, s));
        }

        function emit(name) {
          elem.dispatchEvent(new CustomEvent(name, { detail: { x: panX, y: panY, scale } }));
        }

        function applyTransform(animate) {
          elem.style.transition = animate ? 'transform 220ms cubic-bezier(0.32, 0.72, 0, 1)' : 'none';
          elem.style.transform = `scale(${scale}) translate(${panX}px, ${panY}px)`;
        }

        function isExcluded(node) {
          if (!node || !opts.excludeClass) return false;
          return !!(node.closest && node.closest('.' + opts.excludeClass));
        }

        targetEl.addEventListener('pointerdown', (e) => {
          if (opts.disablePan || e.button !== 0) return;
          if (isExcluded(e.target)) return;
          dragging = true;
          pointerId = e.pointerId;
          startClientX = e.clientX;
          startClientY = e.clientY;
          startPanX = panX;
          startPanY = panY;
          try { targetEl.setPointerCapture(pointerId); } catch (_) {}
        });

        targetEl.addEventListener('pointermove', (e) => {
          if (!dragging || e.pointerId !== pointerId) return;
          const dx = (e.clientX - startClientX) / scale;
          const dy = (e.clientY - startClientY) / scale;
          panX = startPanX + dx;
          panY = startPanY + dy;
          applyTransform(false);
          emit('panzoompan');
          emit('panzoomchange');
        });

        function endDrag(e) {
          if (!dragging || (pointerId !== null && e.pointerId !== pointerId)) return;
          dragging = false;
          try { targetEl.releasePointerCapture(pointerId); } catch (_) {}
          pointerId = null;
        }

        targetEl.addEventListener('pointerup', endDrag);
        targetEl.addEventListener('pointercancel', endDrag);

        return {
          pan(x, y, panOpts) {
            const o = panOpts || {};
            if (o.relative) {
              panX += x;
              panY += y;
            } else {
              panX = x;
              panY = y;
            }
            applyTransform(!!o.animate);
            emit('panzoompan');
            emit('panzoomchange');
          },
          zoom(toScale, zoomOpts) {
            const o = zoomOpts || {};
            scale = clampScale(toScale);
            applyTransform(!!o.animate);
            emit('panzoomzoom');
            emit('panzoomchange');
          },
          zoomWithWheel(e) {
            if (opts.disableZoom) return;
            e.preventDefault();
            const delta = e.deltaY < 0 ? 1 : -1;
            const nextScale = clampScale(scale * Math.exp(delta * opts.step));
            if (nextScale === scale) return;

            const rect = targetEl.getBoundingClientRect();
            const cx = e.clientX - (rect.left + rect.width / 2);
            const cy = e.clientY - (rect.top + rect.height / 2);
            const ratio = 1 / nextScale - 1 / scale;
            panX += cx * ratio;
            panY += cy * ratio;
            scale = nextScale;

            applyTransform(false);
            emit('panzoomzoom');
            emit('panzoomchange');
          },
          getScale() { return scale; },
          getPan() { return { x: panX, y: panY }; },
          reset(resetOpts) {
            const o = resetOpts || {};
            scale = 1;
            panX = 0;
            panY = 0;
            applyTransform(!!o.animate);
            emit('panzoomchange');
          },
          setOptions(newOpts) {
            Object.assign(opts, newOpts || {});
          }
        };
      }

      // Initialize Panzoom (CDN library with automatic fallback)
      const panzoomOptions = {
        canvas: true,
        excludeClass: 'panzoom-exclude',
        minScale: 0.25,
        maxScale: 3.0,
        step: 0.15,
        cursor: 'grab'
      };

      const pz = (typeof window.Panzoom === 'function')
        ? window.Panzoom(canvasLayerEl, panzoomOptions)
        : createFallbackPanzoom(canvasLayerEl, panzoomOptions);

      // ==================== STATE HELPERS ====================
      function loadState() {
        try {
          const raw = localStorage.getItem(STORAGE_KEY);
          if (!raw) return { ...DEFAULT_STATE };
          return { ...DEFAULT_STATE, ...JSON.parse(raw) };
        } catch (_) {
          return { ...DEFAULT_STATE };
        }
      }

      function saveState() {
        try {
          localStorage.setItem(STORAGE_KEY, JSON.stringify(state));
        } catch (_) {}
      }

      function getActiveDevice() {
        return DEVICES.find(d => d.id === state.deviceId) || DEVICES[0];
      }

      function renderIcons() {
        if (window.lucide && typeof window.lucide.createIcons === 'function') {
          window.lucide.createIcons();
        }
      }

      // ==================== DROPDOWNS ====================
      function buildDeviceMenu() {
        let html = '';
        ['Phones', 'Tablets'].forEach(cat => {
          html += `<div class="sim-dropdown-group-label">${cat}</div>`;
          DEVICES.filter(d => d.category === cat).forEach(d => {
            const icon = cat === 'Tablets' ? 'tablet' : 'smartphone';
            const sel = d.id === state.deviceId ? 'sim-selected' : '';
            html += `
              <button type="button" class="sim-dropdown-item ${sel}" data-sim-device="${d.id}" role="option" aria-selected="${d.id === state.deviceId}">
                <span class="sim-dropdown-item-left">
                  <i data-lucide="${icon}"></i>
                  <span>${d.name}</span>
                </span>
                <span class="sim-dropdown-item-right">
                  <span class="sim-dropdown-item-dim">${d.width}×${d.height}</span>
                  <i data-lucide="check" class="sim-check-icon"></i>
                </span>
              </button>
            `;
          });
        });
        deviceMenuEl.innerHTML = html;
        deviceMenuEl.querySelectorAll('[data-sim-device]').forEach(btn => {
          btn.addEventListener('click', () => {
            state.deviceId = btn.getAttribute('data-sim-device');
            userMovedCanvas = false;
            closeAllDropdowns();
            applyState(true);
          });
        });
      }

      function buildZoomMenu() {
        zoomMenuEl.innerHTML = ZOOM_PRESETS.map(p => `
          <button type="button" class="sim-dropdown-item ${state.zoomMode === p.value ? 'sim-selected' : ''}" data-sim-zoom="${p.value}" role="option">
            <span>${p.label}</span>
            <i data-lucide="check" class="sim-check-icon"></i>
          </button>
        `).join('');

        zoomMenuEl.querySelectorAll('[data-sim-zoom]').forEach(btn => {
          btn.addEventListener('click', () => {
            const val = btn.getAttribute('data-sim-zoom');
            closeAllDropdowns();
            if (val === 'auto') {
              state.zoomMode = 'auto';
              userMovedCanvas = false;
              fitToStage(true);
            } else {
              state.zoomMode = val;
              userMovedCanvas = true;
              pz.zoom(parseFloat(val), { animate: true });
              pz.pan(0, 0, { animate: true });
            }
            updateZoomReadouts();
            saveState();
          });
        });
      }

      function closeAllDropdowns() {
        deviceMenuEl.classList.remove('sim-open');
        deviceTrigEl.setAttribute('aria-expanded', 'false');
        zoomMenuEl.classList.remove('sim-open');
        zoomTrigEl.setAttribute('aria-expanded', 'false');
      }

      // ==================== SCALE & FIT LOGIC ====================
      function computeFitScale(orientationOverride) {
        const device = getActiveDevice();
        const isLandscape = (orientationOverride || state.orientation) === 'landscape';
        const screenW = isLandscape ? device.height : device.width;
        const screenH = isLandscape ? device.width : device.height;

        let padX = 26, padY = 26;
        if (device.style === 'classic') {
          padX = isLandscape ? 120 : 32;
          padY = isLandscape ? 32 : 120;
        } else if (device.style === 'tablet') {
          padX = 36;
          padY = 36;
        }

        const totalW = screenW + padX + 16;
        const totalH = screenH + padY + 16;
        const availW = Math.max(160, stageEl.clientWidth - 48);
        const availH = Math.max(160, stageEl.clientHeight - 48);

        return Math.max(0.25, Math.min(1, availW / totalW, availH / totalH));
      }

      function fitToStage(animate) {
        if (state.frameless) return;
        const targetScale = computeFitScale();
        pz.zoom(targetScale, { animate: !!animate });
        pz.pan(0, 0, { animate: !!animate });
        updateZoomReadouts(targetScale);
      }

      function updateZoomReadouts(scaleOverride) {
        const currentScale = typeof scaleOverride === 'number' ? scaleOverride : pz.getScale();
        const pct = Math.round(currentScale * 100);
        zoomLabelEl.textContent = `${pct}%`;
        hudZoomEl.textContent = `${pct}%`;

        zoomMenuEl.querySelectorAll('[data-sim-zoom]').forEach(btn => {
          btn.classList.toggle('sim-selected', btn.getAttribute('data-sim-zoom') === state.zoomMode);
        });
      }

      // ==================== HAND MODE & INTERACTION SYNC ====================
      function syncHandModeUI() {
        const active = !state.frameless && (handMode || spaceHeld);
        stageEl.classList.toggle('sim-hand-active', active);
        btnHandEl.classList.toggle('sim-btn-active', handMode || spaceHeld);

        // Toggle panzoom-exclude on #app-root so Hand/Space allows dragging over the screen
        if (active) {
          appRootEl.classList.remove('panzoom-exclude');
        } else {
          appRootEl.classList.add('panzoom-exclude');
        }

        hudModeEl.classList.toggle('sim-hud-pan', active);
        hudModeEl.innerHTML = active
          ? '<i data-lucide="hand"></i><span>Pan</span>'
          : '<i data-lucide="mouse-pointer-2"></i><span>Interact</span>';
        renderIcons();
      }

      // ==================== PHYSICAL 90-DEGREE ROTATION ANIMATION ====================
      function triggerRotation() {
        if (state.frameless || isRotating) return;
        isRotating = true;

        const nextOrientation = state.orientation === 'portrait' ? 'landscape' : 'portrait';
        const angle = nextOrientation === 'landscape' ? -90 : 90;

        // Pre-fit zoom if in auto mode so rotated device fits cleanly
        if (state.zoomMode === 'auto' && !userMovedCanvas) {
          const nextScale = computeFitScale(nextOrientation);
          pz.zoom(nextScale, { animate: true });
          pz.pan(0, 0, { animate: true });
          updateZoomReadouts(nextScale);
        }

        // Dim inner screen slightly near end of rotation
        const dimTimer = setTimeout(() => screenEl.classList.add('sim-dimmed'), 230);

        rotatorEl.classList.remove('sim-no-transition');
        rotatorEl.style.transform = `rotate(${angle}deg)`;

        let finished = false;
        function finalizeRotation() {
          if (finished) return;
          finished = true;
          clearTimeout(dimTimer);
          rotatorEl.removeEventListener('transitionend', onEnd);

          // Atomic zero-flicker swap
          rotatorEl.classList.add('sim-no-transition');
          state.orientation = nextOrientation;
          applyDeviceGeometry();
          rotatorEl.style.transform = 'rotate(0deg)';

          // Force synchronous reflow
          void rotatorEl.offsetHeight;

          requestAnimationFrame(() => {
            requestAnimationFrame(() => {
              rotatorEl.classList.remove('sim-no-transition');
              screenEl.classList.remove('sim-dimmed');
              isRotating = false;
              updatePlaceholderSpecs();
              saveState();
            });
          });
        }

        function onEnd(e) {
          if (e.target === rotatorEl && e.propertyName === 'transform') {
            finalizeRotation();
          }
        }

        rotatorEl.addEventListener('transitionend', onEnd);
        setTimeout(finalizeRotation, 440);
      }

      // ==================== APPLY STATE ====================
      function applyDeviceGeometry() {
        const device = getActiveDevice();
        const isLandscape = state.orientation === 'landscape';
        const w = isLandscape ? device.height : device.width;
        const h = isLandscape ? device.width : device.height;

        deviceEl.setAttribute('data-sim-style', device.style);
        deviceEl.classList.toggle('sim-landscape', isLandscape);
        screenEl.style.width = `${w}px`;
        screenEl.style.height = `${h}px`;

        const iconName = device.category === 'Tablets' ? 'tablet' : 'smartphone';
        triggerIconEl.innerHTML = `<i data-lucide="${iconName}"></i>`;
        triggerNameEl.textContent = device.name;
        triggerDimEl.textContent = `${w}×${h}`;

        deviceMenuEl.querySelectorAll('[data-sim-device]').forEach(btn => {
          const sel = btn.getAttribute('data-sim-device') === device.id;
          btn.classList.toggle('sim-selected', sel);
          btn.setAttribute('aria-selected', String(sel));
        });
      }

      function updatePlaceholderSpecs() {
        const specsEl = document.getElementById('sim-live-specs');
        if (!specsEl) return;
        if (state.frameless) {
          specsEl.textContent = `${window.innerWidth} × ${window.innerHeight} · Frameless`;
        } else {
          const d = getActiveDevice();
          const isL = state.orientation === 'landscape';
          specsEl.textContent = `${isL ? d.height : d.width} × ${isL ? d.width : d.height} · ${isL ? 'Landscape' : 'Portrait'} · Framed`;
        }
      }

      function applyState(refit) {
        const isFrameless = state.frameless;

        // 1. Studio Theme
        document.documentElement.setAttribute('data-sim-theme', state.studioTheme);
        themeIconEl.innerHTML = `<i data-lucide="${state.studioTheme === 'dark' ? 'sun' : 'moon'}"></i>`;

        // 2. Frameless Mode
        bodyEl.classList.toggle('sim-frameless', isFrameless);
        btnFramedEl.classList.toggle('sim-active', !isFrameless);
        btnFramelessEl.classList.toggle('sim-active', isFrameless);

        // 3. Toolbar & Floating Escape Pill
        toolbarEl.classList.toggle('sim-hidden', state.toolbarHidden);
        const showPill = isFrameless || state.toolbarHidden;
        floatingPillEl.classList.toggle('sim-visible', showPill);

        pillExitFrameEl.style.display = isFrameless ? 'inline-flex' : 'none';
        pillDividerEl.style.display = isFrameless ? 'inline-block' : 'none';
        pillToolLabelEl.textContent = state.toolbarHidden ? 'Show Toolbar' : 'Hide Toolbar';

        // 4. Status Bar
        statusbarEl.classList.toggle('sim-hidden', !state.statusBar);
        btnStatusbarEl.classList.toggle('sim-btn-active', state.statusBar && !isFrameless);
        statusbarIconEl.innerHTML = `<i data-lucide="${state.statusBar ? 'panel-top' : 'panel-top-close'}"></i>`;

        // 5. Disable Framed-only controls in Frameless mode
        [btnRotateEl, btnStatusbarEl, btnHandEl, btnZoomOutEl, zoomTrigEl, btnZoomInEl, btnFitEl].forEach(el => {
          el.disabled = isFrameless;
        });

        // 6. Panzoom Enable / Disable
        if (isFrameless) {
          pz.setOptions({ disablePan: true, disableZoom: true });
          pz.reset({ animate: false });
        } else {
          pz.setOptions({ disablePan: false, disableZoom: false });
        }

        // 7. Device Geometry
        applyDeviceGeometry();
        syncHandModeUI();
        renderIcons();
        updatePlaceholderSpecs();

        if (!isFrameless && refit) {
          requestAnimationFrame(() => {
            if (state.zoomMode === 'auto' && !userMovedCanvas) {
              fitToStage(false);
            } else if (state.zoomMode !== 'auto') {
              pz.zoom(parseFloat(state.zoomMode), { animate: false });
              updateZoomReadouts();
            }
          });
        }

        saveState();
      }

      // ==================== PANZOOM & CANVAS INTERACTIONS ====================
      canvasLayerEl.addEventListener('panzoomzoom', () => {
        updateZoomReadouts();
      });

      canvasLayerEl.addEventListener('panzoompan', () => {
        if (!state.frameless) userMovedCanvas = true;
      });

      // Grabbing cursor feedback during drag
      stageEl.addEventListener('pointerdown', (e) => {
        if (state.frameless) return;
        const excluded = e.target && e.target.closest && e.target.closest('.panzoom-exclude');
        if (e.button === 1 || (e.button === 0 && !excluded)) {
          stageEl.classList.add('sim-is-panning');
        }
      });

      window.addEventListener('pointerup', () => stageEl.classList.remove('sim-is-panning'));
      window.addEventListener('pointercancel', () => stageEl.classList.remove('sim-is-panning'));

      // Middle-Mouse Button (button === 1) Pan Anywhere on Stage
      let midDragging = false;
      let midLastX = 0;
      let midLastY = 0;

      stageEl.addEventListener('pointerdown', (e) => {
        if (state.frameless || e.button !== 1) return;
        e.preventDefault();
        midDragging = true;
        midLastX = e.clientX;
        midLastY = e.clientY;
        stageEl.classList.add('sim-is-panning');
        try { stageEl.setPointerCapture(e.pointerId); } catch (_) {}
      });

      stageEl.addEventListener('pointermove', (e) => {
        if (!midDragging) return;
        const scale = pz.getScale() || 1;
        const dx = (e.clientX - midLastX) / scale;
        const dy = (e.clientY - midLastY) / scale;
        midLastX = e.clientX;
        midLastY = e.clientY;
        userMovedCanvas = true;
        pz.pan(dx, dy, { relative: true });
      });

      function stopMidDrag(e) {
        if (!midDragging) return;
        midDragging = false;
        stageEl.classList.remove('sim-is-panning');
        try { stageEl.releasePointerCapture(e.pointerId); } catch (_) {}
      }
      stageEl.addEventListener('pointerup', stopMidDrag);
      stageEl.addEventListener('pointercancel', stopMidDrag);

      // Smart Mouse-Wheel Zoom
      stageEl.addEventListener('wheel', (e) => {
        if (state.frameless) return;
        const insideApp = appRootEl.contains(e.target);
        const appHasScroll = appRootEl.scrollHeight > appRootEl.clientHeight + 2;
        const shouldZoom =
          e.ctrlKey ||
          e.metaKey ||
          handMode ||
          spaceHeld ||
          !insideApp ||
          (insideApp && !appHasScroll);

        if (shouldZoom) {
          e.preventDefault();
          state.zoomMode = 'custom';
          userMovedCanvas = true;
          pz.zoomWithWheel(e);
          updateZoomReadouts();
        }
      }, { passive: false });

      // Double-Click on Dotted Backdrop to Fit & Center
      stageEl.addEventListener('dblclick', (e) => {
        if (state.frameless || e.target !== stageEl) return;
        state.zoomMode = 'auto';
        userMovedCanvas = false;
        fitToStage(true);
        saveState();
      });

      // ==================== TOOLBAR & PILL LISTENERS ====================
      deviceTrigEl.addEventListener('click', (e) => {
        e.stopPropagation();
        const open = !deviceMenuEl.classList.contains('sim-open');
        closeAllDropdowns();
        if (open) {
          deviceMenuEl.classList.add('sim-open');
          deviceTrigEl.setAttribute('aria-expanded', 'true');
        }
      });

      zoomTrigEl.addEventListener('click', (e) => {
        e.stopPropagation();
        const open = !zoomMenuEl.classList.contains('sim-open');
        closeAllDropdowns();
        if (open) {
          zoomMenuEl.classList.add('sim-open');
          zoomTrigEl.setAttribute('aria-expanded', 'true');
        }
      });

      document.addEventListener('click', (e) => {
        if (!deviceDropWrapEl.contains(e.target) && !zoomDropWrapEl.contains(e.target)) {
          closeAllDropdowns();
        }
      });

      btnFramedEl.addEventListener('click', () => {
        state.frameless = false;
        state.toolbarHidden = false;
        userMovedCanvas = false;
        applyState(true);
      });

      btnFramelessEl.addEventListener('click', () => {
        state.frameless = true;
        state.toolbarHidden = true;
        closeAllDropdowns();
        applyState(false);
      });

      btnRotateEl.addEventListener('click', triggerRotation);

      btnStatusbarEl.addEventListener('click', () => {
        if (state.frameless) return;
        state.statusBar = !state.statusBar;
        applyState(false);
      });

      btnHandEl.addEventListener('click', () => {
        if (state.frameless) return;
        handMode = !handMode;
        syncHandModeUI();
      });

      btnZoomInEl.addEventListener('click', () => {
        if (state.frameless) return;
        state.zoomMode = 'custom';
        userMovedCanvas = true;
        pz.zoom(Math.min(3.0, pz.getScale() + 0.15), { animate: true });
        updateZoomReadouts();
      });

      btnZoomOutEl.addEventListener('click', () => {
        if (state.frameless) return;
        state.zoomMode = 'custom';
        userMovedCanvas = true;
        pz.zoom(Math.max(0.25, pz.getScale() - 0.15), { animate: true });
        updateZoomReadouts();
      });

      function resetViewAction() {
        if (state.frameless) return;
        state.zoomMode = 'auto';
        userMovedCanvas = false;
        fitToStage(true);
        saveState();
      }

      btnFitEl.addEventListener('click', resetViewAction);
      hudResetEl.addEventListener('click', resetViewAction);

      btnThemeEl.addEventListener('click', () => {
        state.studioTheme = state.studioTheme === 'dark' ? 'light' : 'dark';
        applyState(false);
      });

      btnHideEl.addEventListener('click', () => {
        state.toolbarHidden = true;
        closeAllDropdowns();
        applyState(true);
      });

      pillExitFrameEl.addEventListener('click', () => {
        state.frameless = false;
        state.toolbarHidden = false;
        userMovedCanvas = false;
        applyState(true);
      });

      pillShowToolEl.addEventListener('click', () => {
        state.toolbarHidden = !state.toolbarHidden;
        applyState(!state.frameless);
      });

      // ==================== KEYBOARD SHORTCUTS ====================
      function isTypingTarget(target) {
        if (!target) return false;
        const tag = target.tagName ? target.tagName.toLowerCase() : '';
        return tag === 'input' || tag === 'textarea' || tag === 'select' || target.isContentEditable;
      }

      document.addEventListener('keydown', (e) => {
        if (isTypingTarget(e.target)) return;

        if (e.code === 'Space' && !state.frameless && !e.metaKey && !e.ctrlKey && !e.altKey) {
          e.preventDefault();
          if (!spaceHeld) {
            spaceHeld = true;
            syncHandModeUI();
          }
          return;
        }

        if (e.metaKey || e.ctrlKey || e.altKey) return;
        const k = e.key.toLowerCase();

        if (k === 'f') {
          e.preventDefault();
          state.frameless = !state.frameless;
          state.toolbarHidden = state.frameless;
          userMovedCanvas = false;
          closeAllDropdowns();
          applyState(!state.frameless);
        } else if (k === 'r' && !state.frameless) {
          e.preventDefault();
          triggerRotation();
        } else if (k === 's' && !state.frameless) {
          e.preventDefault();
          state.statusBar = !state.statusBar;
          applyState(false);
        } else if (k === 'h') {
          e.preventDefault();
          state.toolbarHidden = !state.toolbarHidden;
          closeAllDropdowns();
          applyState(!state.frameless);
        } else if (k === '0' && !state.frameless) {
          e.preventDefault();
          resetViewAction();
        } else if ((k === '+' || k === '=') && !state.frameless) {
          e.preventDefault();
          btnZoomInEl.click();
        } else if (k === '-' && !state.frameless) {
          e.preventDefault();
          btnZoomOutEl.click();
        } else if (k === 'escape') {
          closeAllDropdowns();
        }
      });

      document.addEventListener('keyup', (e) => {
        if (e.code === 'Space' && spaceHeld) {
          spaceHeld = false;
          syncHandModeUI();
        }
      });

      window.addEventListener('blur', () => {
        if (spaceHeld) {
          spaceHeld = false;
          syncHandModeUI();
        }
      });

      // ==================== RESIZE OBSERVER & CLOCK ====================
      if (typeof ResizeObserver !== 'undefined') {
        const ro = new ResizeObserver(() => {
          if (!state.frameless && state.zoomMode === 'auto' && !userMovedCanvas && !isRotating) {
            fitToStage(false);
          }
          updatePlaceholderSpecs();
        });
        ro.observe(stageEl);
      }

      function updateClock() {
        const now = new Date();
        const h = now.getHours() % 12 || 12;
        const m = String(now.getMinutes()).padStart(2, '0');
        if (clockEl) clockEl.textContent = `${h}:${m}`;
      }

      // Initialize
      buildDeviceMenu();
      buildZoomMenu();
      updateClock();
      setInterval(updateClock, 30000);
      applyState(true);
    })();
  
})();
