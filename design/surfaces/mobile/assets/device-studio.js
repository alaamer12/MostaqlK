/* playfile device-studio kit - mounts the mobile/tablet simulator shell
   around #app-root, then runs the shell behavior. Third shared kit next to
   states.* and feedback.*; copied into a mobile/tablet surface's assets/.

   Contract (references/shared-kits.md):
   - A device screen is a plain page whose body holds <div id="app-root">; this
     kit wraps it in the studio chrome (toolbar, pan/zoom canvas, device frame,
     status bar, home indicator) and moves #app-root inside #sim-screen.
   - The shell markup, .sim-* styles and camera engine below are vendored
     verbatim from the phone-studio starter template - treat them as
     DO NOT EDIT, like the template's own banners say. Screens style and
     script only what lives inside #app-root.
   - Reviewer chrome params (not screen states, not registry entries):
       ?device=<id>          iphone-16-pro | iphone-16-pro-max | iphone-se |
                             galaxy-s24 | pixel-9 | ipad-mini | ipad-air-11 |
                             ipad-pro-13 | galaxy-tab-s9
       ?orientation=...      portrait | landscape
     Device/orientation/framed-ness otherwise persist in localStorage
     (sim_device_studio_state_v4) across screens, like the remembered theme. */
(function () {
	if (window.__pfDeviceStudio) return;
	window.__pfDeviceStudio = true;

	var appRoot = document.getElementById("app-root");
	if (!appRoot) return; // not a device screen - kit stays inert

	// Surface host for the states kit.
	appRoot.setAttribute("data-pf-host", "");

	var tpl = document.createElement("template");
	tpl.innerHTML = `<div class="sim-shell" id="sim-shell">
    <!-- ==================== STUDIO TOOLBAR ==================== -->
    <div class="sim-toolbar-wrap" id="sim-toolbar-wrap">
      <div class="sim-toolbar" id="sim-toolbar" role="toolbar" aria-label="Device Preview Controls">
        <!-- 1. Custom Device Dropdown -->
        <div class="sim-dropdown-wrap" id="sim-device-dropdown">
          <button type="button" class="sim-btn sim-dropdown-trigger" id="sim-device-trigger" aria-haspopup="listbox" aria-expanded="false">
            <span id="sim-trigger-icon"><i data-lucide="smartphone"></i></span>
            <span id="sim-trigger-name">iPhone 16 Pro</span>
            <span class="sim-dim-badge" id="sim-trigger-dim">393×852</span>
            <i data-lucide="chevron-down"></i>
          </button>

          <div class="sim-dropdown-menu" id="sim-device-menu" role="listbox" aria-label="Select Device">
            <!-- Populated dynamically by Simulator JS -->
          </div>
        </div>

        <div class="sim-divider"></div>

        <!-- 2. Frame / Frameless Segmented Toggle -->
        <div class="sim-segmented" role="group" aria-label="Display Mode">
          <button type="button" class="sim-seg-btn sim-active" id="sim-btn-framed" data-sim-mode="framed" title="Framed Device Mode (F)">
            <i data-lucide="frame"></i>
            <span>Framed</span>
          </button>
          <button type="button" class="sim-seg-btn" id="sim-btn-frameless" data-sim-mode="frameless" title="Frameless Full-Window Mode (F)">
            <i data-lucide="maximize-2"></i>
            <span>Frameless</span>
          </button>
        </div>

        <div class="sim-divider"></div>

        <!-- 3. Orientation (Continuous 90° CCW), Status Bar & Cutout Toggles -->
        <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-rotate" title="Rotate 90° Left (R)" aria-label="Rotate 90 Degrees Left">
          <i data-lucide="rotate-ccw" class="sim-rotate-icon" id="sim-rotate-icon"></i>
        </button>

        <button type="button" class="sim-btn sim-btn-active" id="sim-btn-statusbar" title="Show / Hide Status Bar (S)" aria-label="Toggle Status Bar" aria-pressed="true">
          <span id="sim-statusbar-icon"><i data-lucide="panel-top"></i></span>
          <span>Status Bar</span>
        </button>

        <button type="button" class="sim-btn sim-btn-icon sim-btn-active" id="sim-btn-cutout" title="Show / Hide Camera Cutout / Dynamic Island (C)" aria-label="Toggle Camera Cutout" aria-pressed="true">
          <span id="sim-cutout-icon"><i data-lucide="camera"></i></span>
        </button>

        <div class="sim-divider"></div>

        <!-- 4. Canvas Hand / Pan Tool & Zoom Controls -->
        <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-hand" title="Hand / Pan Tool (Drag backdrop or hold Space to pan anywhere)" aria-label="Toggle Hand Pan Tool" aria-pressed="false">
          <i data-lucide="hand"></i>
        </button>

        <div class="sim-zoom-controls" aria-label="Canvas Zoom Controls">
          <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-zoom-out" title="Zoom Out (-)" aria-label="Zoom Out">
            <i data-lucide="minus"></i>
          </button>

          <div class="sim-dropdown-wrap" id="sim-zoom-dropdown">
            <button type="button" class="sim-btn sim-dropdown-trigger sim-zoom-trigger" id="sim-zoom-trigger" aria-haspopup="listbox" aria-expanded="false" title="Select Zoom Level">
              <span id="sim-zoom-label">Auto (100%)</span>
              <i data-lucide="chevron-down"></i>
            </button>
            <div class="sim-dropdown-menu sim-zoom-menu" id="sim-zoom-menu" role="listbox" aria-label="Zoom Levels">
              <button type="button" class="sim-dropdown-item sim-selected" data-sim-zoom="auto"><span>Auto Fit</span><i data-lucide="check" class="sim-check-icon"></i></button>
              <button type="button" class="sim-dropdown-item" data-sim-zoom="0.5"><span>50%</span><i data-lucide="check" class="sim-check-icon"></i></button>
              <button type="button" class="sim-dropdown-item" data-sim-zoom="0.75"><span>75%</span><i data-lucide="check" class="sim-check-icon"></i></button>
              <button type="button" class="sim-dropdown-item" data-sim-zoom="1"><span>100%</span><i data-lucide="check" class="sim-check-icon"></i></button>
              <button type="button" class="sim-dropdown-item" data-sim-zoom="1.25"><span>125%</span><i data-lucide="check" class="sim-check-icon"></i></button>
              <button type="button" class="sim-dropdown-item" data-sim-zoom="1.5"><span>150%</span><i data-lucide="check" class="sim-check-icon"></i></button>
              <button type="button" class="sim-dropdown-item" data-sim-zoom="2"><span>200%</span><i data-lucide="check" class="sim-check-icon"></i></button>
            </div>
          </div>

          <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-zoom-in" title="Zoom In (+)" aria-label="Zoom In">
            <i data-lucide="plus"></i>
          </button>

          <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-fit" title="Fit & Center View (0)" aria-label="Fit and Center View">
            <i data-lucide="scan"></i>
          </button>
        </div>

        <div class="sim-divider"></div>

        <!-- 5. Studio Theme & Hide Toolbar -->
        <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-theme" title="Toggle Studio Backdrop Theme" aria-label="Toggle Studio Theme">
          <span id="sim-theme-icon"><i data-lucide="moon"></i></span>
        </button>

        <button type="button" class="sim-btn sim-btn-icon" id="sim-btn-hide" title="Hide Toolbar (H)" aria-label="Hide Toolbar">
          <i data-lucide="eye-off"></i>
        </button>
      </div>
    </div>

    <!-- ==================== INFINITE CANVAS STAGE ==================== -->
    <div class="sim-stage" id="sim-stage">
      <!-- Layer 1: Smooth rAF Pan & Zoom Transform Target -->
      <div class="sim-canvas-layer" id="sim-canvas-layer">
        <!-- Layer 2: Physical 90° Rotation Target -->
        <div class="sim-device-rotator" id="sim-device-rotator">
          <div class="sim-device" id="sim-device" data-sim-style="dynamic-island" data-sim-rot="0">
            <!-- Hardware Side Buttons -->
            <div class="sim-hw-btn sim-hw-vol-up"></div>
            <div class="sim-hw-btn sim-hw-vol-dn"></div>
            <div class="sim-hw-btn sim-hw-power"></div>

            <!-- Classic Device Hardware Elements (iPhone SE) -->
            <div class="sim-classic-speaker"></div>
            <div class="sim-classic-home"></div>

            <!-- Device Screen -->
            <div class="sim-screen" id="sim-screen">
              <!-- Camera Cutout / Dynamic Island -->
              <div class="sim-cutout" id="sim-cutout"></div>

              <!-- Realistic Status Bar (always LTR, anchored to top) -->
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

              <!-- Home Indicator Bar -->
              <div class="sim-home-indicator" id="sim-home-indicator" aria-hidden="true"></div>
            </div>
          </div>
        </div>
      </div>

      <!-- Canvas Mini-HUD (Bottom-Left) -->
      <div class="sim-hud" id="sim-hud" aria-label="Canvas Status">
        <span class="sim-hud-zoom" id="sim-hud-zoom">100%</span>
        <span class="sim-hud-hint">Drag backdrop or hold Space to pan • Scroll to zoom • 0 to fit</span>
        <button type="button" class="sim-hud-reset" id="sim-hud-reset" title="Reset Pan & Fit View (0)">
          <i data-lucide="scan"></i>
          <span>Reset</span>
        </button>
      </div>
    </div>
  </div>

  <!-- Always-Visible Escape Floating Pill (Frameless or Hidden Toolbar) -->
  <div class="sim-floating-pill" id="sim-floating-pill" role="region" aria-label="Preview Escape Controls">
    <button type="button" class="sim-pill-btn sim-pill-primary" id="sim-pill-exit-frameless">
      <i data-lucide="frame"></i>
      <span>Exit Frameless</span>
    </button>
    <button type="button" class="sim-pill-btn" id="sim-pill-show-toolbar">
      <i data-lucide="sliders-horizontal"></i>
      <span id="sim-pill-toolbar-label">Toolbar</span>
    </button>
  </div>
`;
	while (tpl.content.firstChild) document.body.appendChild(tpl.content.firstChild);
	document.body.classList.add("sim-body");

	// Feedback overlays (sheets, menus, toasts, confirms) cover the whole
	// device screen, not just the app area.
	var simScreen = document.getElementById("sim-screen");
	if (simScreen) {
		simScreen.setAttribute("data-pf-frame", "");
		// #app-root keeps its authored position inside .sim-screen: directly
		// above the home indicator, after the status bar.
		var homeInd = simScreen.querySelector(".sim-home-indicator");
		simScreen.insertBefore(appRoot, homeInd || null);
	}

	/* ==================== simulator behavior ==================== */


    (function () {
      const STORAGE_KEY = 'sim_device_studio_state_v4';

      const DEVICES = [
        // Phones
        { id: 'iphone-16-pro',     name: 'iPhone 16 Pro',      category: 'Phones',  width: 393,  height: 852,  style: 'dynamic-island' },
        { id: 'iphone-16-pro-max', name: 'iPhone 16 Pro Max',  category: 'Phones',  width: 430,  height: 932,  style: 'dynamic-island' },
        { id: 'iphone-se',         name: 'iPhone SE',          category: 'Phones',  width: 375,  height: 667,  style: 'classic' },
        { id: 'galaxy-s24',        name: 'Samsung Galaxy S24', category: 'Phones',  width: 360,  height: 780,  style: 'punch-hole' },
        { id: 'pixel-9',           name: 'Google Pixel 9',     category: 'Phones',  width: 412,  height: 915,  style: 'punch-hole' },
        // Tablets
        { id: 'ipad-mini',         name: 'iPad Mini',          category: 'Tablets', width: 744,  height: 1133, style: 'tablet' },
        { id: 'ipad-air-11',       name: 'iPad Air 11"',       category: 'Tablets', width: 820,  height: 1180, style: 'tablet' },
        { id: 'ipad-pro-13',       name: 'iPad Pro 13"',       category: 'Tablets', width: 1024, height: 1366, style: 'tablet' },
        { id: 'galaxy-tab-s9',     name: 'Galaxy Tab S9',      category: 'Tablets', width: 800,  height: 1280, style: 'tablet' }
      ];

      const ROTATION_LABELS = [
        'Portrait (0°)',
        'Landscape Left (-90°)',
        'Portrait Inverted (180°)',
        'Landscape Right (90°)'
      ];

      const DEFAULT_STATE = {
        deviceId: 'iphone-16-pro',
        mode: 'framed',      // 'framed' | 'frameless'
        rotation: 0,         // 0, 1, 2, 3 (continuous 90° counter-clockwise steps)
        zoom: 'auto',        // 'auto' | '0.5' | '0.75' | '1' | '1.25' | '1.5' | '2' | 'custom'
        showStatusBar: true,
        showCutout: true,
        theme: 'light',      // 'light' | 'dark'
        toolbarHidden: false
      };

      let state = loadState();
      let isRotating = false;
      let rotateIconDeg = -(state.rotation * 90);
      let handModePersistent = false;
      let spaceHeld = false;
      let middleMouseHeld = false;

      // Playfile chrome params - reviewer controls, not screen states:
      //   ?device=<id>         pick the frame (ids in DEVICES below)
      //   ?orientation=...     portrait | landscape (90° rotation steps)
      // They override the remembered studio state for this open only;
      // saveState() then remembers them like any other chrome choice.
      try {
        var qp = new URLSearchParams(location.search);
        var wantDevice = qp.get('device');
        if (wantDevice && DEVICES.some(function (d) { return d.id === wantDevice; })) {
          state.deviceId = wantDevice;
        }
        var wantOri = qp.get('orientation');
        if (wantOri === 'portrait') {
          state.rotation = 0;
        } else if (wantOri === 'landscape') {
          state.rotation = 1;
        }
        rotateIconDeg = -(state.rotation * 90);
      } catch (_) {}

      // ==================== SMOOTH MIRO-STYLE rAF CAMERA ENGINE ====================
      const MIN_SCALE = 0.15;
      const MAX_SCALE = 4.0;
      const camCurrent = { x: 0, y: 0, scale: 1 };
      const camTarget  = { x: 0, y: 0, scale: 1 };
      let camDamping   = 18;
      let camRafId     = null;
      let camLastTime  = 0;

      // Drag & Inertia State
      let isDragging = false;
      let dragPointerId = null;
      let dragStartClientX = 0;
      let dragStartClientY = 0;
      let dragStartTx = 0;
      let dragStartTy = 0;
      let dragLastX = 0;
      let dragLastY = 0;
      let dragLastTime = 0;
      let dragVelX = 0;
      let dragVelY = 0;

      // Multi-touch Pinch State
      const activeTouchPointers = new Map();
      let pinchStartDist = 0;
      let pinchStartScale = 1;
      let pinchStartMidX = 0;
      let pinchStartMidY = 0;
      let pinchStartTx = 0;
      let pinchStartTy = 0;

      // DOM References
      const bodyEl             = document.body;
      const toolbarWrapEl      = document.getElementById('sim-toolbar-wrap');
      const floatingPillEl     = document.getElementById('sim-floating-pill');
      const pillExitFrameless  = document.getElementById('sim-pill-exit-frameless');
      const pillShowToolbar    = document.getElementById('sim-pill-show-toolbar');
      const pillToolbarLabel   = document.getElementById('sim-pill-toolbar-label');
      const stageEl            = document.getElementById('sim-stage');
      const hudEl              = document.getElementById('sim-hud');
      const canvasLayerEl      = document.getElementById('sim-canvas-layer');
      const rotatorEl          = document.getElementById('sim-device-rotator');
      const deviceEl           = document.getElementById('sim-device');
      const screenEl           = document.getElementById('sim-screen');
      const appRootEl          = document.getElementById('app-root');
      const cutoutEl           = document.getElementById('sim-cutout');
      const homeIndicatorEl    = document.getElementById('sim-home-indicator');
      const statusBarEl        = document.getElementById('sim-statusbar');
      const statusBarIconEl    = document.getElementById('sim-statusbar-icon');
      const btnStatusBarEl     = document.getElementById('sim-btn-statusbar');
      const btnCutoutEl        = document.getElementById('sim-btn-cutout');
      const cutoutIconEl       = document.getElementById('sim-cutout-icon');
      const dropdownWrapEl     = document.getElementById('sim-device-dropdown');
      const dropdownTrigEl     = document.getElementById('sim-device-trigger');
      const dropdownMenuEl     = document.getElementById('sim-device-menu');
      const triggerIconEl      = document.getElementById('sim-trigger-icon');
      const triggerNameEl      = document.getElementById('sim-trigger-name');
      const triggerDimEl       = document.getElementById('sim-trigger-dim');
      const btnFramedEl        = document.getElementById('sim-btn-framed');
      const btnFramelessEl     = document.getElementById('sim-btn-frameless');
      const btnRotateEl        = document.getElementById('sim-btn-rotate');
      const btnHandEl          = document.getElementById('sim-btn-hand');
      const btnZoomOutEl       = document.getElementById('sim-btn-zoom-out');
      const btnZoomInEl        = document.getElementById('sim-btn-zoom-in');
      const btnFitEl           = document.getElementById('sim-btn-fit');
      const zoomDropdownWrapEl = document.getElementById('sim-zoom-dropdown');
      const zoomTriggerEl      = document.getElementById('sim-zoom-trigger');
      const zoomLabelEl        = document.getElementById('sim-zoom-label');
      const zoomMenuEl         = document.getElementById('sim-zoom-menu');
      const btnThemeEl         = document.getElementById('sim-btn-theme');
      const themeIconEl        = document.getElementById('sim-theme-icon');
      const btnHideEl          = document.getElementById('sim-btn-hide');
      const hudZoomEl          = document.getElementById('sim-hud-zoom');
      const hudResetEl         = document.getElementById('sim-hud-reset');
      const clockEl            = document.getElementById('sim-clock');

      function loadState() {
        try {
          const raw = localStorage.getItem(STORAGE_KEY);
          if (!raw) return { ...DEFAULT_STATE };
          const parsed = JSON.parse(raw);
          const merged = { ...DEFAULT_STATE, ...parsed };
          merged.rotation = ((Number(merged.rotation) % 4) + 4) % 4;
          return merged;
        } catch (e) {
          return { ...DEFAULT_STATE };
        }
      }

      function saveState() {
        try {
          localStorage.setItem(STORAGE_KEY, JSON.stringify(state));
        } catch (e) { /* ignore storage errors */ }
      }

      function getActiveDevice() {
        return DEVICES.find(d => d.id === state.deviceId) || DEVICES[0];
      }

      function isLandscapeStep(rotStep = state.rotation) {
        return rotStep === 1 || rotStep === 3;
      }

      function renderIcons() {
        if (window.lucide && typeof window.lucide.createIcons === 'function') {
          window.lucide.createIcons();
        }
      }

      function clampScale(val) {
        return Math.max(MIN_SCALE, Math.min(MAX_SCALE, val));
      }

      // Render current camera transform + synchronized Miro-style dotted grid
      function renderCamera() {
        if (state.mode === 'frameless') {
          canvasLayerEl.style.transform = '';
          stageEl.style.backgroundSize = '';
          stageEl.style.backgroundPosition = '';
          return;
        }

        canvasLayerEl.style.transform = `translate3d(${camCurrent.x}px, ${camCurrent.y}px, 0) scale(${camCurrent.scale})`;

        // Keep dotted backdrop anchored and scaled proportionally to canvas camera
        let gridStep = 24 * camCurrent.scale;
        while (gridStep < 12) gridStep *= 2;
        while (gridStep > 48) gridStep /= 2;
        stageEl.style.backgroundSize = `${gridStep}px ${gridStep}px`;
        stageEl.style.backgroundPosition = `calc(50% + ${camCurrent.x}px) calc(50% + ${camCurrent.y}px)`;

        updateZoomIndicators(camTarget.scale, camTarget.x, camTarget.y);
      }

      function stopCameraLoop() {
        if (camRafId !== null) {
          cancelAnimationFrame(camRafId);
          camRafId = null;
        }
      }

      function stepCameraLoop(now) {
        const dt = camLastTime ? Math.min(0.05, Math.max(0.001, (now - camLastTime) / 1000)) : 0.016;
        camLastTime = now;

        const alpha = 1 - Math.exp(-dt * camDamping);
        camCurrent.x += (camTarget.x - camCurrent.x) * alpha;
        camCurrent.y += (camTarget.y - camCurrent.y) * alpha;
        camCurrent.scale += (camTarget.scale - camCurrent.scale) * alpha;

        const doneX = Math.abs(camTarget.x - camCurrent.x) < 0.06;
        const doneY = Math.abs(camTarget.y - camCurrent.y) < 0.06;
        const doneS = Math.abs(camTarget.scale - camCurrent.scale) < 0.0003;

        if (doneX && doneY && doneS) {
          camCurrent.x = camTarget.x;
          camCurrent.y = camTarget.y;
          camCurrent.scale = camTarget.scale;
          renderCamera();
          camRafId = null;
          camLastTime = 0;
          return;
        }

        renderCamera();
        camRafId = requestAnimationFrame(stepCameraLoop);
      }

      function ensureCameraLoop(damping = 18) {
        camDamping = damping;
        if (camRafId === null) {
          camLastTime = 0;
          camRafId = requestAnimationFrame(stepCameraLoop);
        }
      }

      function setCameraImmediate(x, y, scale) {
        stopCameraLoop();
        camCurrent.x = camTarget.x = x;
        camCurrent.y = camTarget.y = y;
        camCurrent.scale = camTarget.scale = clampScale(scale);
        renderCamera();
      }

      function animateCameraTo(x, y, scale, damping = 14) {
        camTarget.x = x;
        camTarget.y = y;
        camTarget.scale = clampScale(scale);
        ensureCameraLoop(damping);
      }

      // Cursor-anchored smooth zoom (keeps exact point under cursor locked throughout animation)
      function zoomTargetAtClientPoint(newScale, clientX, clientY, damping = 20) {
        const clamped = clampScale(newScale);
        if (Math.abs(clamped - camTarget.scale) < 0.0001) return;

        const rect = stageEl.getBoundingClientRect();
        const px = clientX - (rect.left + rect.width / 2);
        const py = clientY - (rect.top + rect.height / 2);
        const ratio = clamped / camTarget.scale;

        camTarget.x = px - (px - camTarget.x) * ratio;
        camTarget.y = py - (py - camTarget.y) * ratio;
        camTarget.scale = clamped;
        ensureCameraLoop(damping);
      }

      function canStartPanFromEvent(e) {
        if (state.mode === 'frameless') return false;
        if (hudEl && hudEl.contains(e.target)) return false;

        const isMiddleClick = e.button === 1;
        const isPrimary = e.button === 0 || e.pointerType === 'touch';
        if (!isPrimary && !isMiddleClick) return false;

        const insideScreen = screenEl.contains(e.target);
        if (!insideScreen) return true; // Always pan on dotted backdrop & device bezel

        return handModePersistent || spaceHeld || isMiddleClick;
      }

      function initPanAndZoom() {
        // Pointer Down (Mouse, Pen, Touch) directly on Stage
        stageEl.addEventListener('pointerdown', (e) => {
          if (state.mode === 'frameless') return;

          if (e.pointerType === 'touch') {
            activeTouchPointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
            if (activeTouchPointers.size === 2) {
              stopCameraLoop();
              isDragging = false;
              dragPointerId = null;
              const pts = Array.from(activeTouchPointers.values());
              pinchStartDist = Math.hypot(pts[1].x - pts[0].x, pts[1].y - pts[0].y) || 1;
              pinchStartScale = camCurrent.scale;
              pinchStartMidX = (pts[0].x + pts[1].x) / 2;
              pinchStartMidY = (pts[0].y + pts[1].y) / 2;
              pinchStartTx = camCurrent.x;
              pinchStartTy = camCurrent.y;
              stageEl.classList.add('sim-panning');
              return;
            }
          }

          if (!canStartPanFromEvent(e)) return;

          if (e.button === 1) {
            e.preventDefault();
            middleMouseHeld = true;
            syncHandModeUI();
          }

          stopCameraLoop();
          camTarget.x = camCurrent.x;
          camTarget.y = camCurrent.y;
          camTarget.scale = camCurrent.scale;

          isDragging = true;
          dragPointerId = e.pointerId;
          dragStartClientX = dragLastX = e.clientX;
          dragStartClientY = dragLastY = e.clientY;
          dragStartTx = camCurrent.x;
          dragStartTy = camCurrent.y;
          dragLastTime = performance.now();
          dragVelX = 0;
          dragVelY = 0;

          stageEl.classList.add('sim-panning');
          try {
            stageEl.setPointerCapture(e.pointerId);
          } catch (_) { /* ignore */ }
        });

        stageEl.addEventListener('pointermove', (e) => {
          if (state.mode === 'frameless') return;

          // 2-finger pinch zoom & pan
          if (e.pointerType === 'touch' && activeTouchPointers.has(e.pointerId)) {
            activeTouchPointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
            if (activeTouchPointers.size === 2) {
              const pts = Array.from(activeTouchPointers.values());
              const dist = Math.hypot(pts[1].x - pts[0].x, pts[1].y - pts[0].y) || 1;
              const midX = (pts[0].x + pts[1].x) / 2;
              const midY = (pts[0].y + pts[1].y) / 2;

              const newScale = clampScale(pinchStartScale * (dist / pinchStartDist));
              const rect = stageEl.getBoundingClientRect();
              const cx = rect.left + rect.width / 2;
              const cy = rect.top + rect.height / 2;
              const startPx = pinchStartMidX - cx;
              const startPy = pinchStartMidY - cy;
              const ratio = newScale / pinchStartScale;

              const nx = (midX - cx) - (startPx - pinchStartTx) * ratio;
              const ny = (midY - cy) - (startPy - pinchStartTy) * ratio;
              state.zoom = 'custom';
              syncZoomMenuSelection();
              setCameraImmediate(nx, ny, newScale);
              return;
            }
          }

          if (!isDragging || e.pointerId !== dragPointerId) return;

          const now = performance.now();
          const dt = Math.max(4, now - dragLastTime);
          const dxStep = e.clientX - dragLastX;
          const dyStep = e.clientY - dragLastY;
          // Exponential moving average for smooth flick inertia
          dragVelX = dragVelX * 0.65 + (dxStep / dt) * 0.35;
          dragVelY = dragVelY * 0.65 + (dyStep / dt) * 0.35;
          dragLastX = e.clientX;
          dragLastY = e.clientY;
          dragLastTime = now;

          const nx = dragStartTx + (e.clientX - dragStartClientX);
          const ny = dragStartTy + (e.clientY - dragStartClientY);
          setCameraImmediate(nx, ny, camCurrent.scale);
        });

        const endPointer = (e) => {
          if (e.pointerType === 'touch') {
            activeTouchPointers.delete(e.pointerId);
          }
          if (e.button === 1 && middleMouseHeld) {
            middleMouseHeld = false;
            syncHandModeUI();
          }
          if (isDragging && e.pointerId === dragPointerId) {
            isDragging = false;
            dragPointerId = null;
            try {
              if (stageEl.hasPointerCapture(e.pointerId)) {
                stageEl.releasePointerCapture(e.pointerId);
              }
            } catch (_) { /* ignore */ }

            // Subtle Miro-like momentum glide if released while moving
            const sinceMove = performance.now() - dragLastTime;
            if (sinceMove < 45 && Math.hypot(dragVelX, dragVelY) > 0.12) {
              const boost = 95;
              animateCameraTo(
                camCurrent.x + Math.max(-280, Math.min(280, dragVelX * boost)),
                camCurrent.y + Math.max(-280, Math.min(280, dragVelY * boost)),
                camCurrent.scale,
                10
              );
            }
          }
          if (!isDragging && activeTouchPointers.size < 2) {
            stageEl.classList.remove('sim-panning');
          }
        };

        stageEl.addEventListener('pointerup', endPointer);
        stageEl.addEventListener('pointercancel', endPointer);

        // Prevent middle-click auto-scroll icon in browsers
        stageEl.addEventListener('auxclick', (e) => {
          if (e.button === 1 && state.mode === 'framed') e.preventDefault();
        });

        // Miro / Figma-Grade Smooth Wheel & Trackpad Pinch Zoom
        stageEl.addEventListener('wheel', (e) => {
          if (state.mode === 'frameless') return;
          const overScreen = screenEl.contains(e.target);
          const isHandActive = handModePersistent || spaceHeld;

          // Zoom if: Ctrl/Cmd+Wheel (or trackpad pinch) anywhere, OR plain wheel outside screen, OR Hand Mode active
          if (e.ctrlKey || e.metaKey || !overScreen || isHandActive) {
            e.preventDefault();
            state.zoom = 'custom';

            // Normalize wheel delta across browsers and input devices
            let dy = e.deltaY;
            if (e.deltaMode === 1) dy *= 32;       // Line mode (Firefox)
            else if (e.deltaMode === 2) dy *= 400; // Page mode

            // Detect smooth trackpad pinch vs discrete mouse wheel ticks
            const isTrackpadPinch = e.ctrlKey && Math.abs(dy) < 48;
            let zoomFactor;
            if (isTrackpadPinch) {
              // Silky continuous pinch sensitivity
              const clamped = Math.max(-45, Math.min(45, dy));
              zoomFactor = Math.exp(-clamped * 0.0085);
              zoomTargetAtClientPoint(camTarget.scale * zoomFactor, e.clientX, e.clientY, 24);
            } else {
              // Gentle ~8.5% per standard mouse wheel notch, smoothed via rAF damper
              const clamped = Math.max(-120, Math.min(120, dy));
              zoomFactor = Math.exp(-clamped * 0.00072);
              zoomTargetAtClientPoint(camTarget.scale * zoomFactor, e.clientX, e.clientY, 16);
            }

            syncZoomMenuSelection();
          }
        }, { passive: false });

        // Double-click on backdrop smoothly fits & centers device
        stageEl.addEventListener('dblclick', (e) => {
          if (state.mode === 'frameless') return;
          if (!deviceEl.contains(e.target) && (!hudEl || !hudEl.contains(e.target))) {
            fitAndCenter(true);
          }
        });
      }

      function computeAutoFitScale(targetRotStep = state.rotation) {
        const device = getActiveDevice();
        const isLandscape = isLandscapeStep(targetRotStep);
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

        const availW = Math.max(180, stageEl.clientWidth - 48);
        const availH = Math.max(180, stageEl.clientHeight - 48);

        return Math.max(MIN_SCALE, Math.min(1, availW / totalW, availH / totalH));
      }

      function fitAndCenter(animate = false) {
        state.zoom = 'auto';
        if (state.mode === 'frameless') return;
        const fitScale = computeAutoFitScale();
        syncZoomMenuSelection();
        if (animate) {
          animateCameraTo(0, 0, fitScale, 14);
        } else {
          setCameraImmediate(0, 0, fitScale);
        }
        saveState();
      }

      function setExplicitZoom(scaleVal, animate = true) {
        if (state.mode === 'frameless') return;
        const clamped = clampScale(scaleVal);
        if (animate) {
          animateCameraTo(camTarget.x, camTarget.y, clamped, 14);
        } else {
          setCameraImmediate(camCurrent.x, camCurrent.y, clamped);
        }
        syncZoomMenuSelection();
        saveState();
      }

      function updateZoomIndicators(scale, x, y) {
        const pct = Math.round(scale * 100);
        if (hudZoomEl) hudZoomEl.textContent = `${pct}%`;

        if (zoomLabelEl) {
          zoomLabelEl.textContent = state.zoom === 'auto' ? `Auto (${pct}%)` : `${pct}%`;
        }

        const fitScale = computeAutoFitScale();
        const isMoved = Math.abs(x) > 4 || Math.abs(y) > 4 || Math.abs(scale - fitScale) > 0.02;
        if (hudResetEl) {
          hudResetEl.classList.toggle('sim-visible', isMoved);
        }
      }

      function syncZoomMenuSelection() {
        zoomMenuEl.querySelectorAll('[data-sim-zoom]').forEach(btn => {
          btn.classList.toggle('sim-selected', btn.getAttribute('data-sim-zoom') === state.zoom);
        });
      }

      function syncHandModeUI() {
        const active = (handModePersistent || spaceHeld || middleMouseHeld) && state.mode === 'framed';
        stageEl.classList.toggle('sim-hand-mode', active);
        btnHandEl.classList.toggle('sim-btn-active', handModePersistent);
        btnHandEl.setAttribute('aria-pressed', String(handModePersistent));
      }

      // ==================== DROPDOWNS ====================
      function buildDropdownMenu() {
        const categories = ['Phones', 'Tablets'];
        let html = '';

        categories.forEach(cat => {
          html += `<div class="sim-dropdown-group-label">${cat}</div>`;
          const items = DEVICES.filter(d => d.category === cat);
          items.forEach(d => {
            const iconName = cat === 'Tablets' ? 'tablet' : 'smartphone';
            const selected = d.id === state.deviceId ? 'sim-selected' : '';
            html += `
              <button type="button" class="sim-dropdown-item ${selected}" data-sim-device="${d.id}" role="option" aria-selected="${d.id === state.deviceId}">
                <span class="sim-dropdown-item-left">
                  <i data-lucide="${iconName}"></i>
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

        dropdownMenuEl.innerHTML = html;
        renderIcons();

        dropdownMenuEl.querySelectorAll('[data-sim-device]').forEach(btn => {
          btn.addEventListener('click', () => {
            state.deviceId = btn.getAttribute('data-sim-device');
            closeAllDropdowns();
            applyState(true);
          });
        });
      }

      function closeAllDropdowns() {
        dropdownMenuEl.classList.remove('sim-open');
        dropdownTrigEl.setAttribute('aria-expanded', 'false');
        zoomMenuEl.classList.remove('sim-open');
        zoomTriggerEl.setAttribute('aria-expanded', 'false');
      }

      // ==================== CONTINUOUS 4-STEP 90° CCW ROTATION ====================
      function triggerRotation() {
        if (state.mode === 'frameless' || isRotating) return;
        isRotating = true;

        // Always rotate another 90° counter-clockwise (left): 0 -> 1 -> 2 -> 3 -> 0 -> ...
        const targetRotStep = (state.rotation + 1) % 4;
        rotateIconDeg -= 90;

        const rotateIconEl = btnRotateEl.querySelector('.sim-rotate-icon');
        if (rotateIconEl) {
          rotateIconEl.style.transform = `rotate(${rotateIconDeg}deg)`;
        }

        // If Auto zoom is active, smoothly glide camera to target orientation's fit scale
        if (state.zoom === 'auto') {
          animateCameraTo(0, 0, computeAutoFitScale(targetRotStep), 14);
        }

        screenEl.classList.add('sim-rotating-dim');
        rotatorEl.classList.remove('sim-no-transition');
        rotatorEl.style.transform = 'rotate(-90deg)';

        let finished = false;
        const completeRotation = () => {
          if (finished) return;
          finished = true;
          rotatorEl.removeEventListener('transitionend', onEnd);

          // Atomic swap: disable transition, reset rotator to 0deg, apply new 4-way hardware orientation, force reflow
          rotatorEl.classList.add('sim-no-transition');
          rotatorEl.style.transform = 'rotate(0deg)';
          state.rotation = targetRotStep;
          applyDeviceGeometry();
          void rotatorEl.offsetHeight; // synchronous reflow

          requestAnimationFrame(() => {
            requestAnimationFrame(() => {
              rotatorEl.classList.remove('sim-no-transition');
              screenEl.classList.remove('sim-rotating-dim');
              isRotating = false;
              if (state.zoom === 'auto') {
                fitAndCenter(false);
              }
              saveState();
            });
          });
        };

        const onEnd = (e) => {
          if (e.target === rotatorEl && e.propertyName === 'transform') {
            completeRotation();
          }
        };

        rotatorEl.addEventListener('transitionend', onEnd);
        setTimeout(completeRotation, 420); // safety fallback
      }

      // ==================== DEVICE GEOMETRY & SAFE-AREA INSETS ====================
      function applySafeAreaInsets(device, w, h) {
        const hasCutout = state.showCutout && (device.style === 'dynamic-island' || device.style === 'punch-hole');
        const hasHomeBar = device.style !== 'classic';

        let safeTop = 0;
        let safeRight = 0;
        let safeBottom = hasHomeBar ? 20 : 0;
        let safeLeft = 0;

        if (hasCutout) {
          const inset = device.style === 'dynamic-island' ? 46 : 30;
          if (state.rotation === 0 && !state.showStatusBar) {
            safeTop = inset;
          } else if (state.rotation === 1) {
            safeLeft = inset;
          } else if (state.rotation === 2) {
            safeBottom = device.style === 'dynamic-island' ? 54 : 38;
          } else if (state.rotation === 3) {
            safeRight = inset;
          }
        }

        screenEl.style.setProperty('--sim-safe-top', `${safeTop}px`);
        screenEl.style.setProperty('--sim-safe-right', `${safeRight}px`);
        screenEl.style.setProperty('--sim-safe-bottom', `${safeBottom}px`);
        screenEl.style.setProperty('--sim-safe-left', `${safeLeft}px`);
        screenEl.style.setProperty('--sim-viewport-w', `${w}px`);
        screenEl.style.setProperty('--sim-viewport-h', `${h}px`);

        // Expose responsive metadata on #app-root for CSS/JS apps
        const bp = w >= 768 ? 'expanded' : (w >= 540 ? 'medium' : 'compact');
        appRootEl.setAttribute('data-device-type', device.category === 'Tablets' ? 'tablet' : 'phone');
        appRootEl.setAttribute('data-orientation', isLandscapeStep(state.rotation) ? 'landscape' : 'portrait');
        appRootEl.setAttribute('data-viewport-size', bp);
      }

      function applyDeviceGeometry() {
        const device = getActiveDevice();
        const isLandscape = isLandscapeStep(state.rotation);
        const w = isLandscape ? device.height : device.width;
        const h = isLandscape ? device.width : device.height;

        deviceEl.setAttribute('data-sim-style', device.style);
        deviceEl.setAttribute('data-sim-rot', String(state.rotation));
        deviceEl.classList.toggle('sim-landscape', isLandscape);
        screenEl.style.width = `${w}px`;
        screenEl.style.height = `${h}px`;

        applySafeAreaInsets(device, w, h);

        triggerDimEl.textContent = `${w}×${h}`;
        updatePlaceholderSpecs();
      }

      function updatePlaceholderSpecs() {
        const specsEl = document.getElementById('sim-live-specs');
        const bpEl = document.getElementById('sim-live-bp');
        const activeW = state.mode === 'frameless'
          ? window.innerWidth
          : (isLandscapeStep(state.rotation) ? getActiveDevice().height : getActiveDevice().width);

        if (specsEl) {
          if (state.mode === 'frameless') {
            specsEl.textContent = `${window.innerWidth} × ${window.innerHeight} · Frameless`;
          } else {
            const device = getActiveDevice();
            const isLandscape = isLandscapeStep(state.rotation);
            const w = isLandscape ? device.height : device.width;
            const h = isLandscape ? device.width : device.height;
            specsEl.textContent = `${w} × ${h} · ${ROTATION_LABELS[state.rotation]} · Framed`;
          }
        }

        if (bpEl) {
          if (activeW >= 768) {
            bpEl.textContent = 'Tablet / Expanded · 3-Col';
          } else if (activeW >= 540) {
            bpEl.textContent = 'Landscape / Medium · 2-Col';
          } else {
            bpEl.textContent = 'Mobile / Compact · 1-Col';
          }
        }
      }

      function applyState(refit = false) {
        const device = getActiveDevice();
        const isFrameless = state.mode === 'frameless';

        // 1. Studio Theme
        document.documentElement.setAttribute('data-sim-theme', state.theme);
        themeIconEl.innerHTML = `<i data-lucide="${state.theme === 'dark' ? 'sun' : 'moon'}"></i>`;

        // 2. Framed vs Frameless
        bodyEl.classList.toggle('sim-mode-frameless', isFrameless);
        btnFramedEl.classList.toggle('sim-active', !isFrameless);
        btnFramelessEl.classList.toggle('sim-active', isFrameless);

        if (isFrameless) {
          setCameraImmediate(0, 0, 1);
        }

        // 3. Toolbar & Always-Visible Escape Floating Pill
        toolbarWrapEl.classList.toggle('sim-hidden', state.toolbarHidden);
        const showPill = isFrameless || state.toolbarHidden;
        floatingPillEl.classList.toggle('sim-visible', showPill);
        pillExitFrameless.style.display = isFrameless ? 'inline-flex' : 'none';
        pillToolbarLabel.textContent = state.toolbarHidden ? 'Show Toolbar' : 'Hide Toolbar';

        // 4. Status Bar & Cutout Visibility
        statusBarEl.classList.toggle('sim-statusbar-hidden', !state.showStatusBar);
        btnStatusBarEl.classList.toggle('sim-btn-active', state.showStatusBar);
        btnStatusBarEl.setAttribute('aria-pressed', String(state.showStatusBar));
        statusBarIconEl.innerHTML = `<i data-lucide="${state.showStatusBar ? 'panel-top' : 'panel-top-close'}"></i>`;

        cutoutEl.classList.toggle('sim-cutout-hidden', !state.showCutout);
        btnCutoutEl.classList.toggle('sim-btn-active', state.showCutout);
        btnCutoutEl.setAttribute('aria-pressed', String(state.showCutout));
        cutoutIconEl.innerHTML = `<i data-lucide="${state.showCutout ? 'camera' : 'camera-off'}"></i>`;

        // 5. Device Geometry, Safe Areas & Dropdown Trigger
        applyDeviceGeometry();
        const iconName = device.category === 'Tablets' ? 'tablet' : 'smartphone';
        triggerIconEl.innerHTML = `<i data-lucide="${iconName}"></i>`;
        triggerNameEl.textContent = device.name;

        dropdownMenuEl.querySelectorAll('[data-sim-device]').forEach(btn => {
          const isSel = btn.getAttribute('data-sim-device') === device.id;
          btn.classList.toggle('sim-selected', isSel);
          btn.setAttribute('aria-selected', String(isSel));
        });

        // 6. Disable Canvas Controls in Frameless Mode
        [btnRotateEl, btnStatusBarEl, btnCutoutEl, btnHandEl, btnZoomOutEl, btnZoomInEl, btnFitEl, zoomTriggerEl].forEach(el => {
          el.disabled = isFrameless;
        });

        syncHandModeUI();
        syncZoomMenuSelection();
        renderIcons();

        // Keep rotate icon synced after Lucide re-render
        const rotateIconEl = btnRotateEl.querySelector('.sim-rotate-icon');
        if (rotateIconEl) {
          rotateIconEl.style.transform = `rotate(${rotateIconDeg}deg)`;
        }

        if (!isFrameless) {
          if (refit || state.zoom === 'auto') {
            requestAnimationFrame(() => fitAndCenter(false));
          } else if (state.zoom !== 'custom') {
            setExplicitZoom(parseFloat(state.zoom), false);
          } else {
            renderCamera();
          }
        }

        saveState();
      }

      function updateClock() {
        const now = new Date();
        const h = now.getHours() % 12 || 12;
        const m = String(now.getMinutes()).padStart(2, '0');
        if (clockEl) clockEl.textContent = `${h}:${m}`;
      }

      // ==================== EVENT LISTENERS ====================
      dropdownTrigEl.addEventListener('click', (e) => {
        e.stopPropagation();
        const wasOpen = dropdownMenuEl.classList.contains('sim-open');
        closeAllDropdowns();
        if (!wasOpen) {
          dropdownMenuEl.classList.add('sim-open');
          dropdownTrigEl.setAttribute('aria-expanded', 'true');
        }
      });

      zoomTriggerEl.addEventListener('click', (e) => {
        e.stopPropagation();
        if (state.mode === 'frameless') return;
        const wasOpen = zoomMenuEl.classList.contains('sim-open');
        closeAllDropdowns();
        if (!wasOpen) {
          zoomMenuEl.classList.add('sim-open');
          zoomTriggerEl.setAttribute('aria-expanded', 'true');
        }
      });

      zoomMenuEl.querySelectorAll('[data-sim-zoom]').forEach(btn => {
        btn.addEventListener('click', () => {
          const val = btn.getAttribute('data-sim-zoom');
          closeAllDropdowns();
          if (val === 'auto') {
            fitAndCenter(true);
          } else {
            state.zoom = val;
            setExplicitZoom(parseFloat(val), true);
          }
        });
      });

      document.addEventListener('click', (e) => {
        if (!dropdownWrapEl.contains(e.target) && !zoomDropdownWrapEl.contains(e.target)) {
          closeAllDropdowns();
        }
      });

      btnFramedEl.addEventListener('click', () => {
        state.mode = 'framed';
        state.toolbarHidden = false;
        applyState(true);
      });

      btnFramelessEl.addEventListener('click', () => {
        state.mode = 'frameless';
        state.toolbarHidden = true;
        closeAllDropdowns();
        applyState(false);
      });

      pillExitFrameless.addEventListener('click', () => {
        state.mode = 'framed';
        state.toolbarHidden = false;
        applyState(true);
      });

      pillShowToolbar.addEventListener('click', () => {
        state.toolbarHidden = !state.toolbarHidden;
        applyState(false);
      });

      btnRotateEl.addEventListener('click', triggerRotation);

      btnStatusBarEl.addEventListener('click', () => {
        if (state.mode === 'frameless') return;
        state.showStatusBar = !state.showStatusBar;
        applyState(false);
      });

      btnCutoutEl.addEventListener('click', () => {
        if (state.mode === 'frameless') return;
        state.showCutout = !state.showCutout;
        applyState(false);
      });

      btnHandEl.addEventListener('click', () => {
        if (state.mode === 'frameless') return;
        handModePersistent = !handModePersistent;
        syncHandModeUI();
      });

      btnZoomInEl.addEventListener('click', () => {
        if (state.mode === 'frameless') return;
        state.zoom = 'custom';
        setExplicitZoom(camTarget.scale * 1.15, true);
      });

      btnZoomOutEl.addEventListener('click', () => {
        if (state.mode === 'frameless') return;
        state.zoom = 'custom';
        setExplicitZoom(camTarget.scale / 1.15, true);
      });

      btnFitEl.addEventListener('click', () => fitAndCenter(true));
      hudResetEl.addEventListener('click', () => fitAndCenter(true));

      btnThemeEl.addEventListener('click', () => {
        state.theme = state.theme === 'dark' ? 'light' : 'dark';
        applyState(false);
      });

      btnHideEl.addEventListener('click', () => {
        state.toolbarHidden = true;
        closeAllDropdowns();
        applyState(false);
      });

      // Keyboard Shortcuts
      function isTypingTarget(el) {
        if (!el) return false;
        const tag = el.tagName ? el.tagName.toLowerCase() : '';
        return tag === 'input' || tag === 'textarea' || tag === 'select' || el.isContentEditable;
      }

      document.addEventListener('keydown', (e) => {
        if (isTypingTarget(e.target)) return;

        if (e.code === 'Space' && state.mode === 'framed') {
          e.preventDefault();
          if (!spaceHeld) {
            spaceHeld = true;
            syncHandModeUI();
          }
          return;
        }

        if (e.metaKey || e.ctrlKey || e.altKey) return;

        const key = e.key.toLowerCase();
        if (key === 'f') {
          e.preventDefault();
          if (state.mode === 'framed') {
            state.mode = 'frameless';
            state.toolbarHidden = true;
            closeAllDropdowns();
            applyState(false);
          } else {
            state.mode = 'framed';
            state.toolbarHidden = false;
            applyState(true);
          }
        } else if (key === 'r' && state.mode === 'framed') {
          e.preventDefault();
          triggerRotation();
        } else if (key === 's' && state.mode === 'framed') {
          e.preventDefault();
          state.showStatusBar = !state.showStatusBar;
          applyState(false);
        } else if (key === 'c' && state.mode === 'framed') {
          e.preventDefault();
          state.showCutout = !state.showCutout;
          applyState(false);
        } else if (key === 'h') {
          e.preventDefault();
          state.toolbarHidden = !state.toolbarHidden;
          closeAllDropdowns();
          applyState(false);
        } else if (key === '0' && state.mode === 'framed') {
          e.preventDefault();
          fitAndCenter(true);
        } else if ((key === '+' || key === '=') && state.mode === 'framed') {
          e.preventDefault();
          state.zoom = 'custom';
          setExplicitZoom(camTarget.scale * 1.15, true);
        } else if (key === '-' && state.mode === 'framed') {
          e.preventDefault();
          state.zoom = 'custom';
          setExplicitZoom(camTarget.scale / 1.15, true);
        } else if (key === 'escape') {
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
        if (spaceHeld || middleMouseHeld) {
          spaceHeld = false;
          middleMouseHeld = false;
          syncHandModeUI();
        }
      });

      // Auto-refit on stage resize when in Auto Zoom mode
      if (typeof ResizeObserver !== 'undefined') {
        const ro = new ResizeObserver(() => {
          updatePlaceholderSpecs();
          if (state.mode === 'framed' && state.zoom === 'auto' && !isRotating) {
            fitAndCenter(false);
          }
        });
        ro.observe(stageEl);
      }

      window.addEventListener('resize', updatePlaceholderSpecs);

      // Initialize
      buildDropdownMenu();
      initPanAndZoom();
      updateClock();
      setInterval(updateClock, 30000);
      applyState(true);
    })();
  
})();
