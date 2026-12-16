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

        var picker = root.querySelector('[data-station-picker]');
        if (picker && window.OhrbobStationPicker) {
            window.OhrbobStationPicker.refreshPicker(picker);
        }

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

})();
