(function () {
    function initCardNavigation() {
        if (window.__discoverCardsBound) return;
        window.__discoverCardsBound = true;

        document.addEventListener('click', function (event) {
            // The "+" opens the station selector modal instead of navigating.
            var opener = event.target.closest('[data-station-modal-open]');
            if (opener) {
                event.preventDefault();
                openStationModal(opener);
                return;
            }

            var card = event.target.closest('.podcast-card');
            if (!card) return;

            // Let real links (title/description) and other controls handle their own clicks.
            if (event.target.closest('a[href]') || event.target.closest('button')) return;

            var detailsUrl = card.dataset.detailsUrl;
            if (detailsUrl) window.location.href = detailsUrl;
        });

        document.addEventListener('keydown', function (event) {
            if (event.key !== 'Enter' && event.key !== ' ') return;
            var card = event.target;
            if (!card || !card.classList || !card.classList.contains('podcast-card')) return;
            if (event.target !== card) return;
            var detailsUrl = card.dataset.detailsUrl;
            if (!detailsUrl) return;
            event.preventDefault();
            window.location.href = detailsUrl;
        });
    }

    function openStationModal(opener) {
        var modalEl = document.getElementById('discover-station-modal');
        if (!modalEl || typeof bootstrap === 'undefined') return;

        var card = opener.closest('.podcast-card');
        var feedUrl = opener.dataset.feedUrl || (card && card.dataset.feedUrl) || '';
        var feedTitle = opener.dataset.feedTitle || (card && card.dataset.feedTitle) || '';

        var picker = modalEl.querySelector('[data-station-picker]');
        if (picker) {
            picker.dataset.feedUrl = feedUrl;
            picker.dataset.feedTitle = feedTitle;

            var feedLabel = modalEl.querySelector('[data-station-modal-feed]');
            if (feedLabel) feedLabel.textContent = feedTitle;

            var nameInput = picker.querySelector('[data-station-new-name]');
            if (nameInput) nameInput.value = feedTitle;

            var status = picker.querySelector('[data-station-status]');
            if (status) status.textContent = '';

            if (window.OhrbobStationPicker) {
                window.OhrbobStationPicker.refreshPicker(picker);
            }
        }

        bootstrap.Modal.getOrCreateInstance(modalEl).show();
    }

    initCardNavigation();
})();
