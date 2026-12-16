/* Profile editor dirty state: shows an asterisk next to the title and guards
   navigation with a save/discard modal instead of a manual save button. */
(function () {
    'use strict';

    if (typeof window.__ohrbobProfileEditCleanup === 'function') {
        window.__ohrbobProfileEditCleanup();
        window.__ohrbobProfileEditCleanup = null;
    }

    var form = document.querySelector('form.profile-panorama');
    if (!form) return;

    var modalEl = document.getElementById('profileUnsavedModal');
    var star = document.getElementById('profileDirtyStar');
    var returnUrlInput = document.getElementById('profileReturnUrl');
    var saveBtn = document.getElementById('profileSaveChangesBtn');
    var discardBtn = document.getElementById('profileDiscardChangesBtn');

    var dirty = false;
    var allowLeave = false;
    var pendingUrl = null;
    var currentUrl = window.location.href;
    var currentState = window.history.state;

    function snapshot() {
        var name = form.querySelector('[name="Name"]');
        var portrait = form.querySelector('[name="Portrait"]');
        var hue = form.querySelector('[name="HueOffset"]');
        var stations = Array.prototype.slice
            .call(form.querySelectorAll('input[name="selectedStations"]:checked'))
            .map(function (checkbox) { return checkbox.value; })
            .sort();

        return JSON.stringify({
            name: name ? name.value : '',
            portrait: portrait ? portrait.value : '',
            hue: hue ? hue.value : '',
            stations: stations
        });
    }

    var initialSnapshot = snapshot();

    function updateMarker() {
        if (!star) return;
        star.textContent = dirty ? '*' : '';
        star.hidden = !dirty;
    }

    function setDirty(next) {
        dirty = next;
        updateMarker();
    }

    function refreshDirty() {
        if (allowLeave) return;
        setDirty(snapshot() !== initialSnapshot);
    }

    function modalInstance() {
        if (!modalEl || typeof bootstrap === 'undefined') return null;
        return bootstrap.Modal.getOrCreateInstance(modalEl);
    }

    function showModal(url) {
        pendingUrl = url || null;
        var modal = modalInstance();
        if (modal) modal.show();
    }

    function hideModal() {
        var modal = modalInstance();
        if (modal) modal.hide();
    }

    function onFormChange() {
        refreshDirty();
    }

    function onClickCapture(event) {
        if (allowLeave || !form.isConnected || !dirty) return;
        if (event.defaultPrevented) return;
        if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;

        var link = event.target.closest ? event.target.closest('a[href]') : null;
        if (!link || link.hasAttribute('download')) return;

        var target = link.getAttribute('target');
        if (target && target.toLowerCase() !== '_self') return;

        var rawHref = link.getAttribute('href') || '';
        if (!rawHref || rawHref.charAt(0) === '#' || /^(javascript|mailto|tel):/i.test(rawHref)) return;

        var url;
        try {
            url = new URL(link.href, window.location.href);
        } catch (error) {
            return;
        }
        if (url.origin !== window.location.origin) return;

        var here = new URL(window.location.href);
        if (url.pathname === here.pathname && url.search === here.search) return;

        event.preventDefault();
        event.stopPropagation();
        event.stopImmediatePropagation();
        showModal(url.href);
    }

    var popstatePrevious = null;
    var popstateWrapper = null;

    function installPopStateGuard() {
        if (window.onpopstate === popstateWrapper) return;
        popstatePrevious = window.onpopstate;
        popstateWrapper = function (event) {
            if (!allowLeave && form.isConnected && dirty) {
                var poppedUrl = window.location.href;
                window.history.pushState(currentState, '', currentUrl);
                showModal(poppedUrl);
                return;
            }
            if (typeof popstatePrevious === 'function') {
                return popstatePrevious.call(window, event);
            }
        };
        window.onpopstate = popstateWrapper;
    }

    function onBeforeUnload(event) {
        if (allowLeave || !dirty) return;
        event.preventDefault();
        event.returnValue = '';
    }

    function leaveTo(url) {
        allowLeave = true;
        setDirty(false);
        window.location.href = url;
    }

    function onDiscard() {
        var url = pendingUrl;
        pendingUrl = null;
        hideModal();
        if (url) leaveTo(url);
    }

    function onSave() {
        if (!form.checkValidity()) {
            hideModal();
            form.reportValidity();
            return;
        }

        var url = pendingUrl;
        pendingUrl = null;
        hideModal();

        if (returnUrlInput) {
            if (url) {
                var parsed = new URL(url, window.location.origin);
                returnUrlInput.value = parsed.origin === window.location.origin
                    ? parsed.pathname + parsed.search + parsed.hash
                    : '';
            } else {
                returnUrlInput.value = '';
            }
        }

        allowLeave = true;
        setDirty(false);
        form.requestSubmit();
    }

    function onModalHidden() {
        pendingUrl = null;
    }

    form.addEventListener('input', onFormChange);
    form.addEventListener('change', onFormChange);
    document.addEventListener('click', onClickCapture, true);
    window.addEventListener('beforeunload', onBeforeUnload);
    if (saveBtn) saveBtn.addEventListener('click', onSave);
    if (discardBtn) discardBtn.addEventListener('click', onDiscard);
    if (modalEl) modalEl.addEventListener('hidden.bs.modal', onModalHidden);

    // htmx installs its popstate handler on DOMContentLoaded, so wrap it both now
    // (boosted navigation) and after DOMContentLoaded (full page load).
    installPopStateGuard();
    document.addEventListener('DOMContentLoaded', installPopStateGuard);
    window.addEventListener('load', installPopStateGuard);

    window.__ohrbobProfileEditCleanup = function () {
        form.removeEventListener('input', onFormChange);
        form.removeEventListener('change', onFormChange);
        document.removeEventListener('click', onClickCapture, true);
        document.removeEventListener('DOMContentLoaded', installPopStateGuard);
        window.removeEventListener('load', installPopStateGuard);
        window.removeEventListener('beforeunload', onBeforeUnload);
        if (saveBtn) saveBtn.removeEventListener('click', onSave);
        if (discardBtn) discardBtn.removeEventListener('click', onDiscard);
        if (modalEl) modalEl.removeEventListener('hidden.bs.modal', onModalHidden);
        if (popstateWrapper && window.onpopstate === popstateWrapper) {
            window.onpopstate = popstatePrevious;
        }
    };
})();
