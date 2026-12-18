/* MostaqlK v4 mobile app — shared shell for the split screen files
 * (v4-home / v4-projects / v4-search / v4-more). Extracted from the former
 * pages/app.html composite: one copy of the data model, chrome, morph engine
 * and shared interactions lives here; each page file owns only its view.
 *
 * Page contract:
 *   <div class="app" id="app-shell">
 *     <div id="v4-top"></div>                       <- header injected here
 *     <div class="views-wrap"><section class="tab-view active">…view…</section></div>
 *     <div id="v4-bottom"></div>                    <- nav + sheets + toast injected here
 *   </div>
 *   V4.mount('home', { viewRender, onDataChange })
 *
 * URL contract (studio-aligned): ?theme= > localStorage > system;
 * ?source= > localStorage 'mostaqlk-source' > 'mostaql'; ?state= ids come from
 * assets/states.js (PF.state). Legacy params ?me=/?score= still honored. */
(function () {
  if (window.V4) return;

  /* =========================================================================
     DATA MODEL: 4 PLATFORMS WITH INDEPENDENT POLLING & PROJECTS
     ========================================================================= */
  var SOURCES = {
    mostaql: {
      id: 'mostaql', name: 'مستقل', tile: 'م', domain: 'mostaql.com',
      color: '#2386C8', on: '#ffffff', running: true, enabled: true, interval: 30,
      lastScan: 'منذ 12 ث', today: 12, tracked: 98, rate: '6/ساعة',
      projects: [
        { id: 'm1', unread: true, score: 74, status: 'enriched', title: 'تصميم موقع تعليمي تفاعلي', desc: 'موقع دورات أونلاين مع لوحة للمدرب والطلاب واختبارات وشهادات.', skills: ['تصميم واجهات', 'PHP'], budget: '2,500 – 5,500 $', budgetNum: 2500, client: 'أحمد العتيبي', time: 'منذ 3 د' },
        { id: 'm2', unread: true, score: 41, status: 'enriched', title: 'تطبيق جوال لإدارة المخازن ونقاط البيع', desc: 'تطبيق Flutter مع مزامنة offline وربط بنظام المحاسبة وتقارير يومية.', skills: ['Flutter', 'Firebase'], budget: '8,000 – 12,000 $', budgetNum: 8000, client: 'خالد م', time: 'منذ 18 د' },
        { id: 'm3', unread: false, score: 88, status: 'enriched', state: 'awarded', title: 'ترجمة 12 مقالًا طبيًا من الإنجليزية للعربية', desc: '', skills: [], budget: '300 – 450 $', budgetNum: 300, client: 'رنا · السعودية', time: 'منذ 40 د' },
        { id: 'm4', unread: false, score: 69, status: 'failed', title: 'تدقيق حساب متجر إلكتروني (زد · سلة)', desc: '', skills: [], budget: 'ملخص أولي', budgetNum: 0, client: 'سلطان · السعودية', time: 'منذ 3 س' }
      ]
    },
    nafezly: {
      id: 'nafezly', name: 'نفذلي', tile: 'ن', domain: 'nafezly.com',
      color: '#FFA200', on: '#3a2a00', running: true, enabled: true, interval: 60,
      lastScan: 'منذ 41 ث', today: 5, tracked: 49, rate: '4/ساعة',
      projects: [
        { id: 'n1', unread: true, score: 62, status: 'enriched', title: 'أتمتة تحسين السير الذاتية لمرشحين التوظيف', desc: 'بناء أداة ذكية لمراجعة السير الذاتية وتنسيقها تلقائياً باللغة العربية.', skills: ['Python', 'أتمتة'], budget: '10 – 25 $', budgetNum: 25, client: 'دوحة · مصر', time: 'منذ 1 س' },
        { id: 'n2', unread: false, score: 81, status: 'enriched', title: 'ربط API لبوابة دفع مع متجر Laravel', desc: '', skills: [], budget: '150 – 300 $', budgetNum: 150, client: 'كريم', time: 'منذ 2 س' },
        { id: 'n3', unread: false, score: 47, status: 'failed', title: 'تحليل بيانات حملات التسويق وبناء داشبورد', desc: '', skills: [], budget: 'ملخص أولي', budgetNum: 0, client: 'نور', time: 'منذ 4 س' }
      ]
    },
    upwork: {
      id: 'upwork', name: 'أب ورك', tile: 'U', domain: 'upwork.com',
      color: '#14A800', on: '#ffffff', running: false, enabled: true, interval: 30,
      lastScan: 'منذ 5 د', today: 19, tracked: 134, rate: '9/ساعة',
      projects: [
        { id: 'u1', unread: true, score: 86, status: 'enriched', title: 'Senior React & Tailwind Dashboard UI', desc: 'إعادة تصميم لوحة تحليلات SaaS مع دعم كامل للوضع الداكن والسرعة.', skills: ['React', 'Tailwind'], budget: 'ساعي $35–55', budgetNum: 1800, client: 'USA · موثّق', time: 'منذ 5 د' },
        { id: 'u2', unread: true, score: 68, status: 'enriched', title: 'Next.js E-Commerce Speed Optimization', desc: 'رفع مؤشرات Core Web Vitals وتقليل وقت استجابة الخادم لمتجر قائم.', skills: ['Next.js', 'Performance'], budget: 'Fixed $950', budgetNum: 950, client: 'UK · موثّق', time: 'منذ 22 د' },
        { id: 'u3', unread: false, score: 79, status: 'enriched', state: 'closed', title: 'Python Web Scraper for Real Estate Listings', desc: '', skills: [], budget: 'Fixed $1,200', budgetNum: 1200, client: 'Germany', time: 'منذ 3 س' }
      ]
    },
    harifa: {
      id: 'harifa', name: 'الحريفة', tile: 'ح', domain: 'harifa.com',
      color: '#7C3AED', on: '#ffffff', running: true, enabled: true, interval: 30,
      lastScan: 'منذ 25 ث', today: 7, tracked: 62, rate: '5/ساعة',
      projects: [
        { id: 'h1', unread: true, score: 91, status: 'enriched', title: 'بناء متجر إلكتروني متكامل لبراند ملابس', desc: 'متجر سريع يدعم فودافون كاش وشركات الشحن المحلية مع لوحة إدارة.', skills: ['متاجر إلكترونية', 'UI/UX'], budget: '15,000 ج.م', budgetNum: 15000, client: 'مصطفى · مصر', time: 'منذ 7 د' },
        { id: 'h2', unread: false, score: 64, status: 'enriched', title: 'مونتاج 15 فيديو ريلز لحملة إطلاق تطبيق', desc: '', skills: [], budget: '6,000 ج.م', budgetNum: 6000, client: 'يوسف', time: 'منذ 1 س' },
        { id: 'h3', unread: false, score: 38, status: 'failed', title: 'إدارة حملات إعلانية ممولة لعيادة أسنان', desc: '', skills: [], budget: 'ملخص أولي', budgetNum: 0, client: 'منى', time: 'منذ 3 س' }
      ]
    }
  };

  var TABS = [
    { id: 'home',    file: 'v4-home.html',    icon: 'fa-house',        label: 'المنزل' },
    { id: 'projects', file: 'v4-projects.html', icon: 'fa-list-check',  label: 'المشاريع' },
    { id: 'more',     file: 'v4-more.html',     icon: 'fa-bars',         label: 'المزيد' }
  ];

  function qs() { return new URLSearchParams(window.location.search); }
  function ls(k) { try { return localStorage.getItem(k); } catch (e) { return null; } }
  function lsSet(k, v) { try { localStorage.setItem(k, v); } catch (e) {} }

  var currentSource = (function () {
    var q = qs().get('source');
    if (q && SOURCES[q]) return q;
    var stored = ls('mostaqlk-source');
    return SOURCES[stored] ? stored : 'mostaql';
  })();

  var appEl = document.getElementById('app-shell');
  var hooks = { viewRender: function () {}, onDataChange: function () {} };
  var transitioning = false;
  var reduceMotion = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;

  /* ---- Platform enablement (desktop settings parity) -------------------
     Each source carries `enabled`; at least one must stay on — disabling
     stops scanning/enrichment/notifications for it while saved projects and
     navigation stay intact. Persisted in localStorage. */
  var ENABLED_KEY = 'mostaqlk-platforms-enabled';

  function enabledSources() {
    return Object.keys(SOURCES).filter(function (id) { return SOURCES[id].enabled !== false; });
  }
  function persistEnabled() { lsSet(ENABLED_KEY, JSON.stringify(enabledSources())); }
  function applyEnabledFromStorage() {
    var raw = ls(ENABLED_KEY);
    if (!raw) return;
    var list = null;
    try { list = JSON.parse(raw); } catch (e) {}
    if (!Array.isArray(list) || !list.length) return;
    Object.keys(SOURCES).forEach(function (id) {
      SOURCES[id].enabled = list.indexOf(id) !== -1;
    });
    if (!enabledSources().length) SOURCES[list[0]].enabled = true;
    if (!SOURCES[currentSource].enabled) currentSource = enabledSources()[0];
  }

  /* =========================================================================
     STRICTLY PHONE-FRAME CONFINED CIRCULAR MORPH (VIEW TRANSITIONS + RING)
     ========================================================================= */
  function frameGeometryFrom(originEl) {
    var rect = appEl.getBoundingClientRect();
    var W = rect.width, H = rect.height;
    var ox = W / 2, oy = 32;
    if (originEl) {
      var r = originEl.getBoundingClientRect();
      ox = Math.max(0, Math.min(W, (r.left + r.width / 2) - rect.left));
      oy = Math.max(0, Math.min(H, (r.top + r.height / 2) - rect.top));
    }
    var maxR = Math.hypot(Math.max(ox, W - ox), Math.max(oy, H - oy));
    return { rect: rect, W: W, H: H, ox: ox, oy: oy, maxR: maxR };
  }

  function frameClipFrom(g) {
    var px = (g.ox / g.W) * 100 + '%';
    var py = (g.oy / g.H) * 100 + '%';
    var radiusPct = (g.maxR / (Math.hypot(g.W, g.H) / Math.SQRT2)) * 100;
    return [
      'circle(0% at ' + px + ' ' + py + ')',
      'circle(' + radiusPct + '% at ' + px + ' ' + py + ')'
    ];
  }

  function spawnConfinedRing(g) {
    var d = document.createElement('div');
    d.className = 'morph-ring';
    d.style.left = (g.rect.left + g.ox - g.maxR) + 'px';
    d.style.top = (g.rect.top + g.oy - g.maxR) + 'px';
    d.style.width = d.style.height = (g.maxR * 2) + 'px';
    d.style.viewTransitionName = 'ring';

    var clipLeft   = Math.max(0, g.maxR - g.ox);
    var clipTop    = Math.max(0, g.maxR - g.oy);
    var clipRight  = Math.max(0, g.ox + g.maxR - g.W);
    var clipBottom = Math.max(0, g.oy + g.maxR - g.H);
    var radius = getComputedStyle(document.documentElement).getPropertyValue('--frame-radius').trim() || '0px';
    document.documentElement.style.setProperty(
      '--ring-clip',
      'inset(' + clipTop + 'px ' + clipRight + 'px ' + clipBottom + 'px ' + clipLeft + 'px round ' + radius + ')'
    );
    document.body.appendChild(d);
    return d;
  }

  function runFallbackRipple(g) {
    var el = document.createElement('div');
    el.className = 'fallback-ripple';
    el.style.left = (g.ox - g.maxR) + 'px';
    el.style.top = (g.oy - g.maxR) + 'px';
    el.style.width = el.style.height = (g.maxR * 2) + 'px';
    appEl.appendChild(el);
    setTimeout(function () { el.remove(); }, 450);
  }

  function runMorph(originEl, apply, duration) {
    if (transitioning) return;
    if (navigator.vibrate) navigator.vibrate(10);
    var g = frameGeometryFrom(originEl);

    if (typeof document.startViewTransition !== 'function' || reduceMotion) {
      apply();
      if (!reduceMotion) runFallbackRipple(g);
      return;
    }

    var clip = frameClipFrom(g);
    var ring = null;
    var root = document.documentElement;
    transitioning = true;
    root.style.setProperty('--morph-dur', (duration || 460) + 'ms');
    root.style.setProperty('--morph-clip-from', clip[0]);

    var t = document.startViewTransition(function () {
      apply();
      ring = spawnConfinedRing(g);
    });

    if (t && t.finished && t.finished.finally) {
      t.finished.finally(function () {
        transitioning = false;
        if (ring) ring.remove();
        root.style.removeProperty('--morph-dur');
        root.style.removeProperty('--morph-clip-from');
        root.style.removeProperty('--ring-clip');
      });
    }
    if (t && t.ready && t.ready.then) {
      t.ready.then(function () {
        root.animate(
          { clipPath: clip },
          { duration: duration || 460, easing: 'ease-in-out', fill: 'forwards', pseudoElement: '::view-transition-new(app-shell)' }
        );
      }).catch(function () {});
    }
  }

  /* =========================================================================
     RENDERING HELPERS (shared by home snapshot & projects feed)
     ========================================================================= */
  function scoreBand(v) { return v >= 75 ? 'high' : (v >= 45 ? 'mid' : 'low'); }

  function unreadCountFor(srcId) {
    return SOURCES[srcId].projects.filter(function (p) { return p.unread; }).length;
  }

  function buildCardHTML(p) {
    var band = scoreBand(p.score);
    var stateAttr = p.state ? ' data-state="' + p.state + '"' : '';
    var pill = '<span class="score-pill" data-band="' + band + '"' + stateAttr + ' title="مؤشر نسبي من 100 لاحتمال الفوز">' + p.score + '</span>';

    if (p.unread) {
      var chips = p.skills.slice(0, 2).map(function (sk) { return '<span class="skill-chip">' + sk + '</span>'; }).join('');
      return (
        '<article class="project-card unread section-row" onclick="V4.openProject(\'' + p.id + '\')">' +
          '<span class="new-ribbon"><span>جديد</span></span>' +
          '<div class="card-head"><h3 class="card-title">' + p.title + '</h3>' + pill + '</div>' +
          '<p class="card-desc">' + p.desc + '</p>' +
          (chips ? '<div class="card-chips">' + chips + '</div>' : '') +
          '<div class="card-meta"><span class="budget-val" dir="ltr">' + p.budget + '</span><span>' + p.client + ' · ' + p.time + '</span></div>' +
        '</article>'
      );
    }

    var failBar = p.status === 'failed'
      ? '<div class="fail-bar"><span><i class="fa-solid fa-triangle-exclamation" style="margin-left:5px;"></i>فشل الإثراء</span><button onclick="V4.retryEnrichment(event, \'' + p.id + '\', this)">إعادة المحاولة</button></div>'
      : '';

    return (
      '<article class="project-card read section-row" onclick="V4.openProject(\'' + p.id + '\')" style="cursor: pointer;">' +
        '<div class="card-head"><h3 class="card-title">' + p.title + '</h3>' + pill + '</div>' +
        failBar +
        '<div class="card-meta"><span class="' + (p.status === 'failed' ? '' : 'budget-val') + '" dir="ltr">' + p.budget + '</span><span>' + p.client + ' · ' + p.time + '</span></div>' +
      '</article>'
    );
  }

  /* =========================================================================
     CHROME: header / bottom nav / sheets / toast — injected once per page
     ========================================================================= */
  function headerHTML() {
    return (
      '<header class="app-bar">' +
        '<a class="me-avatar" id="me-entry" data-me="photo" href="v4-profile.html" aria-label="ملفك الشخصي">' +
          '<img id="me-photo" alt="" src="data:image/svg+xml;utf8,<svg xmlns=\'http://www.w3.org/2000/svg\' viewBox=\'0 0 44 44\'><rect width=\'44\' height=\'44\' fill=\'%23FFE3B3\'/><circle cx=\'22\' cy=\'16.5\' r=\'7\' fill=\'%239A6100\'/><path d=\'M5.5 44c0-9.4 7.4-14.5 16.5-14.5S38.5 34.6 38.5 44z\' fill=\'%239A6100\'/></svg>" />' +
          '<span id="me-initials" hidden>أع</span>' +
          '<i id="me-glyph" class="fa-regular fa-user" hidden></i>' +
          '<span class="status-dot"></span>' +
        '</a>' +
        '<button class="platform-pill" id="platform-switcher-btn" aria-haspopup="dialog" aria-label="تغيير المنصة">' +
          '<span class="tile" id="hdr-tile">م</span>' +
          '<span style="font-size: 13.5px; font-weight: 800;" id="hdr-platform-name">مستقل</span>' +
          '<span class="live-dot" id="hdr-live-dot" title="حالة الفحص"></span>' +
          '<i class="fa-solid fa-chevron-down" style="font-size: 10px; color: var(--ink-3);"></i>' +
        '</button>' +
        '<div style="display: flex; align-items: center; gap: 2px;">' +
          '<a class="icon-btn" id="notif-entry" href="v4-notifications.html" aria-label="التنبيهات">' +
            '<i class="fa-regular fa-bell"></i><span class="notif-dot"></span>' +
          '</a>' +
          '<button class="icon-btn" id="theme-toggle" aria-label="تبديل الوضع الداكن">' +
            '<i id="theme-icon" class="fa-regular fa-moon"></i>' +
          '</button>' +
        '</div>' +
      '</header>'
    );
  }

  function navHTML(activeId) {
    var tabs = TABS.map(function (t) {
      var active = t.id === activeId;
      var badge = '';
      if (t.id === 'home') badge = '<span class="nav-live-dot" id="nav-home-dot"></span>';
      if (t.id === 'projects') badge = '<span class="nav-unread-badge" id="nav-unread-badge">2</span>';
      return (
        '<a class="nav-tab' + (active ? ' active' : '') + '" href="' + t.file + '"' +
          (active ? ' aria-current="page"' : '') + ' data-v4-tab="' + t.id + '">' +
          '<span class="nav-icon-wrap"><i class="fa-solid ' + t.icon + '"></i>' + badge + '</span>' +
          '<span>' + t.label + '</span>' +
        '</a>'
      );
    }).join('');
    return '<nav class="bottom-nav" aria-label="التنقل الرئيسي">' + tabs + '</nav>';
  }

  function sheetsHTML() {
    return (
      /* SOURCE SWITCHER */
      '<div class="sheet-overlay" id="sources-sheet" role="dialog" aria-modal="true" aria-labelledby="sources-title">' +
        '<div class="sheet-panel">' +
          '<div class="sheet-handle"></div>' +
          '<div class="sheet-header">' +
            '<div style="display: flex; align-items: center; gap: 8px;">' +
              '<h2 id="sources-title">اختر المنصة</h2>' +
              '<span class="skill-chip" id="total-unread-pill">6 غير مقروء</span>' +
            '</div>' +
            '<button class="icon-btn" style="width: 30px; height: 30px;" aria-label="إغلاق" data-v4-close><i class="fa-solid fa-xmark"></i></button>' +
          '</div>' +
          '<div class="sheet-body" id="sources-list"></div>' +
          '<div class="sheet-footer">' +
            '<button class="btn-outline-brand" style="border-style: dashed;" data-v4-toast="يمكنك ربط منصات جديدة قريباً" data-v4-close>' +
              '<i class="fa-solid fa-plus" style="font-size: 11px;"></i><span>إضافة منصة أخرى</span>' +
            '</button>' +
          '</div>' +
        '</div>' +
      '</div>' +

      /* PIPELINE RADAR & WORKERS */
      '<div class="sheet-overlay" id="pipeline-sheet" role="dialog" aria-modal="true" aria-labelledby="pipeline-title">' +
        '<div class="sheet-panel">' +
          '<div class="sheet-handle"></div>' +
          '<div class="sheet-header">' +
            '<div style="display: flex; align-items: center; gap: 8px;">' +
              '<h2 id="pipeline-title">خط المعالجة</h2>' +
              '<span class="skill-chip" id="pipeline-src-chip">مستقل</span>' +
            '</div>' +
            '<button class="icon-btn" style="width: 30px; height: 30px;" aria-label="إغلاق" data-v4-close><i class="fa-solid fa-xmark"></i></button>' +
          '</div>' +
          '<div class="sheet-body" style="display: flex; flex-direction: column; gap: 14px;">' +
            '<div style="display: flex; justify-content: center;" id="radar-wrap">' +
              '<svg width="132" height="132" viewBox="0 0 140 140" role="img" aria-label="رادار خط المعالجة">' +
                '<circle cx="70" cy="70" r="66" fill="none" stroke="var(--line)" stroke-width="1" />' +
                '<circle cx="70" cy="70" r="46" fill="none" stroke="var(--line)" stroke-width="1" stroke-dasharray="3 4" />' +
                '<circle cx="70" cy="70" r="26" fill="none" stroke="var(--line)" stroke-width="1" stroke-dasharray="3 4" />' +
                '<g class="radar-sweep">' +
                  '<line x1="70" y1="70" x2="70" y2="6" stroke="var(--brand)" stroke-width="2" opacity="0.55" />' +
                '</g>' +
                '<circle cx="70" cy="24" r="5" fill="var(--brand)" />' +
                '<circle cx="104" cy="95" r="5" fill="var(--accent-positive)" />' +
                '<circle cx="38" cy="100" r="5" fill="#d97706" />' +
                '<text x="70" y="75" text-anchor="middle" font-size="15" font-weight="800" fill="var(--ink-1)" font-family="Tajawal, sans-serif">3</text>' +
              '</svg>' +
            '</div>' +
            '<div class="grid-2" style="font-size: 12px;">' +
              '<div style="background: var(--surface-2); border: 1px solid var(--line); border-radius: 12px; padding: 10px;">' +
                '<div style="display: flex; justify-content: space-between; margin-bottom: 4px;">' +
                  '<span style="color: var(--ink-3);">الاكتشاف</span><strong style="color: var(--ink-1);">6/ساعة</strong>' +
                '</div>' +
                '<div style="display: flex; justify-content: space-between;">' +
                  '<span style="color: var(--ink-3);">آخر فحص</span><strong id="sheet-last-scan" style="color: var(--ink-1);">منذ 12 ث</strong>' +
                '</div>' +
              '</div>' +
              '<div style="background: var(--surface-2); border: 1px solid var(--line); border-radius: 12px; padding: 10px; display: flex; flex-direction: column; justify-content: space-between;">' +
                '<div style="display: flex; justify-content: space-between;">' +
                  '<span style="color: var(--ink-3);">الطابور</span><strong style="color: var(--ink-1);">3 · 40٪</strong>' +
                '</div>' +
                '<div style="height: 6px; border-radius: 999px; background: var(--line); overflow: hidden; margin-top: 8px;">' +
                  '<div style="width: 40%; height: 100%; background: var(--brand); border-radius: 999px;"></div>' +
                '</div>' +
              '</div>' +
            '</div>' +
            '<div style="display: flex; flex-direction: column; gap: 8px; font-size: 12px;">' +
              '<div style="display: flex; align-items: center; gap: 8px;">' +
                '<span style="width: 8px; height: 8px; border-radius: 50%; background: var(--accent-positive); flex-shrink: 0;"></span>' +
                '<strong style="color: var(--ink-1);">عامل 1</strong>' +
                '<span style="color: var(--ink-3); overflow: hidden; text-overflow: ellipsis; white-space: nowrap;">تحليل متطلبات المشروع…</span>' +
              '</div>' +
              '<div style="display: flex; align-items: center; gap: 8px;">' +
                '<span style="width: 8px; height: 8px; border-radius: 50%; background: var(--accent-warn); flex-shrink: 0;"></span>' +
                '<strong style="color: var(--ink-1);">عامل 2</strong>' +
                '<span style="color: var(--ink-3); overflow: hidden; text-overflow: ellipsis; white-space: nowrap;">جلب بيانات العميل والميزانية…</span>' +
              '</div>' +
              '<div style="display: flex; align-items: center; gap: 8px;">' +
                '<span style="width: 8px; height: 8px; border-radius: 50%; background: var(--line); flex-shrink: 0;"></span>' +
                '<strong style="color: var(--ink-1);">عامل 3</strong>' +
                '<span style="color: var(--ink-3);">خامل</span>' +
              '</div>' +
            '</div>' +
          '</div>' +
        '</div>' +
      '</div>' +

      /* FILTERS (opened only from v4-projects; commit/clear live on that page) */
      '<div class="sheet-overlay" id="filters-sheet" role="dialog" aria-modal="true" aria-labelledby="filters-title">' +
        '<div class="sheet-panel">' +
          '<div class="sheet-handle"></div>' +
          '<div class="sheet-header">' +
            '<h2 id="filters-title"><i class="fa-solid fa-sliders" style="color: var(--brand-ink); margin-left: 6px; font-size: 13px;"></i>الفلاتر</h2>' +
            '<button class="icon-btn" style="width: 30px; height: 30px;" aria-label="إغلاق" data-v4-close><i class="fa-solid fa-xmark"></i></button>' +
          '</div>' +
          '<div class="sheet-body" style="display: flex; flex-direction: column; gap: 14px;">' +
            '<div>' +
              '<span class="field-label">فلاتر سريعة</span>' +
              '<div style="display: flex; flex-wrap: wrap; gap: 7px;" id="quick-filters">' +
                '<button class="fchip" data-qf="unread" aria-pressed="false" onclick="V4.toggleChip(this)">غير مقروء فقط</button>' +
                '<button class="fchip" data-qf="enriched" aria-pressed="false" onclick="V4.toggleChip(this)">تم الإثراء</button>' +
                '<button class="fchip" data-qf="high-score" aria-pressed="false" onclick="V4.toggleChip(this)">مؤشر عالٍ (75+)</button>' +
              '</div>' +
            '</div>' +
            '<div class="grid-2">' +
              '<div>' +
                '<label class="field-label" for="min-budget-input">الميزانية الدنيا</label>' +
                '<input id="min-budget-input" class="v4-input" type="number" dir="ltr" placeholder="500" />' +
              '</div>' +
              '<div>' +
                '<label class="field-label" for="sort-select">الترتيب حسب</label>' +
                '<select id="sort-select" class="v4-select">' +
                  '<option value="latest">الأحدث أولاً</option>' +
                  '<option value="score">الأعلى مؤشرًا</option>' +
                  '<option value="budget">الميزانية</option>' +
                '</select>' +
              '</div>' +
            '</div>' +
            '<div style="font-size: 11px; color: var(--ink-3);">تُطبَّق الفلاتر على المنصة النشطة فقط — كل منصة تحتفظ بفلاترها.</div>' +
          '</div>' +
          '<div class="sheet-footer" style="display: flex; align-items: center; justify-content: space-between; gap: 10px;">' +
            '<button style="border: 0; background: transparent; color: var(--ink-3); font-size: 12.5px; font-weight: 700; cursor: pointer;" onclick="V4.clearAllFilters()">مسح الكل</button>' +
            '<div style="display: flex; gap: 8px;">' +
              '<button class="btn-ghost" data-v4-close>إلغاء</button>' +
              '<button class="btn-primary-brand" style="width: auto; padding: 8px 18px; border-radius: 10px; font-size: 12.5px;" onclick="V4.commitFilters()">تطبيق</button>' +
            '</div>' +
          '</div>' +
        '</div>' +
      '</div>' +

      /* PLATFORM MANAGER — enable/disable + active selection, scales to any
         number of sources (sheet body scrolls). Row tap = set active;
         switch = enable/disable. Rendered by renderPlatformsSheet(). */
      '<div class="sheet-overlay" id="platforms-sheet" role="dialog" aria-modal="true" aria-labelledby="platforms-title">' +
        '<div class="sheet-panel">' +
          '<div class="sheet-handle"></div>' +
          '<div class="sheet-header">' +
            '<h2 id="platforms-title">المنصات</h2>' +
            '<button class="icon-btn" style="width: 30px; height: 30px;" aria-label="إغلاق" data-v4-close><i class="fa-solid fa-xmark"></i></button>' +
          '</div>' +
          '<div class="sheet-body" id="platforms-list" style="display: flex; flex-direction: column; gap: 4px;"></div>' +
          '<div class="sheet-footer" style="font-size: 11px; color: var(--ink-3); line-height: 1.7; padding-top: 4px;">' +
            'إيقاف منصة يوقف فحصها وإثراءها وتنبيهاتها فقط — المشاريع المحفوظة والتنقل تبقى. يجب إبقاء منصة واحدة مفعّلة على الأقل. اضغط على الصف لتعيينها كنشطة.' +
          '</div>' +
        '</div>' +
      '</div>' +

      '<div class="toast" id="toast" role="status" aria-live="polite"></div>'
    );
  }

  /* =========================================================================
     CHROME STATE SYNC (header, nav badges, sheet chips, interval seg)
     ========================================================================= */
  function updateChrome() {
    var s = SOURCES[currentSource];
    var unread = unreadCountFor(currentSource);

    var tile = document.getElementById('hdr-tile');
    var name = document.getElementById('hdr-platform-name');
    var live = document.getElementById('hdr-live-dot');
    if (tile) tile.textContent = s.tile;
    if (name) name.textContent = s.name;
    if (live) live.classList.toggle('stopped', !s.running);

    var homeDot = document.getElementById('nav-home-dot');
    if (homeDot) homeDot.classList.toggle('stopped', !s.running);
    var navBadge = document.getElementById('nav-unread-badge');
    if (navBadge) {
      navBadge.textContent = String(unread);
      navBadge.classList.toggle('hidden', unread === 0);
    }

    var srcChip = document.getElementById('pipeline-src-chip');
    if (srcChip) srcChip.textContent = s.name;
    var lastScan = document.getElementById('sheet-last-scan');
    if (lastScan) lastScan.textContent = s.running ? s.lastScan : 'متوقف';
    var radar = document.getElementById('radar-wrap');
    if (radar) radar.classList.toggle('radar-paused', !s.running);
    var totalPill = document.getElementById('total-unread-pill');
    if (totalPill) {
      var total = enabledSources().reduce(function (n, id) { return n + unreadCountFor(id); }, 0);
      totalPill.textContent = total + ' غير مقروء';
    }

    // Interval segmented control lives on v4-more only.
    var seg = document.getElementById('interval-seg');
    if (seg) {
      seg.querySelectorAll('.seg-btn').forEach(function (b) {
        b.classList.toggle('active', parseInt(b.getAttribute('data-sec'), 10) === s.interval);
      });
    }

    syncPlatformRows();
  }

  function renderSourcesSheet() {
    var listEl = document.getElementById('sources-list');
    if (!listEl) return;
    listEl.innerHTML = '';

    Object.keys(SOURCES).forEach(function (id) {
      var s = SOURCES[id];
      var enabled = s.enabled !== false;
      var u = enabled ? unreadCountFor(id) : 0;
      var active = enabled && id === currentSource;
      var btn = document.createElement('button');
      btn.className = 'source-row' + (active ? ' active' : '') + (enabled ? '' : ' source-off');
      btn.onclick = function () {
        if (!enabled) { showToast('المنصة معطّلة — فعّلها من الإعدادات'); return; }
        selectSource(id);
      };
      btn.innerHTML =
        '<div style="display:flex;align-items:center;gap:10px;min-width:0;' + (enabled ? '' : 'opacity:.45;filter:grayscale(.6);') + '">' +
          '<div class="s-tile" style="background:' + s.color + ';color:' + s.on + ';">' + s.tile + '</div>' +
          '<div style="min-width:0;">' +
            '<div style="font-size:14px;font-weight:800;color:var(--ink-1);display:flex;align-items:center;gap:6px;">' +
              '<span>' + s.name + '</span>' +
              (enabled
                ? '<span style="width:7px;height:7px;border-radius:50%;background:' + (s.running ? 'var(--accent-positive)' : 'var(--accent-danger)') + ';"></span>'
                : '<span style="font-size:10px;color:var(--ink-3);font-weight:700;">معطّلة</span>') +
            '</div>' +
            '<div style="font-size:11px;color:var(--ink-3);">' + s.domain + ' · ' + (enabled ? (s.running ? 'يعمل' : 'متوقف') : 'الفحص متوقف') + '</div>' +
          '</div>' +
        '</div>' +
        '<div style="display:flex;align-items:center;gap:8px;flex-shrink:0;">' +
          (u > 0 ? '<span class="skill-chip">' + u + '</span>' : '') +
          (active ? '<i class="fa-solid fa-circle-check" style="color:var(--brand);font-size:15px;"></i>' : (enabled ? '<i class="fa-regular fa-circle" style="color:var(--line);font-size:15px;"></i>' : '')) +
        '</div>';
      listEl.appendChild(btn);
    });
  }

  /* Platform manager sheet: one row per source — tap selects it as active,
     the switch enables/disables scanning. Disabled rows desaturate fully. */
  function renderPlatformsSheet() {
    var list = document.getElementById('platforms-list');
    if (!list) return;
    list.innerHTML = Object.keys(SOURCES).map(function (id) {
      var s = SOURCES[id];
      var enabled = s.enabled !== false;
      var active = enabled && id === currentSource;
      return '<div class="platform-row' + (active ? ' active' : '') + (enabled ? '' : ' off') + '" data-prow="' + id + '" onclick="V4.platformRowClick(\'' + id + '\')" role="button">' +
        '<span class="s-tile" style="background:' + s.color + ';color:' + s.on + ';' + (enabled ? '' : 'filter:grayscale(1);opacity:.5;') + '">' + s.tile + '</span>' +
        '<span style="flex:1;min-width:0;display:flex;flex-direction:column;gap:1px;">' +
          '<b style="font-size:13.5px;font-weight:800;color:var(--ink-1);">' + s.name + '</b>' +
          '<i style="font-style:normal;font-size:11px;color:var(--ink-3);font-weight:500;">' +
            s.domain + ' · ' + (enabled ? (s.running ? 'يعمل' : 'متوقف') : 'الفحص متوقف — معطّلة') + '</i>' +
        '</span>' +
        (active ? '<i class="fa-solid fa-circle-check" style="color:var(--brand);font-size:15px;"></i>' : '') +
        '<button class="switch" role="switch" aria-checked="' + enabled + '" aria-label="تفعيل ' + s.name + '" onclick="event.stopPropagation();V4.platformSwitch(\'' + id + '\', this)"></button>' +
      '</div>';
    }).join('');
  }

  function platformRowClick(id) {
    var s = SOURCES[id];
    if (!s) return;
    if (s.enabled === false) { showToast('المنصة معطّلة — فعّلها أولاً'); return; }
    if (id !== currentSource) selectSource(id);
    else closeSheets();
  }

  /* =========================================================================
     INTERACTIONS
     ========================================================================= */
  function applySource(srcId) {
    currentSource = srcId;
    document.documentElement.setAttribute('data-source', srcId);
    lsSet('mostaqlk-source', srcId);
    updateChrome();
    hooks.viewRender();
  }

  function selectSource(srcId) {
    closeSheets();
    if (srcId === currentSource) return;
    var origin = document.getElementById('platform-switcher-btn');
    setTimeout(function () {
      runMorph(origin, function () { applySource(srcId); }, 480);
    }, 50);
  }

  function syncThemeUI(dark) {
    var icon = document.getElementById('theme-icon');
    if (icon) icon.className = dark ? 'fa-solid fa-sun' : 'fa-regular fa-moon';
    var sw = document.getElementById('sw-dark');
    if (sw) sw.setAttribute('aria-checked', String(dark));
    var meta = document.querySelector('meta[name="theme-color"]');
    if (meta) meta.setAttribute('content', dark ? '#1e293b' : '#ffffff');
    var rowStatus = document.getElementById('themeRowStatus');
    if (rowStatus) rowStatus.textContent = dark ? 'مُفعَّل' : 'مُعطَّل';
    var darkSwitch = document.getElementById('darkSwitch');
    if (darkSwitch) {
      darkSwitch.classList.toggle('on', dark);
      darkSwitch.setAttribute('aria-pressed', String(dark));
    }
  }

  function toggleTheme(originEl) {
    runMorph(originEl || document.getElementById('theme-toggle'), function () {
      var dark = document.documentElement.classList.toggle('dark');
      syncThemeUI(dark);
      lsSet('mostaqlk-theme', dark ? 'dark' : 'light');
      try {
        var u = new URL(window.location.href);
        u.searchParams.set('theme', dark ? 'dark' : 'light');
        history.replaceState(null, '', u);
      } catch (e) {}
    }, 420);
  }

  function markProjectRead(projId) {
    var s = SOURCES[currentSource];
    var p = s.projects.find(function (item) { return item.id === projId; });
    if (p && p.unread) {
      p.unread = false;
      if (navigator.vibrate) navigator.vibrate(10);
      updateChrome();
      hooks.onDataChange();
      hooks.viewRender();
    }
  }

  function markAllRead() {
    SOURCES[currentSource].projects.forEach(function (p) { p.unread = false; });
    if (navigator.vibrate) navigator.vibrate(10);
    updateChrome();
    hooks.onDataChange();
    hooks.viewRender();
    showToast('تم تحديد جميع المشاريع كمقروءة');
  }

  function retryEnrichment(e, projId, btn) {
    e.stopPropagation();
    btn.innerHTML = '<i class="fa-solid fa-spinner fa-spin"></i>';
    btn.disabled = true;
    setTimeout(function () {
      var p = SOURCES[currentSource].projects.find(function (item) { return item.id === projId; });
      if (p) { p.status = 'enriched'; p.budget = '450 – 700 $'; p.budgetNum = 450; }
      updateChrome();
      hooks.onDataChange();
      hooks.viewRender();
      showToast('تم إثراء المشروع بنجاح');
    }, 800);
  }

  function toggleChip(chip) {
    var pressed = chip.getAttribute('aria-pressed') === 'true';
    chip.setAttribute('aria-pressed', String(!pressed));
  }

  /* Filters sheet delegates: v4-projects registers the real implementations. */
  function commitFilters() { if (window.V4_PAGE && V4_PAGE.commitFilters) V4_PAGE.commitFilters(); }
  function clearAllFilters() { if (window.V4_PAGE && V4_PAGE.clearAllFilters) V4_PAGE.clearAllFilters(); }

  function setIntervalOpt(sec) {
    SOURCES[currentSource].interval = sec;
    updateChrome();
    showToast('تم ضبط وتيرة الفحص على ' + sec + ' ثانية');
  }

  function toggleSwitch(btn, msg) {
    var checked = btn.getAttribute('aria-checked') === 'true';
    btn.setAttribute('aria-checked', String(!checked));
    if (msg) showToast(msg);
  }

  /* Enable/disable a platform (More → المنصات). Last-enabled guard mirrors
     the desktop settings contract: one platform must stay on. */
  function platformSwitch(srcId, btn) {
    var s = SOURCES[srcId];
    if (!s) return;
    var enabling = s.enabled === false;
    if (!enabling && enabledSources().length <= 1) {
      showToast('يجب إبقاء منصة واحدة مفعّلة على الأقل');
      if (navigator.vibrate) navigator.vibrate([20, 40, 20]);
      return;
    }
    s.enabled = enabling;
    persistEnabled();
    if (navigator.vibrate) navigator.vibrate(10);
    showToast(s.name + (enabling ? ' — تم تفعيل المنصة' : ' — تم إيقاف المنصة'));
    if (!enabling && srcId === currentSource) {
      var next = enabledSources()[0];
      if (next) {
        // Morph to the next enabled platform FIRST; only then let the sheet
        // close — closing before the animation reads as a glitch.
        var origin = document.getElementById('platform-switcher-btn') || btn;
        runMorph(origin, function () { applySource(next); }, 480);
        setTimeout(function () { closeSheets(); }, 540);
      }
    }
    updateChrome();
    renderPlatformsSheet();
    renderSourcesSheet();
  }

  function syncPlatformRows() {
    document.querySelectorAll('[data-psrc-row]').forEach(function (row) {
      var id = row.getAttribute('data-psrc-row');
      var s = SOURCES[id];
      if (!s) return;
      var on = s.enabled !== false;
      row.classList.toggle('platform-off', !on);
      var sw = row.querySelector('.switch');
      if (sw) sw.setAttribute('aria-checked', String(on));
      var sub = row.querySelector('[data-psrc-sub]');
      if (sub) sub.textContent = on ? (s.domain + ' · ' + (s.running ? 'يعمل' : 'متوقف')) : 'معطّلة — المشاريع المحفوظة متاحة';
    });
    var sc = document.getElementById('sources-count');
    if (sc) sc.textContent = enabledSources().length + ' مفعّلة';
  }

  function toggleScoreVisibility(btn) {
    var checked = btn.getAttribute('aria-checked') === 'true';
    var next = !checked;
    btn.setAttribute('aria-checked', String(next));
    if (appEl) appEl.classList.toggle('hide-scores', !next);
  }

  /* ?me= / ?state=me-* avatar variant + ?score=off / ?state=scores-off.
     'photo' is the explicit default — the params toolbox can reset to it. */
  function applyMeVariant(me) {
    var el = document.getElementById('me-entry');
    if (!el || (me !== 'photo' && me !== 'initials' && me !== 'none')) return;
    el.setAttribute('data-me', me);
    var photo = document.getElementById('me-photo');
    var initials = document.getElementById('me-initials');
    var glyph = document.getElementById('me-glyph');
    if (photo) photo.hidden = (me !== 'photo');
    if (initials) initials.hidden = (me !== 'initials');
    if (glyph) glyph.hidden = (me !== 'none');
  }

  function meVariantParam() {
    var st = window.PF && PF.state;
    if (st === 'me-initials') return 'initials';
    if (st === 'me-none') return 'none';
    var m = qs().get('me');
    if (m === 'initials' || m === 'none') return m;
    // The profile page persists avatar choices to localStorage — honor them
    // when no explicit ?me= param is present.
    var storedMe = ls('mostaqlk-me-variant');
    return (storedMe === 'initials' || storedMe === 'none') ? storedMe : null;
  }

  function scoresHiddenParam() {
    if (window.PF && PF.state === 'scores-off') return true;
    return qs().get('score') === 'off';
  }

  function openSheet(id) {
    closeSheets();
    if (id === 'sources-sheet') renderSourcesSheet();
    if (id === 'platforms-sheet') renderPlatformsSheet();
    var el = document.getElementById(id);
    if (el) { el.classList.add('open'); prepareSheet(el); }
  }
  function closeSheets() {
    document.querySelectorAll('.sheet-overlay.open').forEach(function (s) {
      s.classList.remove('open');
      resetSheetPanel(s);
    });
  }

  /* ---- Draggable sheet detents (native bottom-sheet feel) ---------------
     Detents: open (translateY 0) / peek (~76px of header visible) / dismiss.
     Drag starts on the handle/header grab zone; release picks the nearest
     detent using release velocity, then CSS transition settles it. */
  var SHEET_GRAB = '.sheet-handle, .sheet-header';
  var SHEET_EASE = 'transform .3s cubic-bezier(.22,.61,.36,1)';
  var SHEET_REDUCED = window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches;
  var activeSheetDrag = null;

  function resetSheetPanel(overlay) {
    var p = overlay.querySelector('.sheet-panel');
    overlay._sheet = null;
    if (!p) return;
    p.classList.remove('is-dragging');
    p.style.transition = '';
    p.style.transform = '';
    p.style.height = '';
  }

  function prepareSheet(overlay) {
    var panel = overlay.querySelector('.sheet-panel');
    if (!panel) return;
    resetSheetPanel(overlay);
    // Measure once the open transition has laid the panel out.
    setTimeout(function () {
      if (!overlay.classList.contains('open')) return;
      var appH = overlay.clientHeight || panel.parentElement.clientHeight;
      var natural = panel.scrollHeight;
      var h = Math.min(natural, Math.round(appH * 0.82));
      panel.style.height = h + 'px';
      overlay._sheet = {
        ty: 0, h: h,
        peek: h > 160 ? h - 76 : -1,
        pid: null, startY: 0, startTy: 0,
        lastY: 0, lastT: 0, vel: 0
      };
    }, 80);
  }

  function sheetDragStart(e) {
    var overlay = e.target.closest('.sheet-overlay');
    if (!overlay || !overlay.classList.contains('open')) return;
    if (e.target.closest('button, a, input, select, textarea, [data-v4-close]')) return;
    if (!e.target.closest(SHEET_GRAB)) return;
    var st = overlay._sheet;
    if (!st || st.pid !== null) return;
    var panel = overlay.querySelector('.sheet-panel');
    st.pid = e.pointerId;
    st.startY = e.clientY;
    st.startTy = st.ty;
    st.lastY = e.clientY;
    st.lastT = e.timeStamp || 0;
    st.vel = 0;
    panel.classList.add('is-dragging');
    try { panel.setPointerCapture(e.pointerId); } catch (err) {}
    activeSheetDrag = { overlay: overlay, panel: panel, st: st };
  }

  function sheetDragMove(e) {
    var d = activeSheetDrag;
    if (!d || e.pointerId !== d.st.pid) return;
    var now = e.timeStamp || 0;
    var dt = now - d.st.lastT;
    if (dt > 0) {
      var inst = ((e.clientY - d.st.lastY) / dt) * 1000; // px/s
      d.st.vel = d.st.vel * 0.7 + inst * 0.3;
      d.st.lastY = e.clientY;
      d.st.lastT = now;
    }
    var ty = d.st.startTy + (e.clientY - d.st.startY);
    // Rubber-band: resist upward past open and downward past dismiss.
    if (ty < 0) ty = ty * 0.3;
    var maxTy = d.st.h + 48;
    if (ty > maxTy) ty = maxTy + (ty - maxTy) * 0.3;
    d.st.ty = ty;
    d.panel.style.transform = 'translateY(' + ty + 'px)';
  }

  function sheetDragEnd(e) {
    var d = activeSheetDrag;
    if (!d || (e && e.pointerId !== d.st.pid)) return;
    activeSheetDrag = null;
    var st = d.st, panel = d.panel, overlay = d.overlay;
    st.pid = null;
    panel.classList.remove('is-dragging');
    if (!overlay.classList.contains('open')) { resetSheetPanel(overlay); return; }

    // Project the landing point with release velocity (~0.22s fling).
    var projected = st.ty + st.vel * 0.22;
    var closed = st.h;                       // translateY(100%) equivalent
    var peek = st.peek > 0 ? st.peek : -1;
    var mid = peek > 0 ? (peek + closed) / 2 : closed * 0.55;
    var target;
    if (projected > mid || (st.vel > 1000 && st.ty > closed * 0.45)) {
      target = 'closed';
    } else if (peek > 0) {
      target = projected > peek * 0.55 ? 'peek' : 'open';
    } else {
      target = projected > closed * 0.4 ? 'closed' : 'open';
    }

    if (target === 'closed') {
      // Slide the rest of the way off, then drop the open class so the
      // overlay fades and the panel's base translateY(100%) takes over.
      panel.style.transition = SHEET_REDUCED ? 'none' : 'transform .22s cubic-bezier(.4,0,.7,.4)';
      panel.style.transform = 'translateY(' + (st.h + 48) + 'px)';
      setTimeout(function () { closeSheets(); }, SHEET_REDUCED ? 0 : 200);
      return;
    }
    var ty = target === 'peek' ? peek : 0;
    st.ty = ty;
    panel.style.transition = SHEET_REDUCED ? 'none' : SHEET_EASE;
    panel.style.transform = ty === 0 ? '' : 'translateY(' + ty + 'px)';
    if (ty === 0) st.ty = 0;
  }

  document.addEventListener('pointerdown', sheetDragStart, true);
  window.addEventListener('pointermove', sheetDragMove, { passive: true });
  window.addEventListener('pointerup', sheetDragEnd);
  window.addEventListener('pointercancel', sheetDragEnd);

  // Scrim tap dismisses the top sheet (native modal-sheet behavior).
  document.addEventListener('click', function (e) {
    var overlay = e.target.closest && e.target.closest('.sheet-overlay');
    if (overlay && e.target === overlay) closeSheets();
  });

  var toastTimer = null;
  function showToast(msg) {
    var el = document.getElementById('toast');
    if (!el) return;
    el.textContent = msg;
    el.classList.add('show');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(function () { el.classList.remove('show'); }, 2000);
  }

  /* In-gallery navigation: plain <a href> works on direct opens; inside the
     playfile index iframe we postMessage so the card retargets instead of
     navigating the tiny frame. Progressive enhancement — never required. */
  function navigateToHref(href) {
    if (window.parent === window) { location.href = href; return; }
    var qi = href.indexOf('?');
    var page = (qi === -1 ? href : href.slice(0, qi)).replace(/^.*\//, '').replace(/\.html$/, '');
    var query = qi === -1 ? '' : href.slice(qi + 1);
    window.parent.postMessage({ type: 'NAVIGATE', page: page, query: query }, '*');
  }

  /* Tapping a project card opens its details page (and marks it read —
     native contract: opening content consumes the unread state). */
  function openProject(projId) {
    var p = SOURCES[currentSource].projects.find(function (item) { return item.id === projId; });
    if (!p) return;
    markProjectRead(projId);
    var keep = [];
    ['theme', 'me', 'score'].forEach(function (k) {
      var v = qs().get(k);
      if (v) keep.push(k + '=' + encodeURIComponent(v));
    });
    var href = 'v4-project-details.html?source=' + currentSource + '&p=' + encodeURIComponent(projId);
    if (keep.length) href += '&' + keep.join('&');
    navigateToHref(href);
  }
  function wireChrome(activeId) {
    var top = document.getElementById('v4-top');
    var bottom = document.getElementById('v4-bottom');
    if (top) top.innerHTML = headerHTML();
    if (bottom) bottom.innerHTML = navHTML(activeId) + sheetsHTML();

    // Avatar + bell entries carry the live core params so pushed screens
    // open in the same theme/source/avatar/score context (device params
    // live in the studio chrome and are remembered separately).
    var keep = [];
    ['theme', 'source', 'me', 'score'].forEach(function (k) {
      var v = qs().get(k);
      if (v) keep.push(k + '=' + encodeURIComponent(v));
    });
    var carryQuery = keep.length ? '?' + keep.join('&') : '';
    var meLink = document.getElementById('me-entry');
    if (meLink) meLink.setAttribute('href', 'v4-profile.html' + carryQuery);
    var notifLink = document.getElementById('notif-entry');
    if (notifLink) notifLink.setAttribute('href', 'v4-notifications.html' + carryQuery);

    var shell = appEl || document;
    shell.addEventListener('click', function (e) {
      var toastBtn = e.target.closest('[data-v4-toast]');
      if (toastBtn) {
        showToast(toastBtn.getAttribute('data-v4-toast'));
        if (toastBtn.hasAttribute('data-v4-close')) closeSheets();
        return;
      }
      if (e.target.closest('[data-v4-close]')) { closeSheets(); return; }
      if (e.target.closest('#platform-switcher-btn')) { openSheet('sources-sheet'); return; }
      if (e.target.closest('#theme-toggle')) { toggleTheme(e.target.closest('#theme-toggle')); return; }
      if (e.target.closest('.pipeline-row-btn')) { openSheet('pipeline-sheet'); return; }
      if (e.target.closest('#pipeline-row-btn')) { openSheet('pipeline-sheet'); return; }

      // Intercept in-app page links only when hosted inside a gallery iframe.
      var a = e.target.closest('a[href$=".html"]');
      if (a && window.parent !== window) {
        e.preventDefault();
        navigateToHref(a.getAttribute('href') || '');
      }
    });

    document.addEventListener('keydown', function (e) { if (e.key === 'Escape') closeSheets(); });
    syncThemeUI(document.documentElement.classList.contains('dark'));
  }

  /* =========================================================================
     PUBLIC API
     ========================================================================= */
  window.V4 = {
    SOURCES: SOURCES,
    TABS: TABS,
    currentSource: function () { return currentSource; },
    src: function () { return SOURCES[currentSource]; },
    unreadCountFor: unreadCountFor,
    scoreBand: scoreBand,
    buildCardHTML: buildCardHTML,
    mount: function (viewId, pageHooks) {
      hooks.viewRender = (pageHooks && pageHooks.viewRender) || function () {};
      hooks.onDataChange = (pageHooks && pageHooks.onDataChange) || function () {};
      window.V4_PAGE = pageHooks || {};
      applyEnabledFromStorage();
      document.documentElement.setAttribute('data-source', currentSource);
      wireChrome(viewId);
      updateChrome();
      var me = meVariantParam();
      if (me) applyMeVariant(me);
      // Custom uploaded avatar (set on v4-profile) overrides the default art.
      var mePhoto = ls('mostaqlk-me-photo');
      if (mePhoto) {
        var meImg = document.getElementById('me-photo');
        if (meImg) meImg.src = mePhoto;
      }
      if (scoresHiddenParam() && appEl) {
        appEl.classList.add('hide-scores');
        var sw = document.getElementById('sw-score');
        if (sw) sw.setAttribute('aria-checked', 'false');
      }
      hooks.viewRender();
    },
    selectSource: selectSource,
    toggleTheme: toggleTheme,
    markProjectRead: markProjectRead,
    openProject: openProject,
    markAllRead: markAllRead,
    retryEnrichment: retryEnrichment,
    toggleChip: toggleChip,
    commitFilters: commitFilters,
    clearAllFilters: clearAllFilters,
    setIntervalOpt: setIntervalOpt,
    toggleSwitch: toggleSwitch,
    toggleScoreVisibility: toggleScoreVisibility,
    platformSwitch: platformSwitch,
    platformRowClick: platformRowClick,
    syncPlatformRows: syncPlatformRows,
    openSheet: openSheet,
    closeSheets: closeSheets,
    showToast: showToast,
    applySource: applySource,
    updateChrome: updateChrome,
    renderSourcesSheet: renderSourcesSheet
  };
})();
