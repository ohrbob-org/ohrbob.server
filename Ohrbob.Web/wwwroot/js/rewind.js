(function () {
    'use strict';

    function initRewind() {
        var root = document.querySelector('[data-rewind]');
        if (!root || root._rewindReady === true) return;

        var slides = Array.prototype.slice.call(root.querySelectorAll('[data-rewind-slide]'));
        if (slides.length === 0) return;

        var dotsHost = root.querySelector('[data-rewind-dots]');
        var progress = root.querySelector('[data-rewind-progress]');
        var announcer = root.querySelector('[data-rewind-announcer]');
        var prevButtons = Array.prototype.slice.call(root.querySelectorAll('[data-rewind-prev]'));
        var nextButtons = Array.prototype.slice.call(root.querySelectorAll('[data-rewind-next]'));
        var stage = root.querySelector('[data-rewind-stage]');
        var dots = [];
        var index = 0;
        var shiftTimer = null;

        slides.forEach(function (slide, i) {
            slide.setAttribute('data-rewind-index', String(i));
            if (dotsHost) {
                var dot = document.createElement('button');
                dot.type = 'button';
                dot.className = 'rewind-dot';
                dot.setAttribute('aria-label', 'Go to slide ' + (i + 1) + ' of ' + slides.length);
                dot.addEventListener('click', function () { go(i); });
                dotsHost.appendChild(dot);
                dots.push(dot);
            }
        });

        function syncState() {
            slides.forEach(function (slide, i) {
                slide.classList.toggle('is-active', i === index);
                slide.classList.toggle('is-before', i < index);
                slide.setAttribute('aria-hidden', i === index ? 'false' : 'true');
                slide.inert = i !== index;
            });

            dots.forEach(function (dot, i) {
                dot.classList.toggle('is-active', i === index);
                dot.setAttribute('aria-current', i === index ? 'true' : 'false');
            });

            prevButtons.forEach(function (button) { button.disabled = index === 0; });
            nextButtons.forEach(function (button) { button.disabled = index === slides.length - 1; });

            if (progress) {
                progress.style.width = (((index + 1) / slides.length) * 100) + '%';
            }

            if (announcer) {
                var title = slides[index].getAttribute('data-title') || 'slide';
                announcer.textContent = 'Slide ' + (index + 1) + ' of ' + slides.length + ': ' + title;
            }
        }

        function pulse() {
            root.classList.add('is-shifting');
            if (shiftTimer) clearTimeout(shiftTimer);
            shiftTimer = setTimeout(function () {
                root.classList.remove('is-shifting');
                shiftTimer = null;
            }, 700);
        }

        function go(next) {
            var clamped = Math.max(0, Math.min(slides.length - 1, next));
            if (clamped === index) return;
            index = clamped;
            pulse();
            syncState();
        }

        function onKeyDown(event) {
            if (!document.body.contains(root)) {
                document.removeEventListener('keydown', onKeyDown);
                return;
            }
            if (event.altKey || event.ctrlKey || event.metaKey) return;
            if (event.key === 'ArrowRight' || event.key === 'PageDown') {
                if (index < slides.length - 1) {
                    event.preventDefault();
                    go(index + 1);
                }
            } else if (event.key === 'ArrowLeft' || event.key === 'PageUp') {
                if (index > 0) {
                    event.preventDefault();
                    go(index - 1);
                }
            } else if (event.key === 'Home') {
                event.preventDefault();
                go(0);
            } else if (event.key === 'End') {
                event.preventDefault();
                go(slides.length - 1);
            }
        }

        prevButtons.forEach(function (button) {
            button.addEventListener('click', function () { go(index - 1); });
        });
        nextButtons.forEach(function (button) {
            button.addEventListener('click', function () { go(index + 1); });
        });

        document.addEventListener('keydown', onKeyDown);

        var pointerStart = null;
        function onPointerDown(event) {
            if (event.target.closest('a, button')) return;
            pointerStart = { x: event.clientX, y: event.clientY, id: event.pointerId };
        }
        function onPointerUp(event) {
            if (!pointerStart || pointerStart.id !== event.pointerId) return;
            var dx = event.clientX - pointerStart.x;
            var dy = event.clientY - pointerStart.y;
            pointerStart = null;
            if (Math.abs(dx) < 44 || Math.abs(dx) <= Math.abs(dy)) return;
            if (dx < 0) go(index + 1);
            else go(index - 1);
        }

        if (stage) {
            stage.addEventListener('pointerdown', onPointerDown);
            stage.addEventListener('pointerup', onPointerUp);
            stage.addEventListener('pointercancel', function () { pointerStart = null; });
        }

        root._rewindReady = true;
        root._rewindCleanup = function () {
            document.removeEventListener('keydown', onKeyDown);
            if (shiftTimer) clearTimeout(shiftTimer);
        };

        syncState();
    }

    function cleanupRewind() {
        var root = document.querySelector('[data-rewind]');
        if (root && typeof root._rewindCleanup === 'function') {
            root._rewindCleanup();
        }
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initRewind);
    } else {
        initRewind();
    }

    document.body.addEventListener('htmx:beforeSwap', cleanupRewind);
    document.body.addEventListener('htmx:afterSettle', initRewind);
    document.body.addEventListener('htmx:historyRestore', initRewind);
})();
