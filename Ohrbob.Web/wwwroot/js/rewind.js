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
        var SLIDE_MS = 5000;
        var auto = { paused: false, elapsed: 0, last: null, frame: null };

        // The accent must match the active profile's portrait (top-left pixel
        // plus the profile hue shift). If the stored colour is stale, recompute
        // it from the portrait and persist it back to the profile.
        function syncProfileAccent() {
            var hueApi = window.ohrbobProfileHue;
            if (!hueApi || typeof hueApi.colorFor !== 'function') return;

            var portrait = document.querySelector('#profileDropdown .profile-avatar img');
            if (!portrait || /\.svg($|\?)/i.test(portrait.src)) return;

            var hue = Number(root.getAttribute('data-rewind-hue')) || 0;
            hueApi.colorFor(portrait, hue).then(function (color) {
                if (!color) return;
                root.style.setProperty('--rw-accent', color);

                var stored = (root.getAttribute('data-rewind-accent') || '').toLowerCase();
                if (color.toLowerCase() === stored) return;

                root.setAttribute('data-rewind-accent', color);
                var url = root.getAttribute('data-rewind-store-url');
                if (!url) return;
                fetch(url, {
                    method: 'POST',
                    credentials: 'same-origin',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ color: color })
                }).catch(function () { });
            });
        }

        slides.forEach(function (slide, i) {
            slide.setAttribute('data-rewind-index', String(i));
            if (dotsHost) {
                var dot = document.createElement('button');
                dot.type = 'button';
                dot.className = 'rewind-dot';
                dot.setAttribute('aria-label', 'Go to slide ' + (i + 1) + ' of ' + slides.length);
                dot.addEventListener('click', function () {
                    if (i === index) togglePause();
                    else go(i);
                });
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
            updatePauseUi();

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

        function setActiveDotProgress(ratio) {
            var dot = dots[index];
            if (!dot) return;
            var clamped = Math.max(0, Math.min(1, ratio));
            dot.style.setProperty('--rw-dot-progress', (clamped * 100).toFixed(2) + '%');
        }

        function updatePauseUi() {
            dots.forEach(function (dot, i) {
                if (i === index) {
                    dot.classList.toggle('is-paused', auto.paused);
                    dot.setAttribute('aria-label', auto.paused ? 'Resume slideshow' : 'Pause slideshow');
                    dot.setAttribute('aria-pressed', auto.paused ? 'true' : 'false');
                } else {
                    dot.classList.remove('is-paused');
                    dot.setAttribute('aria-pressed', 'false');
                    dot.setAttribute('aria-label', 'Go to slide ' + (i + 1) + ' of ' + dots.length);
                }
            });
            root.classList.toggle('is-paused', auto.paused);
        }

        function startAutoLoop() {
            if (auto.paused || index >= slides.length - 1 || auto.frame !== null) return;
            auto.last = null;
            auto.frame = requestAnimationFrame(tick);
        }

        function stopAutoLoop() {
            if (auto.frame !== null) cancelAnimationFrame(auto.frame);
            auto.frame = null;
        }

        function togglePause() {
            if (index >= slides.length - 1) return;
            auto.paused = !auto.paused;
            if (auto.paused) stopAutoLoop();
            else startAutoLoop();
            updatePauseUi();
        }

        function go(next) {
            var clamped = Math.max(0, Math.min(slides.length - 1, next));
            if (clamped === index) return;
            index = clamped;
            auto.elapsed = 0;
            auto.last = null;
            syncState();
            setActiveDotProgress(index === slides.length - 1 ? 1 : 0);
            startAutoLoop();
        }

        function tick(now) {
            auto.frame = null;
            if (auto.paused || index >= slides.length - 1) return;

            if (auto.last === null) auto.last = now;
            var delta = Math.min(now - auto.last, 250);
            auto.last = now;
            auto.elapsed += delta;

            var ratio = auto.elapsed / SLIDE_MS;
            setActiveDotProgress(ratio);
            if (ratio >= 1) {
                go(index + 1);
                return;
            }

            auto.frame = requestAnimationFrame(tick);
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
            stopAutoLoop();
        };

        syncState();
        setActiveDotProgress(0);
        startAutoLoop();
        syncProfileAccent();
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
