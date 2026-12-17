// Shared Metro pivot tabs: the large, scrollable tab header used by the station
// editor and the account page. The consuming view owns the pane markup; this
// module handles activation, the sliding panorama, the tab-row scroll, keyboard
// arrows and pointer dragging (through pivot-drag.js).
(function () {
    'use strict';

    function init(config) {
        var nav = config.nav;
        var track = config.track;
        var viewport = config.viewport;
        var pages = config.pages;
        if (!nav || !track || !viewport || !pages) return null;

        // Re-initialising the same markup (e.g. a resize-driven call) refreshes
        // the layout but never binds the listeners twice.
        if (nav.__pivotTabs) {
            nav.__pivotTabs.refresh();
            return nav.__pivotTabs;
        }

        var tabs = Array.prototype.slice.call(nav.querySelectorAll('.panorama__tab'));
        var panes = Array.prototype.slice.call(pages.querySelectorAll(':scope > .tab-pane'));
        if (!tabs.length || !panes.length) return null;

        var clampToViewport = !!config.clampToViewport;
        var active = Math.max(0, tabs.findIndex(function (tab) {
            return tab.classList.contains('is-active');
        }));

        function gap() {
            var style = getComputedStyle(pages);
            var value = parseFloat(style.columnGap || style.gap);
            return isNaN(value) ? 0 : value;
        }

        // How many panes fit in the viewport at once. 88%-wide editor panes
        // round to 1; the account's fixed thirds round to 3 (or 2 on narrower
        // desktop widths).
        function visiblePaneCount() {
            var paneWidth = panes[0].offsetWidth;
            if (!paneWidth) return 1;
            return Math.max(1, Math.round((viewport.clientWidth + gap()) / (paneWidth + gap())));
        }

        function maxTranslate() {
            return Math.max(0, pages.scrollWidth - viewport.clientWidth);
        }

        function offset(index) {
            var raw = panes[index].offsetLeft - panes[0].offsetLeft;
            return clampToViewport ? Math.min(raw, maxTranslate()) : raw;
        }

        // Keep the tail of the previous tab visible so the row reads as a
        // scrollable strip and users can see there is a tab to the left.
        var previousTabPeek = 56;

        function navShift(index) {
            var tab = tabs[index];
            if (!tab) return 0;
            var padding = parseFloat(getComputedStyle(track).paddingLeft) || 0;
            var raw = -Math.max(0, tab.offsetLeft - padding);
            if (index > 0) {
                var previous = tabs[index - 1];
                var gap = Math.max(0, tab.offsetLeft - (previous.offsetLeft + previous.offsetWidth));
                raw += Math.min(previous.offsetWidth, previousTabPeek) + gap;
            }
            var min = Math.min(0, nav.clientWidth - track.scrollWidth);
            return Math.max(min, raw);
        }

        function syncHeight() {
            panes.forEach(function (pane) {
                pane.style.height = '';
                pane.style.overflow = '';
            });

            if (config.fitActive) {
                viewport.style.height = panes[active].offsetHeight + 'px';
                return;
            }

            // The panorama is as tall as its tallest pane, so the page height
            // stays stable while sliding between sections.
            var tallest = panes.reduce(function (height, pane) {
                return Math.max(height, pane.offsetHeight);
            }, 0);
            viewport.style.height = tallest + 'px';
        }

        function updateInteractivity(translate) {
            var multi = visiblePaneCount() > 1;
            var start = translate;
            var end = translate + viewport.clientWidth;

            panes.forEach(function (pane, i) {
                var hidden;
                if (!multi) {
                    hidden = i !== active;
                } else {
                    var left = pane.offsetLeft - panes[0].offsetLeft;
                    var right = left + pane.offsetWidth;
                    hidden = right <= start + 1 || left >= end - 1;
                }
                pane.inert = hidden;
                pane.setAttribute('aria-hidden', hidden ? 'true' : 'false');
            });
        }

        function activate(index, userInitiated) {
            active = Math.max(0, Math.min(panes.length - 1, index));

            tabs.forEach(function (tab, i) {
                var isActive = i === active;
                tab.classList.toggle('is-active', isActive);
                tab.setAttribute('aria-selected', isActive ? 'true' : 'false');
                tab.setAttribute('tabindex', isActive ? '0' : '-1');
            });

            panes.forEach(function (pane, i) {
                var isActive = i === active;
                pane.classList.toggle('active', isActive);
                pane.classList.toggle('show', isActive);
            });

            var translate = offset(active);
            pages.style.transform = 'translateX(-' + translate + 'px)';
            track.style.transform = 'translateX(' + navShift(active) + 'px)';

            updateInteractivity(translate);
            syncHeight();

            if (typeof config.onActivate === 'function') {
                config.onActivate(active, !!userInitiated);
            }
        }

        tabs.forEach(function (tab, i) {
            tab.addEventListener('click', function () {
                activate(i, true);
            });
        });

        nav.addEventListener('keydown', function (event) {
            if (event.key !== 'ArrowRight' && event.key !== 'ArrowLeft') return;
            event.preventDefault();
            var next = event.key === 'ArrowRight'
                ? Math.min(panes.length - 1, active + 1)
                : Math.max(0, active - 1);
            activate(next, true);
            tabs[next].focus();
        });

        if (window.OhrbobPivotDrag) {
            window.OhrbobPivotDrag.attach({
                nav: track,
                pages: pages,
                viewport: viewport,
                count: panes.length,
                enabled: function () { return true; },
                getActive: function () { return active; },
                offset: offset,
                navShift: navShift,
                activate: function (index, userInitiated) {
                    activate(index, !!userInitiated);
                }
            });
        }

        function refresh() {
            activate(active, false);
        }

        window.addEventListener('resize', refresh);

        var api = {
            refresh: refresh,
            activate: activate,
            sync: syncHeight
        };
        nav.__pivotTabs = api;
        if (config.root) config.root.__panorama = api;
        refresh();
        return api;
    }

    // The component is self-initialising: any [data-panorama] wrapper that contains
    // the standard nav/track/viewport/pages markup is wired up on load and after an
    // htmx swap (boosted navigation replaces #main-content, outside the script tags).
    function autoInit(scope) {
        var roots = (scope || document).querySelectorAll('[data-panorama]');
        Array.prototype.forEach.call(roots, function (root) {
            var nav = root.querySelector('.panorama__nav');
            var track = root.querySelector('.panorama__track');
            var viewport = root.querySelector('.panorama__viewport');
            var pages = root.querySelector('.panorama__pages');
            if (!nav || !track || !viewport || !pages) return;

            var config = {
                nav: nav,
                track: track,
                viewport: viewport,
                pages: pages,
                root: root,
                fitActive: root.getAttribute('data-panorama-fit') === 'active'
            };
            var status = root.querySelector('[data-panorama-status]');
            if (status) {
                config.onActivate = function (index) {
                    var tabs = nav.querySelectorAll('.panorama__tab');
                    if (tabs[index]) status.textContent = tabs[index].textContent.trim();
                };
            }

            init(config);
        });
    }

    function startAutoInit() {
        autoInit(document);
        document.body.addEventListener('htmx:afterSettle', function () {
            autoInit(document);
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', startAutoInit);
    } else {
        startAutoInit();
    }

    // Any control can jump the panorama to a tab: data-panorama-goto="<index>".
    document.addEventListener('click', function (event) {
        var trigger = event.target.closest('[data-panorama-goto]');
        if (!trigger) return;

        var root = trigger.closest('[data-panorama]');
        if (!root || !root.__panorama) return;

        event.preventDefault();
        root.__panorama.activate(Number(trigger.getAttribute('data-panorama-goto')), true);

        var nav = root.querySelector('.panorama__nav-wrap');
        if (nav) nav.scrollIntoView({ behavior: 'smooth', block: 'start' });
    });

    window.OhrbobPanorama = { init: init };
})();
