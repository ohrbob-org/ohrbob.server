// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.
document.body.addEventListener('showToast', function (evt) {
    const toastEl = document.getElementById('liveToast');
    const toastBody = document.getElementById('toast-body-text');
    if (toastEl && toastBody && evt.detail && evt.detail.message) {
        toastBody.textContent = evt.detail.message;
        
        // Status accent based on type (success / danger)
        toastEl.classList.remove('is-danger', 'is-success');
        if (evt.detail.type === 'success') {
            toastEl.classList.add('is-success');
        } else {
            toastEl.classList.add('is-danger');
        }
        
        if (typeof bootstrap !== 'undefined' && bootstrap.Toast) {
            const toast = new bootstrap.Toast(toastEl);
            toast.show();
        }
    }
});

window.showConfirmationModal = function (message, onConfirm) {
    const modalEl = document.getElementById('confirmationModal');
    const bodyEl = document.getElementById('confirmationModalBody');
    const confirmBtn = document.getElementById('confirmationModalConfirmBtn');
    
    if (modalEl && bodyEl && confirmBtn) {
        bodyEl.textContent = message;
        
        // Remove existing event listeners from confirm button to avoid duplicates
        const newConfirmBtn = confirmBtn.cloneNode(true);
        confirmBtn.parentNode.replaceChild(newConfirmBtn, confirmBtn);
        
        const modal = new bootstrap.Modal(modalEl);
        
        newConfirmBtn.addEventListener('click', function () {
            modal.hide();
            onConfirm();
        });
        
        modal.show();
    }
};

window.toggleNewStationInput = function (safeId) {
    const check = document.getElementById(`create-new-${safeId}`);
    const container = document.getElementById(`new-station-name-container-${safeId}`);
    if (check && container) {
        container.style.display = check.checked ? 'block' : 'none';
    }
    window.validateFormSelection(safeId);
};

window.validateFormSelection = function (safeId) {
    const createNewCheck = document.getElementById(`create-new-${safeId}`);
    const stationChecks = Array.from(document.querySelectorAll(`#add-feed-form-${safeId} input[name=stationIds]:checked`));
    const confirmBtn = document.getElementById(`confirm-btn-${safeId}`);
    
    if (confirmBtn) {
        const isCreateNewChecked = createNewCheck && createNewCheck.checked;
        const isAnyStationChecked = stationChecks.length > 0;
        confirmBtn.disabled = !(isCreateNewChecked || isAnyStationChecked);
    }
};

window.submitAddFeedJson = function (event, safeId) {
    event.preventDefault();
    const form = document.getElementById(`add-feed-form-${safeId}`);
    if (!form) return;

    if (form.dataset.confirmed !== 'true') {
        const checkedBoxes = Array.from(form.querySelectorAll('input[name=stationIds]:checked'));
        const alreadyHas = [];
        const feedUrl = form.querySelector('input[name=feedUrl]').value;
        for (const cb of checkedBoxes) {
            const feedsAttr = cb.getAttribute('data-feeds') || '';
            const feeds = feedsAttr.split(';');
            if (feeds.includes(feedUrl)) {
                alreadyHas.push(cb.nextElementSibling.textContent.trim());
            }
        }
        if (alreadyHas.length > 0) {
            const msg = alreadyHas.length === 1 
                ? `The station '${alreadyHas[0]}' already has this podcast. Are you sure you want to add it again?`
                : `The stations ${alreadyHas.map(s => `'${s}'`).join(', ')} already have this podcast. Are you sure you want to add it again?`;
            
            window.showConfirmationModal(msg, () => {
                form.dataset.confirmed = 'true';
                window.submitAddFeedJson(event, safeId);
            });
            return;
        }
    }

    // Gather inputs
    const feedUrl = form.querySelector('input[name=feedUrl]').value;
    const feedTitle = form.querySelector('input[name=feedTitle]').value;
    const createNewStation = form.querySelector(`input[name=createNewStation]`)?.checked || false;
    const newStationName = form.querySelector(`input[name=newStationName]`)?.value || '';
    const stationIds = Array.from(form.querySelectorAll('input[name=stationIds]:checked')).map(cb => cb.value);

    const payload = {
        feedUrl: feedUrl,
        feedTitle: feedTitle,
        stationIds: stationIds,
        createNewStation: createNewStation,
        newStationName: newStationName
    };

    const confirmBtn = document.getElementById(`confirm-btn-${safeId}`);
    if (confirmBtn) confirmBtn.disabled = true;

    fetch('/Discover/AddFeed', {
        method: 'POST',
        headers: {
            'Content-Type': 'application/json'
        },
        body: JSON.stringify(payload)
    })
    .then(async response => {
        if (response.ok) {
            // Process standard HX-Trigger header for toasts
            const hxTrigger = response.headers.get('HX-Trigger');
            if (hxTrigger) {
                try {
                    const events = JSON.parse(hxTrigger);
                    for (const [evtName, detail] of Object.entries(events)) {
                        document.body.dispatchEvent(new CustomEvent(evtName, { detail: detail }));
                    }
                } catch (e) {
                    console.error('Error parsing HX-Trigger header:', e);
                }
            }

            // Close modal
            const modalEl = document.getElementById(`add-to-station-modal-${safeId}`);
            if (modalEl) {
                const modal = bootstrap.Modal.getInstance(modalEl);
                if (modal) {
                    modal.hide();
                }
            }
        } else {
            const text = await response.text();
            document.body.dispatchEvent(new CustomEvent('showToast', {
                detail: { message: text || 'Failed to add podcast.', type: 'danger' }
            }));
            if (confirmBtn) confirmBtn.disabled = false;
        }
    })
    .catch(err => {
        console.error('Error adding feed:', err);
        document.body.dispatchEvent(new CustomEvent('showToast', {
            detail: { message: 'Network error adding podcast.', type: 'danger' }
        }));
        if (confirmBtn) confirmBtn.disabled = false;
    });
};

