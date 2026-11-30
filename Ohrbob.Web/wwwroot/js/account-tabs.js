// Account page: card overview first, then details with a Back button; the
// connection QR modal and clipboard actions live here so the view has no
// inline behaviour.
(function () {
    function isMobileAccountLayout() {
        return window.innerWidth < 992;
    }

    function showDetails() {
        const nav = document.getElementById('accountTabsNav');
        const content = document.getElementById('accountTabsContent');
        if (!nav || !content) return;

        // On mobile the pivot stays above the panes instead of switching to a
        // list -> detail -> back flow.
        if (isMobileAccountLayout()) {
            nav.classList.remove('d-none');
            content.classList.remove('d-none');
            return;
        }

        nav.classList.add('d-none');
        content.classList.remove('d-none');
    }

    function showList() {
        if (isMobileAccountLayout()) return;

        const nav = document.getElementById('accountTabsNav');
        const content = document.getElementById('accountTabsContent');
        if (!nav || !content) return;
        nav.classList.remove('d-none');
        content.classList.add('d-none');
    }

    function accountPivotParts() {
        const nav = document.getElementById('accountTabsNav');
        const pages = document.getElementById('accountPivotPages');
        const content = document.getElementById('accountTabsContent');
        const viewport = content ? content.querySelector('.tab-content') : null;
        const tabs = nav ? Array.from(nav.querySelectorAll('.account-tab-link')) : [];
        const panes = pages ? Array.from(pages.querySelectorAll(':scope > .tab-pane')) : [];
        return { nav, pages, content, viewport, tabs, panes };
    }

    function syncAccountPivot(activeTab) {
        const { nav, pages, content, viewport, tabs, panes } = accountPivotParts();
        if (!nav || !pages || !content || !viewport) return;

        const index = Math.max(0, tabs.indexOf(activeTab || nav.querySelector('.account-tab-link.active')));

        panes.forEach((pane, i) => {
            const hidden = isMobileAccountLayout() && i !== index;
            pane.inert = hidden;
            pane.setAttribute('aria-hidden', hidden ? 'true' : 'false');
            pane.style.height = '';
            pane.style.overflow = '';
        });

        if (!isMobileAccountLayout()) {
            pages.style.transform = '';
            nav.style.transform = '';
            viewport.style.height = '';
            return;
        }

        content.classList.remove('d-none');
        nav.classList.remove('d-none');

        const activePane = panes[index];
        if (activePane) {
            const height = activePane.offsetHeight;
            panes.forEach((pane, i) => {
                if (i !== index) {
                    pane.style.height = height + 'px';
                    pane.style.overflow = 'hidden';
                }
            });
            viewport.style.height = height + 'px';
            pages.style.transform = 'translateX(-' + (activePane.offsetLeft - panes[0].offsetLeft) + 'px)';
        }

        const tab = tabs[index];
        if (tab) {
            nav.style.transform = 'translateX(-' + Math.max(0, tab.offsetLeft - nav.offsetLeft) + 'px)';
        }
    }

    function syncResponsiveAccountLayout() {
        const nav = document.getElementById('accountTabsNav');
        const content = document.getElementById('accountTabsContent');
        if (!nav || !content) return;

        if (isMobileAccountLayout()) {
            nav.classList.remove('d-none');
            content.classList.remove('d-none');
            syncAccountPivot(nav.querySelector('.account-tab-link.active') || nav.querySelector('.account-tab-link'));
        } else {
            nav.classList.remove('d-none');
            content.classList.add('d-none');
            syncAccountPivot(null);
        }

        attachAccountPivotDrag();
    }

    function bindAccountPivotTabs() {
        document.querySelectorAll('#accountTabsNav .account-tab-link').forEach(function (tab) {
            if (tab.dataset.accountPivotBound === '1') return;
            tab.dataset.accountPivotBound = '1';
            tab.addEventListener('shown.bs.tab', function () {
                syncAccountPivot(tab);
            });
        });
    }

    function attachAccountPivotDrag() {
        if (!window.OhrbobPivotDrag) return;

        const { nav, pages, viewport, tabs, panes } = accountPivotParts();
        if (!nav || !pages || !viewport || tabs.length === 0) return;

        window.OhrbobPivotDrag.attach({
            nav: nav,
            pages: pages,
            viewport: viewport,
            count: tabs.length,
            enabled: isMobileAccountLayout,
            getActive: function () {
                return Math.max(0, tabs.findIndex(function (tab) { return tab.classList.contains('active'); }));
            },
            offset: function (index) {
                return panes[index].offsetLeft - panes[0].offsetLeft;
            },
            navShift: function (index) {
                return -Math.max(0, tabs[index].offsetLeft - nav.offsetLeft);
            },
            activate: function (index) {
                const tab = tabs[index];
                if (!tab) return;
                if (window.bootstrap && bootstrap.Tab) {
                    bootstrap.Tab.getOrCreateInstance(tab).show();
                }
                syncAccountPivot(tab);
            }
        });
    }

    window.addEventListener('resize', syncResponsiveAccountLayout);

    // Account cards give a short press confirmation: the orange outline fades in
    // on press, and the tab opens after 200 ms. Capture phase so the delayed
    // activation replaces Bootstrap's immediate tab switch.
    document.addEventListener('pointerdown', function (event) {
        const tile = event.target.closest('#accountTabsNav .account-tab-link');
        if (tile) tile.classList.add('is-pressing');
    }, true);

    document.addEventListener('pointercancel', function (event) {
        const tile = event.target.closest('#accountTabsNav .account-tab-link');
        if (tile) tile.classList.remove('is-pressing');
    }, true);

    document.addEventListener('click', function (event) {
        const tile = event.target.closest('#accountTabsNav .account-tab-link');
        if (!tile || !window.bootstrap || !bootstrap.Tab) return;

        event.preventDefault();
        event.stopPropagation();
        tile.classList.add('is-pressing');

        setTimeout(function () {
            if (window.bootstrap && bootstrap.Tab) {
                bootstrap.Tab.getOrCreateInstance(tile).show();
            }
            showDetails();
            setTimeout(function () { tile.classList.remove('is-pressing'); }, 200);
        }, 200);
    }, true);

    // Delegated so it keeps working after HTMX boosted navigation swaps the page.
    document.addEventListener('click', function (event) {
        if (event.target.closest('.account-tab-link')) {
            showDetails();
            return;
        }
        if (event.target.closest('#accountTabsBack')) {
            showList();
            return;
        }

        const qrButton = event.target.closest('[data-qr-deep-link]');
        if (qrButton) {
            showConnectionQr(qrButton.getAttribute('data-qr-key-name'),
                qrButton.getAttribute('data-qr-deep-link'));
            return;
        }

        const confirmButton = event.target.closest('[data-confirm-form]');
        if (confirmButton) {
            const form = document.getElementById(confirmButton.getAttribute('data-confirm-form'));
            if (form) {
                window.showConfirmationModal(confirmButton.getAttribute('data-confirm-message'), function () {
                    form.requestSubmit();
                });
            }
        }
    });

    function showToast(message, type) {
        if (!message) return;
        document.body.dispatchEvent(new CustomEvent('showToast', {
            detail: { message: message, type: type || 'success' }
        }));
    }

    // Server-rendered notices become transient toasts instead of page banners.
    function showPendingToasts() {
        const pending = document.querySelectorAll('[data-toast-message]');
        pending.forEach(function (el, index) {
            const message = el.getAttribute('data-toast-message');
            const type = el.getAttribute('data-toast-type') || 'success';
            el.remove();
            if (!message) return;
            if (index === 0) showToast(message, type);
            else setTimeout(function () { showToast(message, type); }, index * 250);
        });
    }

    function showConnectionQr(keyName, deepLink) {
        document.getElementById('qrKeyName').textContent = keyName;
        document.getElementById('qrDeepLink').textContent = deepLink;

        let serverUrl = '';
        let token = '';
        try {
            const queryStr = deepLink.split('?')[1];
            if (queryStr) {
                const pairs = queryStr.split('&');
                for (const pair of pairs) {
                    const parts = pair.split('=');
                    if (parts[0] === 'server') serverUrl = decodeURIComponent(parts[1] || '');
                    if (parts[0] === 'token') token = decodeURIComponent(parts[1] || '');
                }
            }
        } catch (e) {
            console.error('Failed to parse deep link parameters:', e);
        }

        document.getElementById('qrServerUrl').value = serverUrl;
        document.getElementById('qrToken').value = token;

        const container = document.getElementById('qrcode-container');
        container.innerHTML = '';

        if (typeof QRCode !== 'undefined') {
            new QRCode(container, {
                text: deepLink,
                width: 200,
                height: 200,
                colorDark: '#000000',
                colorLight: '#ffffff',
                correctLevel: QRCode.CorrectLevel.M
            });
        }

        const modal = new bootstrap.Modal(document.getElementById('qrCodeModal'));
        modal.show();
    }
    window.showConnectionQr = showConnectionQr;

    // Clipboard buttons never navigate, so they are plain type=button controls.
    document.addEventListener('click', function (event) {
        const button = event.target.closest('[data-copy-target]');
        if (!button) return;
        const input = document.getElementById(button.getAttribute('data-copy-target'));
        if (!input) return;

        const message = button.getAttribute('data-copy-message') || 'Copied to clipboard.';
        const fallback = function () {
            input.select();
            if (document.execCommand) document.execCommand('copy');
            showToast(message, 'success');
        };

        if (navigator.clipboard && navigator.clipboard.writeText) {
            navigator.clipboard.writeText(input.value).then(function () {
                showToast(message, 'success');
            }).catch(fallback);
        } else {
            fallback();
        }
    });

    // A freshly created API key opens its QR modal on arrival (TempData values
    // are rendered onto the modal as data attributes by the view).
    function openInitialQr() {
        const modal = document.getElementById('qrCodeModal');
        if (!modal || typeof bootstrap === 'undefined') return;
        const name = modal.getAttribute('data-initial-key-name');
        const link = modal.getAttribute('data-initial-deep-link');
        if (!name || !link) return;

        // Consume the trigger before opening: init() also runs after every htmx
        // settle, so repeated calls must not queue the modal twice.
        modal.removeAttribute('data-initial-key-name');
        modal.removeAttribute('data-initial-deep-link');
        setTimeout(function () { showConnectionQr(name, link); }, 100);
    }

    function init() {
        bindAccountPivotTabs();
        syncResponsiveAccountLayout();
        attachAccountPivotDrag();
        showPendingToasts();
        openInitialQr();
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }

    // The create-key form (and boosted navigation) swaps #main-content, not the
    // app shell, so this document-level listener survives. Re-run the account
    // initialisation on the swapped fragment: that is what turns TempData into
    // a toast and opens the QR modal for a freshly created key without a full
    // page reload (and therefore without interrupting playback).
    document.body.addEventListener('htmx:afterSettle', function () {
        init();
    });
})();
