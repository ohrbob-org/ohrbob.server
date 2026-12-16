/* Station editor "discover" modal: search podcasts and add one to the current
   station with a single click on the card's plus button. Delegated handlers on
   document survive htmx swaps and modal re-openings. */
(function () {
    'use strict';

    if (window.__ohrbobStationDiscoverBound) return;
    window.__ohrbobStationDiscoverBound = true;

    var EMPTY_MESSAGE = 'Search for a podcast to add it to this station.';

    function toast(message, type) {
        document.body.dispatchEvent(new CustomEvent('showToast', {
            detail: { message: message, type: type || 'success' }
        }));
    }

    function modalElement() {
        return document.getElementById('stationDiscoverModal');
    }

    function resultsElement() {
        return document.getElementById('station-discover-results');
    }

    function stationId() {
        var container = document.getElementById('rotationContainer');
        return container ? container.getAttribute('data-station-id') || '' : '';
    }

    function resetModal() {
        var input = document.getElementById('station-discover-search');
        if (input) input.value = '';
        var results = resultsElement();
        if (results) {
            results.innerHTML = '<p class="discover-results__empty">' + EMPTY_MESSAGE + '</p>';
        }
    }

    function openModal() {
        var modalEl = modalElement();
        if (!modalEl || typeof bootstrap === 'undefined') return;

        resetModal();
        modalEl.addEventListener('shown.bs.modal', function () {
            var input = document.getElementById('station-discover-search');
            if (input) input.focus();
        }, { once: true });
        bootstrap.Modal.getOrCreateInstance(modalEl).show();
    }

    function dispatchTriggerEvents(response) {
        var trigger = response.headers.get('HX-Trigger');
        if (!trigger) return null;
        try {
            var events = JSON.parse(trigger);
            Object.keys(events).forEach(function (name) {
                document.body.dispatchEvent(new CustomEvent(name, { detail: events[name] }));
            });
            return events;
        } catch (error) {
            return null;
        }
    }

    function addPodcast(button) {
        var card = button.closest('.podcast-card');
        var feedUrl = button.dataset.feedUrl || (card && card.dataset.feedUrl) || '';
        var feedTitle = button.dataset.feedTitle || (card && card.dataset.feedTitle) || '';
        var station = stationId();
        if (!feedUrl || !feedTitle || !station || button.disabled) return;

        button.disabled = true;
        fetch('/Discover/AddFeed', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                feedUrl: feedUrl,
                feedTitle: feedTitle,
                stationIds: [station],
                createNewStation: false
            })
        }).then(function (response) {
            if (response.ok) {
                dispatchTriggerEvents(response);
                var modalEl = modalElement();
                if (modalEl && typeof bootstrap !== 'undefined') {
                    bootstrap.Modal.getOrCreateInstance(modalEl).hide();
                }
                if (typeof window.refreshStationEdit === 'function') {
                    window.refreshStationEdit();
                }
                return;
            }

            button.disabled = false;
            var events = dispatchTriggerEvents(response);
            if (events && events.showToast) return;
            return response.text().then(function (text) {
                toast(text || 'Could not add this podcast.', 'danger');
            });
        }).catch(function () {
            button.disabled = false;
            toast('Network error adding podcast.', 'danger');
        });
    }

    document.addEventListener('click', function (event) {
        var opener = event.target.closest('#stationDiscoverBtn');
        if (opener) {
            event.preventDefault();
            openModal();
            return;
        }

        var modal = event.target.closest('#stationDiscoverModal');
        if (!modal) return;

        var addButton = event.target.closest('#station-discover-results [data-station-modal-open]');
        if (addButton) {
            event.preventDefault();
            addPodcast(addButton);
            return;
        }

        // Do not let a card click navigate away from the station editor while
        // the picker modal is open; only the plus button adds a podcast.
        if (event.target.closest('#station-discover-results .podcast-card')) {
            event.preventDefault();
        }
    });
})();