window.initRenameStation = function (stationId, initialIsAging, initialEndlessSpin) {
    const renameBtn = document.getElementById('renameStationBtn');
    const modalEl = document.getElementById('renameStationModal');
    const saveBtn = document.getElementById('saveStationNameBtn');
    const nameInput = document.getElementById('newStationNameInput');
    const errorMsg = document.getElementById('renameErrorMsg');
    const nameDisplay = document.getElementById('stationNameDisplay');
    const isAgingInput = document.getElementById('isAgingInput');
    const endlessSpinInput = document.getElementById('endlessSpinInput');
    const isPublicInput = document.getElementById('isPublicInput');
    const hostPaceInput = document.getElementById('hostPaceInput');
    const hostProfileSelect = document.getElementById('hostProfileSelect');
    const hostProfileContainer = document.getElementById('hostProfileContainer');

    if (!renameBtn || !modalEl || !saveBtn || !nameInput || !errorMsg || !nameDisplay || !isAgingInput || !endlessSpinInput || !isPublicInput
        || !hostPaceInput || !hostProfileSelect || !hostProfileContainer) return;

    const syncHostProfileVisibility = function () {
        hostProfileContainer.classList.toggle('d-none', !hostPaceInput.checked);
    };
    hostPaceInput.addEventListener('change', syncHostProfileVisibility);

    let modal = null;
    let currentIsAging = initialIsAging;
    let currentEndlessSpin = initialEndlessSpin;

    renameBtn.addEventListener('click', function () {
        nameInput.value = nameDisplay.textContent.trim();
        isAgingInput.checked = currentIsAging;
        endlessSpinInput.checked = currentEndlessSpin;
        nameInput.classList.remove('is-invalid');
        errorMsg.classList.add('d-none');
        if (!modal) {
            modal = new bootstrap.Modal(modalEl);
        }
        modal.show();
    });

    nameInput.addEventListener('keydown', function (e) {
        if (e.key === 'Enter') {
            e.preventDefault();
            saveBtn.click();
        }
    });

    saveBtn.addEventListener('click', function () {
        const newName = nameInput.value.trim();
        if (!newName) {
            nameInput.classList.add('is-invalid');
            errorMsg.classList.remove('d-none');
            return;
        }

        nameInput.classList.remove('is-invalid');
        errorMsg.classList.add('d-none');
        saveBtn.disabled = true;

        const tokenInput = document.querySelector('input[name="__RequestVerificationToken"]');
        const token = tokenInput ? tokenInput.value : '';

        const formData = new FormData();
        formData.append('name', newName);
        formData.append('isAging', isAgingInput.checked);
        formData.append('isPublic', isPublicInput.checked);
        formData.append('endlessSpin', endlessSpinInput.checked);
        formData.append('hostPaceEnabled', hostPaceInput.checked);
        formData.append('hostProfileId', hostProfileSelect.value);

        fetch(`/Stations/UpdateSettings/${stationId}`, {
            method: 'POST',
            headers: {
                'RequestVerificationToken': token
            },
            body: formData
        })
        .then(async response => {
            saveBtn.disabled = false;
            if (response.ok) {
                const data = await response.json();
                nameDisplay.textContent = data.name;
                currentIsAging = data.isAging;
                currentEndlessSpin = data.endlessSpin;
                hostPaceInput.checked = data.hostPaceEnabled;
                hostProfileSelect.value = data.hostProfileId || hostProfileSelect.value;
                syncHostProfileVisibility();
                if (typeof window.setStationPublicState === 'function') {
                    window.setStationPublicState(data.isPublic);
                }
                document.title = `Edit Station - ${data.name} | ohrbob`;
                if (modal) modal.hide();

                document.body.dispatchEvent(new CustomEvent('showToast', {
                    detail: { message: 'Station settings updated successfully.', type: 'success' }
                }));

                // Auto-refresh the playlist view dynamically using reloadPlaylist defined in Edit.cshtml
                if (typeof reloadPlaylist === 'function') {
                    reloadPlaylist();
                } else {
                    // Try reload playlist from page contextual closures
                    const container = document.getElementById('resolved');
                    if (container) {
                        // Find any defined function or simply fetch and update resolved container manually
                        fetch(window.location.href, { cache: 'no-store' })
                        .then(res => res.text())
                        .then(html => {
                            const parser = new DOMParser();
                            const doc = parser.parseFromString(html, 'text/html');
                            const newResolved = doc.getElementById('resolved');
                            if (newResolved) {
                                container.innerHTML = newResolved.innerHTML;
                            }
                        });
                    }
                }
            } else {
                const text = await response.text();
                document.body.dispatchEvent(new CustomEvent('showToast', {
                    detail: { message: text || 'Failed to update station settings.', type: 'danger' }
                }));
            }
        })
        .catch(err => {
            saveBtn.disabled = false;
            console.error('Error updating station settings:', err);
            document.body.dispatchEvent(new CustomEvent('showToast', {
                detail: { message: 'Network error updating station settings.', type: 'danger' }
            }));
        });
    });

    const deleteBtn = document.getElementById('deleteStationBtn');
    const deleteForm = document.getElementById('delete-station-form-edit');
    if (deleteBtn && deleteForm) {
        deleteBtn.addEventListener('click', function () {
            if (modal) modal.hide();
            // Wait until the settings modal is fully closed before showing the confirmation on top
            modalEl.addEventListener('hidden.bs.modal', function () {
                window.showConfirmationModal('Delete this station?', function () {
                    if (typeof window.checkDeletePlayingStation === 'function') {
                        window.checkDeletePlayingStation(stationId);
                    }
                    deleteForm.requestSubmit();
                });
            }, { once: true });
        });
    }
};

