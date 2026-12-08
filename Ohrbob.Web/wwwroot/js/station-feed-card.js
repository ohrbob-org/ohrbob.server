// Shared behaviour for the station feed card: the playback-order toggle and the
// span input. Stations listen for the bubbling `stationfeedchange` event to
// persist the schedule; the demo pages get the visual behaviour for free.
(function () {
    'use strict';

    function setOrder(card, value) {
        const track = card.querySelector('.playback-order-toggle');
        const input = card.querySelector('.playback-order-value');
        if (!track || !input) return;

        input.value = value;
        track.setAttribute('aria-valuenow', value);

        const icon = track.querySelector('.slider-thumb-container i');
        if (icon) {
            icon.className = 'bi ' + (value === 1 ? 'bi-sort-down' : (value === 2 ? 'bi-shuffle' : 'bi-sort-up')) + ' text-white';
        }

        card.dispatchEvent(new CustomEvent('stationfeedchange', {
            bubbles: true,
            detail: { kind: 'order', value: value }
        }));
    }

    // Backwards-compatible entry point used by older pages/tests.
    window.setPlaybackOrder = function (index, value) {
        const track = document.getElementById('sliderTrack-' + index);
        const card = track && track.closest('.card-station-feed');
        if (card) setOrder(card, Number(value));
    };

    document.addEventListener('click', function (event) {
        const button = event.target.closest('[data-feed-order]');
        if (!button) return;

        const card = button.closest('.card-station-feed');
        if (!card) return;

        event.preventDefault();
        setOrder(card, Number(button.getAttribute('data-feed-order')));
    });

    document.addEventListener('change', function (event) {
        const input = event.target.closest('.episodes-input');
        if (!input) return;

        let value = parseInt(input.value, 10);
        if (isNaN(value)) value = 1;
        value = Math.max(1, Math.min(99, value));
        input.value = value;

        const card = input.closest('.card-station-feed');
        if (card) {
            card.dispatchEvent(new CustomEvent('stationfeedchange', {
                bubbles: true,
                detail: { kind: 'span', value: value }
            }));
        }
    });
})();
