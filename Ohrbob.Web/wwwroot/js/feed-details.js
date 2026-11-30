/* Feed details pivot, live tiles, episode search and add-to-station.
   Loaded once by _Layout; every handler is delegated so it survives htmx swaps
   and browser back/forward history restores. */
(function () {
    'use strict';

    function rootOf(element) {
        return element ? element.closest('.feed-details') : null;
    }

    function pivotParts(root) {
        return {
            tabs: Array.prototype.slice.call(root.querySelectorAll('.fd-pivot-tab')),
            pages: Array.prototype.slice.call(root.querySelectorAll('.fd-pivot-page')),
            pagesTrack: root.querySelector('.fd-pivot-pages'),
            navTrack: root.querySelector('.fd-pivot-track')
        };
    }

    function activate(root, index, options) {
        var parts = pivotParts(root);
        if (!parts.tabs.length || !parts.pagesTrack) return;

        var next = Math.max(0, Math.min(parts.tabs.length - 1, index));
        root.dataset.fdActive = String(next);

        parts.tabs.forEach(function (tab, i) {
            var active = i === next;
            tab.classList.toggle('is-active', active);
            tab.setAttribute('aria-selected', active ? 'true' : 'false');
            tab.setAttribute('tabindex', active ? '0' : '-1');
        });

        parts.pages.forEach(function (page, i) {
            var active = i === next;
            page.classList.toggle('is-active', active);
            page.setAttribute('aria-hidden', active ? 'false' : 'true');
            page.inert = !active;
        });

        // Pages are 90% wide so the next tab peeks on the right. Shift by the
        // active page's actual offset rather than a full viewport.
        var offset = parts.pages[next].offsetLeft - parts.pages[0].offsetLeft;
        parts.pagesTrack.style.transform = 'translateX(-' + offset + 'px)';

        // The pivot is a horizontal strip, so its height would otherwise be the
        // tallest page (often the episode list). Size it to the active page.
        syncHeight(root, next);

        var tab = parts.tabs[next];
        if (tab && parts.navTrack) {
            var padding = parseFloat(getComputedStyle(parts.navTrack).paddingLeft) || 0;
            var shift = Math.max(0, tab.offsetLeft - padding);
            parts.navTrack.style.transform = 'translateX(' + (-shift) + 'px)';
        }

        if (options && options.reveal) {
            var nav = root.querySelector('.fd-pivot-nav-wrap');
            if (nav) nav.scrollIntoView({ behavior: 'smooth', block: 'start' });
        }
    }

    function syncHeight(root, index) {
        var parts = pivotParts(root);
        var page = parts.pages[index];
        if (page && parts.pagesTrack) {
            parts.pagesTrack.style.height = page.offsetHeight + 'px';
        }
    }

    function countTo(element, target) {
        if (!element || element.dataset.fdCounted === '1') return;
        element.dataset.fdCounted = '1';

        var from = Number(element.textContent) || 0;
        var start = performance.now();

        function frame(now) {
            var progress = Math.min(1, (now - start) / 850);
            var eased = 1 - Math.pow(1 - progress, 3);
            element.textContent = String(Math.round(from + (target - from) * eased));
            if (progress < 1) requestAnimationFrame(frame);
        }

        requestAnimationFrame(frame);
    }

    function initialise(root) {
        if (!root) return;

        var activeTab = root.querySelector('.fd-pivot-tab.is-active');
        activate(root, activeTab ? Number(activeTab.dataset.fdTab) : 0);

        root.querySelectorAll('[data-count]').forEach(function (element) {
            countTo(element, Number(element.dataset.count));
        });

        var form = root.querySelector('#fd-add-form');
        if (form) updateAddState(form);

        if (window.OhrbobPivotDrag) {
            var parts = pivotParts(root);
            window.OhrbobPivotDrag.attach({
                nav: parts.navTrack,
                pages: parts.pagesTrack,
                viewport: root.querySelector('.fd-pivot-viewport'),
                count: parts.tabs.length,
                getActive: function () { return Number(root.dataset.fdActive || 0); },
                offset: function (index) {
                    return parts.pages[index].offsetLeft - parts.pages[0].offsetLeft;
                },
                navShift: function (index) {
                    var tab = parts.tabs[index];
                    var padding = parseFloat(getComputedStyle(parts.navTrack).paddingLeft) || 0;
                    return -Math.max(0, tab.offsetLeft - padding);
                },
                activate: function (index) { activate(root, index); }
            });
        }
    }

    function initAll() {
        document.querySelectorAll('.feed-details').forEach(initialise);
    }

    document.addEventListener('DOMContentLoaded', initAll);
    document.addEventListener('htmx:afterSwap', initAll);
    window.addEventListener('load', initAll);
    window.addEventListener('resize', function () {
        document.querySelectorAll('.feed-details').forEach(function (root) {
            syncHeight(root, Number(root.dataset.fdActive || 0));
        });
    });

    /* ------------------------------------------------------------------
       Pivot clicks, CTA jumps and live tile flips
       ------------------------------------------------------------------ */
    document.addEventListener('click', function (event) {
        var tab = event.target.closest('.fd-pivot-tab');
        if (tab) {
            var tabRoot = rootOf(tab);
            if (tabRoot) activate(tabRoot, Number(tab.dataset.fdTab));
            return;
        }

        var jump = event.target.closest('[data-fd-goto]');
        if (jump) {
            var jumpRoot = rootOf(jump);
            if (jumpRoot) activate(jumpRoot, Number(jump.dataset.fdGoto), { reveal: true });
            return;
        }

        var tile = event.target.closest('.tile[data-fd-tile]');
        if (tile) {
            var flipped = tile.classList.toggle('is-flipped');
            tile.setAttribute('aria-pressed', flipped ? 'true' : 'false');
        }
    });

    document.addEventListener('keydown', function (event) {
        var tab = event.target.closest('.fd-pivot-tab');
        if (!tab || (event.key !== 'ArrowRight' && event.key !== 'ArrowLeft')) return;

        var root = rootOf(tab);
        if (!root) return;

        event.preventDefault();
        var tabs = Array.prototype.slice.call(root.querySelectorAll('.fd-pivot-tab'));
        var current = tabs.indexOf(tab);
        var next = Math.max(0, Math.min(tabs.length - 1, current + (event.key === 'ArrowRight' ? 1 : -1)));
        activate(root, next);
        tabs[next].focus();
    });

    /* ------------------------------------------------------------------
       Episode search
       ------------------------------------------------------------------ */
    document.addEventListener('input', function (event) {
        if (event.target.id !== 'fd-episode-search') return;
        var root = rootOf(event.target);
        if (!root) return;

        var query = event.target.value.trim().toLowerCase();
        var rows = Array.prototype.slice.call(root.querySelectorAll('[data-fd-episode]'));
        var visible = 0;

        rows.forEach(function (row) {
            var match = !query || row.textContent.toLowerCase().indexOf(query) !== -1;
            row.style.display = match ? '' : 'none';
            if (match) visible += 1;
        });

        var empty = root.querySelector('#fd-search-empty');
        if (empty) empty.classList.toggle('is-visible', rows.length > 0 && visible === 0);
        syncHeight(root, Number(root.dataset.fdActive || 0));
    });

    /* ------------------------------------------------------------------
       Add to station
       ------------------------------------------------------------------ */
    function selectedStations(form) {
        return Array.prototype.slice.call(form.querySelectorAll('input[name="stationIds"]:checked'));
    }

    function updateAddState(form) {
        var createNew = form.querySelector('#fd-create-new');
        var wrap = form.querySelector('#fd-new-station-wrap');
        var name = form.querySelector('#fd-new-station');
        var submit = form.querySelector('#fd-add-submit');
        if (!submit) return;

        if (wrap) wrap.style.display = createNew && createNew.checked ? 'block' : 'none';

        var hasSelection = selectedStations(form).length > 0;
        var validNew = createNew && createNew.checked && name && name.value.trim().length > 0;
        submit.disabled = !(hasSelection || validNew);
    }

    function toast(message, type) {
        document.body.dispatchEvent(new CustomEvent('showToast', {
            detail: { message: message, type: type || 'success' }
        }));
    }

    function buildPayload(form) {
        return {
            feedUrl: form.dataset.feedUrl,
            feedTitle: form.dataset.feedTitle,
            stationIds: selectedStations(form).map(function (input) { return input.value; }),
            createNewStation: !!(form.querySelector('#fd-create-new') && form.querySelector('#fd-create-new').checked),
            newStationName: (form.querySelector('#fd-new-station') || {}).value || ''
        };
    }

    function submitAdd(form, confirmed) {
        var payload = buildPayload(form);
        var submit = form.querySelector('#fd-add-submit');
        var status = form.querySelector('#fd-add-status');

        if (!confirmed) {
            var already = selectedStations(form)
                .filter(function (input) {
                    return (input.getAttribute('data-feeds') || '').split(';').indexOf(payload.feedUrl) !== -1;
                })
                .map(function (input) {
                    var row = input.closest('.fd-station');
                    return row ? row.querySelector('.fd-station-name').textContent.trim() : 'that station';
                });

            if (already.length > 0) {
                var message = already.length === 1
                    ? 'The station \'' + already[0] + '\' already has this podcast. Are you sure you want to add it again?'
                    : 'The stations ' + already.map(function (name) { return '\'' + name + '\''; }).join(', ') +
                      ' already have this podcast. Are you sure you want to add it again?';
                if (typeof window.showConfirmationModal === 'function') {
                    window.showConfirmationModal(message, function () { submitAdd(form, true); });
                    return;
                }
            }
        }

        if (submit) submit.disabled = true;

        fetch('/Discover/AddFeed', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(payload)
        })
        .then(function (response) {
            if (!response.ok) {
                return response.text().then(function (text) {
                    throw new Error(text || 'Could not add this feed.');
                });
            }

            var trigger = response.headers.get('HX-Trigger');
            if (trigger) {
                try {
                    var events = JSON.parse(trigger);
                    Object.keys(events).forEach(function (name) {
                        document.body.dispatchEvent(new CustomEvent(name, { detail: events[name] }));
                    });
                } catch (error) {
                    // The server still added the feed; a missing toast is not fatal.
                }
            }

            if (status) status.textContent = 'Feed added. Refresh your stations to see it.';
        })
        .catch(function (error) {
            if (status) status.textContent = error.message;
            toast(error.message || 'Could not add this feed.', 'danger');
        })
        .finally(function () {
            if (submit) submit.disabled = false;
        });
    }

    document.addEventListener('change', function (event) {
        var form = event.target.closest('#fd-add-form');
        if (!form) return;
        updateAddState(form);
        var root = rootOf(form);
        if (root) syncHeight(root, Number(root.dataset.fdActive || 0));
    });

    document.addEventListener('input', function (event) {
        if (!event.target.closest('#fd-add-form')) return;
        var form = event.target.closest('#fd-add-form');
        if (!form) return;
        updateAddState(form);
        var root = rootOf(form);
        if (root) syncHeight(root, Number(root.dataset.fdActive || 0));
    });

    document.addEventListener('submit', function (event) {
        var form = event.target.closest('#fd-add-form');
        if (!form) return;
        event.preventDefault();
        submitAdd(form, false);
    });
})();