window.initShareBar = function (stationId) {
    const urlInput = document.getElementById('shareStationUrl');
    const visibilitySelect = document.getElementById('shareVisibilitySelect');
    const copyBtn = document.getElementById('copyShareLinkBtn');

    if (!urlInput || !visibilitySelect || !copyBtn) return;

    let previousVisibility = visibilitySelect.value;

    const applyState = function (value) {
        const isPublic = Boolean(value);
        visibilitySelect.value = isPublic ? 'public' : 'private';
        const switchInput = document.getElementById('isPublicInput');
        if (switchInput) switchInput.checked = isPublic;
        previousVisibility = visibilitySelect.value;
    };

    window.setStationPublicState = applyState;

    visibilitySelect.addEventListener('change', function () {
        const wanted = visibilitySelect.value;
        const name = document.getElementById('stationNameDisplay')?.textContent.trim() || '';
        const isAging = document.getElementById('isAgingInput')?.checked || false;
        const tokenInput = document.querySelector('input[name="__RequestVerificationToken"]');
        const token = tokenInput ? tokenInput.value : '';

        const formData = new FormData();
        formData.append('name', name);
        formData.append('isAging', isAging);
        formData.append('isPublic', wanted === 'public');
        visibilitySelect.disabled = true;

        fetch(`/Stations/UpdateSettings/${stationId}`, {
            method: 'POST',
            headers: { 'RequestVerificationToken': token },
            body: formData
        })
        .then(async response => {
            visibilitySelect.disabled = false;
            if (!response.ok) throw new Error(await response.text());
            const data = await response.json();
            applyState(data.isPublic);
            document.body.dispatchEvent(new CustomEvent('showToast', {
                detail: {
                    message: data.isPublic ? 'Station is now public.' : 'Station is now private.',
                    type: 'success'
                }
            }));
        })
        .catch(() => {
            visibilitySelect.disabled = false;
            visibilitySelect.value = previousVisibility;
            document.body.dispatchEvent(new CustomEvent('showToast', {
                detail: { message: 'Could not update station visibility.', type: 'danger' }
            }));
        });
    });

    copyBtn.addEventListener('click', async function () {
        urlInput.select();
        try {
            await navigator.clipboard.writeText(urlInput.value);
        } catch {
            document.execCommand('copy');
        }
        document.body.dispatchEvent(new CustomEvent('showToast', {
            detail: { message: 'Share link copied.', type: 'success' }
        }));
    });
};

