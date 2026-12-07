/* Shared drag behaviour for the Metro pivot rows.
   Both the tab title row and the panel viewport are drag surfaces: panels
   follow the finger, the title row interpolates between the two tab positions,
   and releasing snaps to the nearest valid tab with the normal CSS transition.

   Mouse/pen use Pointer Events; touch uses Touch Events as well, because some
   mobile browsers cancel pointer streams once they decide a gesture is a page
   scroll. Having both paths makes the pivots behave identically everywhere. */
(function () {
    'use strict';

    let suppressClick = false;
    let suppressTimer = null;

    // Controls that must keep their own pointer gestures: form fields and the
    // marker editor's waveform/marker sliders. Everything else in the panes can
    // start a panorama drag.
    const interactiveSelector =
        'input, textarea, select, [role="slider"], .fm-marker, .fm-waveform';

    function isInteractive(target) {
        return !!(target && target.closest && target.closest(interactiveSelector));
    }

    // Registered at load, before the page-specific capture handlers, so a drag
    // that ends on a tab/link never also activates it.
    document.addEventListener('click', function (event) {
        if (!suppressClick) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        suppressClick = false;
        clearTimeout(suppressTimer);
    }, true);

    function markDragSuppressClick() {
        suppressClick = true;
        clearTimeout(suppressTimer);
        suppressTimer = setTimeout(function () { suppressClick = false; }, 450);
    }

    function matrixX(element) {
        if (!element) return 0;
        const transform = getComputedStyle(element).transform;
        if (!transform || transform === 'none') return 0;
        try {
            return new DOMMatrixReadOnly(transform).m41;
        } catch (error) {
            const match = /matrix\(([^)]+)\)/.exec(transform);
            return match ? parseFloat(match[1].split(',')[4]) || 0 : 0;
        }
    }

    function clamp(value, min, max) {
        return Math.max(min, Math.min(max, value));
    }

    function clearPressFeedback() {
        document.querySelectorAll('.is-pressing').forEach(function (element) {
            element.classList.remove('is-pressing');
        });
    }

    function attach(config) {
        const nav = config.nav;
        const pages = config.pages;
        const viewport = config.viewport;
        if (!nav || !pages || !viewport) return;

        // Re-attaching (htmx swaps, resize-driven account layout) refreshes the
        // callbacks but keeps the listeners single.
        if (nav.__pivotDrag) {
            nav.__pivotDrag.config = config;
            return;
        }

        const state = { config: config };
        nav.__pivotDrag = state;

        let drag = null;

        function currentConfig() {
            return state.config;
        }

        function begin(x, y, id) {
            const settings = currentConfig();
            if (!settings || (settings.enabled && !settings.enabled())) return false;
            if (drag) return false;

            drag = {
                id: id,
                startX: x,
                startY: y,
                lastX: x,
                active: settings.getActive(),
                t0: matrixX(pages),
                dragging: false
            };
            return true;
        }

        function moveTo(x, y, event) {
            if (!drag) return;
            const settings = currentConfig();
            if (!settings) return;

            const dx = x - drag.startX;
            const dy = y - drag.startY;

            if (!drag.dragging) {
                const adx = Math.abs(dx);
                const ady = Math.abs(dy);

                // Wait for a deliberate horizontal gesture. A small vertical
                // wisp at the start of a touch drag must not cancel it, while a
                // genuine vertical page scroll should still win.
                if (adx < 8 && ady < 8) return;
                if (ady > 20 && ady > adx * 1.2) {
                    stopListening();
                    drag = null;
                    return;
                }
                if (adx < 8 || adx < ady * 0.8) return;

                drag.dragging = true;
                clearPressFeedback();
                pages.style.transition = 'none';
                nav.style.transition = 'none';
                document.body.classList.add('is-pivot-dragging');
                const selection = window.getSelection ? window.getSelection() : null;
                if (selection) selection.removeAllRanges();
            }

            if (event && event.cancelable) event.preventDefault();
            drag.lastX = x;

            const count = settings.count;
            const maxOffset = Math.max(0, settings.offset(count - 1));
            const translate = clamp(drag.t0 + dx, -maxOffset, 0);
            pages.style.transform = 'translateX(' + translate + 'px)';

            let navTranslate = settings.navShift(drag.active);

            if (dx < 0 && drag.active < count - 1) {
                const step = settings.offset(drag.active + 1) - settings.offset(drag.active);
                const progress = step > 0
                    ? clamp((drag.t0 - translate) / step, 0, 1)
                    : 0;
                navTranslate = settings.navShift(drag.active) +
                    (settings.navShift(drag.active + 1) - settings.navShift(drag.active)) * progress;
            } else if (dx > 0 && drag.active > 0) {
                const step = settings.offset(drag.active) - settings.offset(drag.active - 1);
                const progress = step > 0
                    ? clamp((translate - drag.t0) / step, 0, 1)
                    : 0;
                navTranslate = settings.navShift(drag.active) +
                    (settings.navShift(drag.active - 1) - settings.navShift(drag.active)) * progress;
            }

            nav.style.transform = 'translateX(' + navTranslate + 'px)';
        }

        function finish(x) {
            if (!drag) return;
            const settings = currentConfig();
            const finished = drag;
            stopListening();

            if (!finished.dragging) {
                drag = null;
                return;
            }

            pages.style.transition = '';
            nav.style.transition = '';
            void pages.offsetWidth;
            document.body.classList.remove('is-pivot-dragging');
            clearPressFeedback();
            markDragSuppressClick();

            const dx = x - finished.startX;
            let target = finished.active;
            if (settings) {
                const threshold = Math.max(44, viewport.clientWidth * 0.18);
                if (dx < -threshold && finished.active < settings.count - 1) {
                    target = finished.active + 1;
                } else if (dx > threshold && finished.active > 0) {
                    target = finished.active - 1;
                }
            }

            drag = null;
            if (settings) settings.activate(target, true);
        }

        function cancelDrag() {
            if (!drag) return;
            const settings = currentConfig();
            const wasDragging = drag.dragging;
            const active = drag.active;
            stopListening();
            drag = null;
            document.body.classList.remove('is-pivot-dragging');
            clearPressFeedback();

            if (wasDragging) {
                pages.style.transition = '';
                nav.style.transition = '';
                void pages.offsetWidth;
                markDragSuppressClick();
                if (settings) settings.activate(active, false);
            }
        }

        function stopListening() {
            window.removeEventListener('pointermove', pointerMove);
            window.removeEventListener('pointerup', pointerUp);
            window.removeEventListener('pointercancel', pointerCancel);
            window.removeEventListener('touchmove', touchMove);
            window.removeEventListener('touchend', touchEnd);
            window.removeEventListener('touchcancel', touchCancel);
        }

        /* Pointer path: mouse and pen. Touch is handled below. */
        function pointerDown(event) {
            // On touch devices the touch path below handles the gesture; on a
            // pointer-only device (some Windows touch setups) fall back to it.
            if (event.pointerType === 'touch' && 'ontouchstart' in window) return;
            if (event.pointerType === 'mouse' && event.button !== 0) return;
            if (isInteractive(event.target)) return;
            if (!begin(event.clientX, event.clientY, event.pointerId)) return;

            window.addEventListener('pointermove', pointerMove, { passive: false });
            window.addEventListener('pointerup', pointerUp, { passive: false });
            window.addEventListener('pointercancel', pointerCancel, { passive: false });
        }

        function pointerMove(event) {
            if (!drag || event.pointerId !== drag.id) return;
            moveTo(event.clientX, event.clientY, event);
        }

        function pointerUp(event) {
            if (!drag || event.pointerId !== drag.id) return;
            finish(event.clientX);
        }

        function pointerCancel() {
            cancelDrag();
        }

        /* Touch path. */
        function findTouch(list) {
            if (!drag) return null;
            for (let i = 0; i < list.length; i++) {
                if (list[i].identifier === drag.id) return list[i];
            }
            return null;
        }

        function touchDown(event) {
            if (event.touches.length !== 1) return;
            if (isInteractive(event.target)) return;
            const touch = event.changedTouches[0] || event.touches[0];
            if (!touch || !begin(touch.clientX, touch.clientY, touch.identifier)) return;

            window.addEventListener('touchmove', touchMove, { passive: false });
            window.addEventListener('touchend', touchEnd);
            window.addEventListener('touchcancel', touchCancel);
        }

        function touchMove(event) {
            if (!drag) return;
            const touch = findTouch(event.changedTouches);
            if (!touch) return;
            moveTo(touch.clientX, touch.clientY, event);
            // Once the pivot is following the finger, keep the page still.
            // This also covers the very first move that starts the drag.
            if (drag && drag.dragging && event.cancelable) event.preventDefault();
        }

        function touchEnd(event) {
            if (!drag) return;
            const touch = findTouch(event.changedTouches);
            const x = touch ? touch.clientX : drag.lastX;
            finish(x);
        }

        function touchCancel() {
            cancelDrag();
        }

        nav.addEventListener('pointerdown', pointerDown, { passive: true });
        viewport.addEventListener('pointerdown', pointerDown, { passive: true });
        nav.addEventListener('touchstart', touchDown, { passive: true });
        viewport.addEventListener('touchstart', touchDown, { passive: true });
    }

    window.OhrbobPivotDrag = { attach: attach };
})();
