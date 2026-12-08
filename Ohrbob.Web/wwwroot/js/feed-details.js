/* Feed details pivot, live tiles, episode search and add-to-station.
   Loaded once by _Layout; every handler is delegated so it survives htmx swaps
   and browser back/forward history restores. */
(function () {
    'use strict';

    function rootOf(element) {
        return element ? element.closest('.feed-details') : null;
    }

    function syncHeight(root) {
        if (root && root.__panorama) root.__panorama.sync();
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

        root.querySelectorAll('[data-count]').forEach(function (element) {
            countTo(element, Number(element.dataset.count));
        });

        var form = root.querySelector('#fd-add-form');
        if (form) updateAddState(form);

        syncHeight(root);
    }

    function initAll() {
        document.querySelectorAll('.feed-details').forEach(initialise);
    }

    document.addEventListener('DOMContentLoaded', initAll);
    document.addEventListener('htmx:afterSwap', initAll);
    window.addEventListener('load', initAll);

    /* ------------------------------------------------------------------
       Live tile flips
       ------------------------------------------------------------------ */
    document.addEventListener('click', function (event) {
        var tile = event.target.closest('.tile[data-fd-tile]');
        if (tile) {
            var flipped = tile.classList.toggle('is-flipped');
            tile.setAttribute('aria-pressed', flipped ? 'true' : 'false');
        }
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
        syncHeight(root);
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
        if (root) syncHeight(root);
    });

    document.addEventListener('input', function (event) {
        if (!event.target.closest('#fd-add-form')) return;
        var form = event.target.closest('#fd-add-form');
        if (!form) return;
        updateAddState(form);
        var root = rootOf(form);
        if (root) syncHeight(root);
    });

    document.addEventListener('submit', function (event) {
        var form = event.target.closest('#fd-add-form');
        if (!form) return;
        event.preventDefault();
        submitAdd(form, false);
    });
})();