window.initFeedMenus = function () {
    // Use Popper's fixed strategy so the menu escapes the card's / container's
    // overflow clipping (the feed card and #rotationContainer both clip).
    if (typeof bootstrap === 'undefined' || !bootstrap.Dropdown) return;
    document.querySelectorAll('#rotationContainer .feed-actions-menu').forEach(function (el) {
        bootstrap.Dropdown.getOrCreateInstance(el, {
            popperConfig: {
                strategy: 'fixed',
                // Always open downwards: flipping up puts the menu under the sticky
                // editor header, where it cannot be clicked.
                modifiers: [{ name: 'flip', enabled: false }]
            }
        });
    });
};

window.initMoveFeed = function (sourceStationId) {
    window.initFeedMenus();
    const container = document.getElementById('rotationContainer');
    const modalEl = document.getElementById('moveFeedModal');
    const urlInput = document.getElementById('moveFeedUrl');
    const titleEl = document.getElementById('moveFeedTitle');
    const newNameContainer = document.getElementById('moveNewStationNameContainer');
    const newNameInput = document.getElementById('moveNewStationName');
    const confirmBtn = document.getElementById('confirmMoveFeedBtn');
    if (!container || !modalEl || !confirmBtn) return;

    let itemToMove = null;

    container.addEventListener('click', function (e) {
        const moveBtn = e.target.closest('.move-feed');
        if (!moveBtn) return;
        itemToMove = moveBtn.closest('.rotation-item');
        if (!itemToMove) return;

        urlInput.value = itemToMove.getAttribute('data-url') || '';
        const titleStrong = itemToMove.querySelector('strong');
        titleEl.textContent = titleStrong ? titleStrong.textContent.trim() : '';

        modalEl.querySelectorAll('input[name="moveTarget"]').forEach(r => { r.checked = false; });
        if (newNameInput) newNameInput.value = '';
        if (newNameContainer) newNameContainer.style.display = 'none';
        confirmBtn.disabled = false;

        bootstrap.Modal.getOrCreateInstance(modalEl).show();
    });

    confirmBtn.addEventListener('click', function () {
        const selected = modalEl.querySelector('input[name="moveTarget"]:checked');
        if (!selected) {
            document.body.dispatchEvent(new CustomEvent('showToast', {
                detail: { message: 'Please choose a destination station.', type: 'danger' }
            }));
            return;
        }

        const createNew = selected.value === '__new__';
        const payload = {
            sourceStationId: sourceStationId,
            feedUrl: urlInput.value,
            feedTitle: titleEl.textContent,
            targetStationId: createNew ? null : selected.value,
            createNewStation: createNew,
            newStationName: createNew && newNameInput ? newNameInput.value : null
        };

        confirmBtn.disabled = true;

        fetch('/Stations/MoveFeed', {
            method: 'POST',
            headers: {
                'Content-Type': 'application/json',
                'RequestVerificationToken': document.querySelector('input[name="__RequestVerificationToken"]').value
            },
            body: JSON.stringify(payload)
        })
        .then(async response => {
            if (response.ok) {
                const hxTrigger = response.headers.get('HX-Trigger');
                if (hxTrigger) {
                    try {
                        const events = JSON.parse(hxTrigger);
                        for (const [evtName, detail] of Object.entries(events)) {
                            document.body.dispatchEvent(new CustomEvent(evtName, { detail: detail }));
                        }
                    } catch (e) {
                        console.error('Error parsing HX-Trigger header:', e);
                    }
                }

                if (itemToMove) itemToMove.remove();
                itemToMove = null;

                const modal = bootstrap.Modal.getInstance(modalEl);
                if (modal) modal.hide();

                if (typeof window.refreshStationEdit === 'function') {
                    window.refreshStationEdit();
                }
            } else {
                const text = await response.text();
                confirmBtn.disabled = false;
                document.body.dispatchEvent(new CustomEvent('showToast', {
                    detail: { message: text || 'Failed to move podcast.', type: 'danger' }
                }));
            }
        })
        .catch(err => {
            console.error('Error moving feed:', err);
            confirmBtn.disabled = false;
            document.body.dispatchEvent(new CustomEvent('showToast', {
                detail: { message: 'Network error moving podcast.', type: 'danger' }
            }));
        });
    });
};

