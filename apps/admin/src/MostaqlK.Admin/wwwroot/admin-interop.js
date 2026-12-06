(() => {
    'use strict';

    const drawerState = {
        dotNet: null,
        drawer: null,
        closeButton: null,
        menuButton: null,
        restoreFocus: null,
        previousOverflow: '',
        open: false,
        breakpoint: null,
        onBreakpointChange: null
    };

    function isMobileLayout() {
        return drawerState.breakpoint ? drawerState.breakpoint.matches : window.matchMedia('(max-width: 959px)').matches;
    }

    function setDrawerHidden(hidden) {
        if (!drawerState.drawer) return;
        if (hidden) {
            drawerState.drawer.setAttribute('inert', '');
            drawerState.drawer.setAttribute('aria-hidden', 'true');
        } else {
            drawerState.drawer.removeAttribute('inert');
            drawerState.drawer.removeAttribute('aria-hidden');
        }
    }

    function setInert(inert) {
        document.querySelectorAll('[data-shell-inert]').forEach((element) => {
            if (inert) {
                element.setAttribute('inert', '');
                element.setAttribute('aria-hidden', 'true');
            } else {
                element.removeAttribute('inert');
                element.removeAttribute('aria-hidden');
            }
        });
    }

    function focusableElements(container) {
        return Array.from(container.querySelectorAll('a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), summary, [tabindex]:not([tabindex="-1"])'))
            .filter((element) => element.getClientRects().length > 0);
    }

    function trapFocus(event) {
        if (event.key !== 'Tab' || !drawerState.open || !drawerState.drawer) return;
        const elements = focusableElements(drawerState.drawer);
        if (elements.length === 0) return;
        const first = elements[0];
        const last = elements[elements.length - 1];
        if (!drawerState.drawer.contains(document.activeElement)) {
            event.preventDefault();
            first.focus();
        } else if (event.shiftKey && document.activeElement === first) {
            event.preventDefault();
            last.focus();
        } else if (!event.shiftKey && document.activeElement === last) {
            event.preventDefault();
            first.focus();
        }
    }

    function openDrawer(drawer, closeButton, menuButton) {
        if (!drawer || !isMobileLayout() || drawerState.open) return;
        drawerState.drawer = drawer;
        drawerState.closeButton = closeButton;
        drawerState.menuButton = menuButton;
        drawerState.restoreFocus = document.activeElement;
        drawerState.previousOverflow = document.body.style.overflow;
        drawerState.open = true;
        setDrawerHidden(false);
        document.body.classList.add('is-mobile-open');
        document.body.style.overflow = 'hidden';
        drawer.setAttribute('role', 'dialog');
        drawer.setAttribute('aria-modal', 'true');
        setInert(true);
        if (closeButton) closeButton.focus();
    }

    function closeDrawer(drawer, menuButton) {
        drawerState.open = false;
        document.body.classList.remove('is-mobile-open');
        document.body.style.overflow = drawerState.previousOverflow;
        if (drawer) {
            drawer.removeAttribute('role');
            drawer.removeAttribute('aria-modal');
        }
        setInert(false);
        setDrawerHidden(isMobileLayout());
        const mobile = isMobileLayout();
        const target = mobile
            ? (drawerState.restoreFocus || menuButton)
            : document.getElementById('main-content');
        if (target && typeof target.focus === 'function') target.focus();
        drawerState.restoreFocus = null;
    }

    function initializeDrawer(dotNet, drawer, closeButton, menuButton) {
        drawerState.dotNet = dotNet;
        drawerState.drawer = drawer;
        drawerState.closeButton = closeButton;
        drawerState.menuButton = menuButton;
        document.removeEventListener('keydown', trapFocus);
        document.addEventListener('keydown', trapFocus);
        document.removeEventListener('keydown', escapeDrawer);
        document.addEventListener('keydown', escapeDrawer);

        const navigation = drawer && drawer.querySelector('.rail-nav');
        if (navigation) {
            navigation.removeEventListener('keydown', navigateWithKeyboard);
            navigation.addEventListener('keydown', navigateWithKeyboard);
        }

        if (drawerState.breakpoint) {
            if (drawerState.breakpoint.removeEventListener) {
                drawerState.breakpoint.removeEventListener('change', drawerState.onBreakpointChange);
            } else if (drawerState.breakpoint.removeListener) {
                drawerState.breakpoint.removeListener(drawerState.onBreakpointChange);
            }
        }
        drawerState.breakpoint = window.matchMedia('(max-width: 959px)');
        drawerState.onBreakpointChange = (event) => {
            if (!event.matches && drawerState.open) {
                closeDrawer(drawerState.drawer, drawerState.menuButton);
            }
            setDrawerHidden(event.matches && !drawerState.open);
            if (drawerState.dotNet) {
                drawerState.dotNet.invokeMethodAsync('SetMobileLayout', event.matches).catch(() => {});
            }
        };
        if (drawerState.breakpoint.addEventListener) {
            drawerState.breakpoint.addEventListener('change', drawerState.onBreakpointChange);
        } else if (drawerState.breakpoint.addListener) {
            drawerState.breakpoint.addListener(drawerState.onBreakpointChange);
        }
        setDrawerHidden(isMobileLayout() && !drawerState.open);
        if (drawerState.dotNet) {
            drawerState.dotNet.invokeMethodAsync('SetMobileLayout', isMobileLayout()).catch(() => {});
        }
    }

    function disposeDrawer() {
        document.removeEventListener('keydown', trapFocus);
        document.removeEventListener('keydown', escapeDrawer);
        if (drawerState.drawer) {
            const navigation = drawerState.drawer.querySelector('.rail-nav');
            if (navigation) navigation.removeEventListener('keydown', navigateWithKeyboard);
        }
        if (drawerState.breakpoint && drawerState.onBreakpointChange) {
            if (drawerState.breakpoint.removeEventListener) {
                drawerState.breakpoint.removeEventListener('change', drawerState.onBreakpointChange);
            } else if (drawerState.breakpoint.removeListener) {
                drawerState.breakpoint.removeListener(drawerState.onBreakpointChange);
            }
        }
        drawerState.breakpoint = null;
        drawerState.onBreakpointChange = null;
        drawerState.dotNet = null;
        drawerState.drawer = null;
    }

    function escapeDrawer(event) {
        if (event.key !== 'Escape' || !drawerState.open) return;
        event.preventDefault();
        const dotNet = drawerState.dotNet;
        const drawer = drawerState.drawer;
        const menuButton = drawerState.menuButton;
        closeDrawer(drawer, menuButton);
        if (dotNet) dotNet.invokeMethodAsync('CloseDrawerFromBrowser').catch(() => {});
    }

    function navigateWithKeyboard(event) {
        const keys = ['ArrowDown', 'ArrowUp', 'Home', 'End'];
        if (!keys.includes(event.key)) return;
        const links = Array.from(event.currentTarget.querySelectorAll('.nav-link[href]'));
        const current = links.indexOf(document.activeElement);
        if (current < 0) return;
        event.preventDefault();
        let next = current;
        if (event.key === 'ArrowDown') next = (current + 1) % links.length;
        if (event.key === 'ArrowUp') next = (current - 1 + links.length) % links.length;
        if (event.key === 'Home') next = 0;
        if (event.key === 'End') next = links.length - 1;
        links[next].focus();
    }

    function focusNavigation(key, currentIndex) {
        const links = Array.from(document.querySelectorAll('.rail-nav .nav-link[href]'));
        if (links.length === 0) return;
        let next = currentIndex;
        if (key === 'ArrowDown') next = (currentIndex + 1) % links.length;
        if (key === 'ArrowUp') next = (currentIndex - 1 + links.length) % links.length;
        if (key === 'Home') next = 0;
        if (key === 'End') next = links.length - 1;
        links[Math.max(0, Math.min(links.length - 1, next))].focus();
    }

    function downloadUrl(url, fileName) {
        const anchor = document.createElement('a');
        anchor.href = url;
        anchor.download = fileName || '';
        anchor.rel = 'noopener';
        anchor.style.display = 'none';
        document.body.appendChild(anchor);
        anchor.click();
        anchor.remove();
    }

    function exportFileName(response) {
        const disposition = response.headers.get('Content-Disposition') || '';
        const match = /filename\*=(?:[^']*'')?([^;]+)|filename="?([^";]+)"?/i.exec(disposition);
        const raw = match && (match[1] || match[2]);
        if (!raw) return null;
        try {
            return decodeURIComponent(raw.trim().replace(/^"|"$/g, ''));
        } catch {
            return raw.trim();
        }
    }

    async function downloadExport(url) {
        const response = await fetch(url, { credentials: 'same-origin' });
        if (!response.ok) {
            let title = null;
            try {
                const problem = await response.json();
                title = problem && problem.title ? problem.title : null;
            } catch {
                // A failure body that is not problem details still carries a status code.
            }
            return { ok: false, statusCode: response.status, title: title };
        }

        const fileName = exportFileName(response) || 'mostaqlk-export';
        const blob = await response.blob();
        const objectUrl = URL.createObjectURL(blob);
        try {
            downloadUrl(objectUrl, fileName);
        } finally {
            // The browser needs the object URL alive until the download is handed off.
            window.setTimeout(() => URL.revokeObjectURL(objectUrl), 1000);
        }
        return { ok: true, statusCode: response.status, title: null };
    }

    const connectionState = {
        dotNet: null,
        banner: null,
        modal: null,
        onNetworkChange: null,
        onReconnectState: null
    };

    const reconnectStates = {
        show: 'reconnecting',
        retrying: 'reconnecting',
        paused: 'reconnecting',
        hide: 'connected',
        failed: 'disconnected',
        rejected: 'disconnected'
    };

    function reportConnection(state) {
        if (connectionState.dotNet) {
            connectionState.dotNet.invokeMethodAsync('ReportConnectionState', state).catch(() => {});
        }
    }

    function updateNetworkStatus() {
        reportConnection(navigator.onLine ? 'connected' : 'disconnected');
    }

    function initializeConnectionStatus(dotNet) {
        connectionState.dotNet = dotNet;
        connectionState.banner = document.getElementById('connection-banner');
        connectionState.modal = document.getElementById('components-reconnect-modal');
        connectionState.onNetworkChange = updateNetworkStatus;
        window.addEventListener('offline', connectionState.onNetworkChange);
        window.addEventListener('online', connectionState.onNetworkChange);
        if (connectionState.banner) {
            connectionState.banner.addEventListener('click', reloadOnRequest);
        }
        if (connectionState.modal) {
            connectionState.onReconnectState = (event) => {
                const state = event.detail && reconnectStates[event.detail.state];
                if (state) reportConnection(state);
            };
            connectionState.modal.addEventListener('components-reconnect-state-changed', connectionState.onReconnectState);
        }
        updateNetworkStatus();
    }

    function disposeConnectionStatus() {
        if (connectionState.banner) {
            connectionState.banner.removeEventListener('click', reloadOnRequest);
        }
        if (connectionState.onNetworkChange) {
            window.removeEventListener('offline', connectionState.onNetworkChange);
            window.removeEventListener('online', connectionState.onNetworkChange);
        }
        if (connectionState.modal && connectionState.onReconnectState) {
            connectionState.modal.removeEventListener('components-reconnect-state-changed', connectionState.onReconnectState);
        }
        connectionState.dotNet = null;
        connectionState.banner = null;
        connectionState.modal = null;
        connectionState.onNetworkChange = null;
        connectionState.onReconnectState = null;
    }

    function reloadOnRequest(event) {
        const target = event.target;
        if (target && typeof target.closest === 'function' && target.closest('[data-connection-reload]')) {
            window.location.reload();
        }
    }

    const chartObservers = new WeakMap();

    function observeChartVisibility(element, dotNetRef) {
        if (!element || !dotNetRef) return false;
        if ((window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches)
            || typeof IntersectionObserver === 'undefined') {
            dotNetRef.invokeMethodAsync('OnChartVisible').catch(() => {});
            return true;
        }

        unobserveChartVisibility(element);
        const observer = new IntersectionObserver((entries) => {
            for (const entry of entries) {
                if (entry.isIntersecting || entry.intersectionRatio > 0) {
                    unobserveChartVisibility(element);
                    dotNetRef.invokeMethodAsync('OnChartVisible').catch(() => {});
                    break;
                }
            }
        }, { threshold: 0.12, rootMargin: '0px 0px -24px 0px' });

        chartObservers.set(element, observer);
        observer.observe(element);
        return true;
    }

    function unobserveChartVisibility(element) {
        if (!element) return;
        const observer = chartObservers.get(element);
        if (observer) {
            observer.disconnect();
            chartObservers.delete(element);
        }
    }

    window.adminInterop = {
        initializeDrawer,
        disposeDrawer,
        openDrawer,
        closeDrawer,
        focusNavigation,
        downloadUrl,
        downloadExport,
        initializeConnectionStatus,
        disposeConnectionStatus,
        observeChartVisibility,
        unobserveChartVisibility,
        markShellReady: () => { document.documentElement.dataset.adminShellReady = 'true'; },
        replaceUrl: (url) => window.history.replaceState(null, '', url),
        reducedMotion: () => window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches,
        isDocumentVisible: () => document.visibilityState !== 'hidden',
        focusMain: () => {
            const main = document.getElementById('main-content');
            if (main) main.focus();
        }
    };
})();