// Highlight Discover / Listen in the main nav for the current section. The nav
// lives outside #main-content, so it must follow htmx swaps and history restores.
(function () {
    function syncActiveNav() {
        var path = window.location.pathname.toLowerCase();
        document.querySelectorAll('.app-nav-link').forEach(function (link) {
            var href = new URL(link.href, window.location.origin).pathname.toLowerCase();
            var active = href === '/' ? path === '/' : (path === href || path.indexOf(href + '/') === 0);
            link.classList.toggle('active', active);
            if (active) link.setAttribute('aria-current', 'page');
            else link.removeAttribute('aria-current');
        });
    }

    document.addEventListener('DOMContentLoaded', syncActiveNav);
    document.addEventListener('htmx:afterSettle', syncActiveNav);
    document.addEventListener('htmx:historyRestore', syncActiveNav);
    window.addEventListener('popstate', syncActiveNav);
})();

// Always-dark views carry the night tokens on <body> during a full render. A
// boosted navigation only swaps #main-content, so mirror the swapped view's
// data-body-class marker onto <body> (and drop it when the next view has none).
(function () {
    var NIGHT_CLASS = 'metro-night';

    function syncBodyTheme() {
        var marker = document.querySelector('#main-content [data-body-class]');
        var wanted = marker ? marker.getAttribute('data-body-class').trim() : '';
        var hasNight = document.body.classList.contains(NIGHT_CLASS);
        var wantsNight = wanted === NIGHT_CLASS;

        if (wantsNight === hasNight) return;
        if (wantsNight) document.body.classList.add(NIGHT_CLASS);
        else document.body.classList.remove(NIGHT_CLASS);
    }

    document.addEventListener('htmx:afterSettle', syncBodyTheme);
    document.addEventListener('htmx:historyRestore', syncBodyTheme);
})();

// Thin bar at the top of the screen while htmx requests are in flight.
// shortcut: only htmx requests (boosted nav, hx-get/post). The hand-written
// fetch calls in this file do not drive it; upgrade if those need feedback too.
(function () {
    var bar = document.getElementById('htmx-progress');
    if (!bar) return;
    var pending = 0;
    var fadeTimer, resetTimer;

    function start() {
        pending++;
        clearTimeout(fadeTimer);
        clearTimeout(resetTimer);
        bar.classList.remove('is-done');
        bar.classList.add('is-loading');
    }

    function finish() {
        pending = Math.max(0, pending - 1);
        if (pending > 0) return;
        // A short beat so instant (cached) responses still show a visible blip.
        fadeTimer = setTimeout(function () {
            bar.classList.remove('is-loading');
            bar.classList.add('is-done');
            resetTimer = setTimeout(function () { bar.classList.remove('is-done'); }, 350);
        }, 100);
    }

    document.body.addEventListener('htmx:beforeRequest', start);
    ['htmx:afterRequest', 'htmx:sendError', 'htmx:timeout'].forEach(function (name) {
        document.body.addEventListener(name, finish);
    });
})();

// htmx scrolls the boosted target (#main-content) into view after each swap, which
// jumps the page down past the sticky header on every nav click. Keep the position.
if (window.htmx && window.htmx.config) {
    window.htmx.config.scrollIntoViewOnBoost = false;
}

// A boosted navigation to a different page starts at the top, so switching
// Discover <-> Listen never lands mid-page. Back/forward keep the browser's
// restored scroll position (htmx:historyRestore / popstate do not reset it).
(function () {
    var path = window.location.pathname;

    function resetScrollOnNavigation() {
        if (window.location.pathname === path) return;
        path = window.location.pathname;
        window.scrollTo(0, 0);
    }

    document.addEventListener('htmx:pushedIntoHistory', resetScrollOnNavigation);
    document.addEventListener('htmx:historyRestore', function () { path = window.location.pathname; });
    window.addEventListener('popstate', function () { path = window.location.pathname; });
})();

// Listen station cards: the artwork starts playback, the body opens the editor.
document.addEventListener('click', function (e) {
    var play = e.target.closest('.card-station-play');
    if (play) {
        var card = play.closest('.card-station');
        var widget = document.getElementById('ohrbob-player');
        if (card && widget && typeof widget.playStation === 'function') {
            widget.playStation(card.getAttribute('data-station-id'));
        }
        return;
    }

    if (e.target.closest('a, button, form, input, select, textarea, label')) return;
    var body = e.target.closest('.card-station-body');
    var link = body && body.querySelector('.card-station-title a');
    if (link) link.click();
});

// Discover: hide the recommendation shelves as soon as the search box has text.
// Delegated from the layout (which survives boosted swaps) so this still works
// when the view's own script runs after the user has already typed.
(function () {
    function syncDiscoverLanes(target) {
        if (!target || target.id !== 'discover-search') return;
        var lanes = document.getElementById('recommendation-lanes');
        if (lanes) lanes.classList.toggle('d-none', target.value.trim().length > 0);
    }

    document.addEventListener('input', function (event) {
        syncDiscoverLanes(event.target);
    });
    document.addEventListener('search', function (event) {
        syncDiscoverLanes(event.target);
    }, true);
    document.addEventListener('htmx:afterSettle', function () {
        syncDiscoverLanes(document.getElementById('discover-search'));
    });
})();

// Listen grid: while a station is still compiling, keep refreshing the grid until every
// feed has been parsed. This is a plain fetch + outerHTML swap (not an htmx swap) so it
// never re-initialises the audio player and never touches the htmx history.
(function () {
    var timer = null;
    var inFlight = false;

    function currentGrid() {
        return document.getElementById('station-grid');
    }

    function stop() {
        if (timer) {
            clearInterval(timer);
            timer = null;
        }
    }

    function refresh(url) {
        if (inFlight || document.hidden) return;
        inFlight = true;

        fetch(url, {
            headers: { 'HX-Request': 'true' },
            credentials: 'same-origin'
        }).then(function (response) {
            if (response.redirected || response.status === 401) {
                // Session gone: drop the poll attribute so start() stops the interval.
                var grid = currentGrid();
                if (grid) grid.removeAttribute('data-station-grid-poll-url');
                return null;
            }
            return response.ok ? response.text() : null;
        }).then(function (html) {
            if (!html) return;
            var grid = currentGrid();
            if (!grid) return;
            grid.outerHTML = html;
            var replacement = currentGrid();
            if (replacement && window.htmx) window.htmx.process(replacement);
        }).catch(function () {
            // Transient network error: try again on the next tick.
        }).finally(function () {
            inFlight = false;
            start();
        });
    }

    function start() {
        stop();
        var grid = currentGrid();
        var url = grid && grid.getAttribute('data-station-grid-poll-url');
        if (!url) return;
        var ms = parseInt(grid.getAttribute('data-station-grid-poll-ms'), 10) || 4000;
        timer = setInterval(function () { refresh(url); }, ms);
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', start);
    } else {
        start();
    }

    // A boosted navigation renders a fresh grid; pick up its poll state.
    document.body.addEventListener('htmx:afterSettle', start);
})();
