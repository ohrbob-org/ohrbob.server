/* Feed marker editor: coarse browser-side waveform, draggable markers,
   preview playback, and immediate save. Loaded once by _Layout; initialised
   for every htmx swap or history restore. */
(function () {
    'use strict';

    var WAVEFORM_BUCKETS = 640;
    var SKIP_SECONDS = 10;
    var EPISODE_PAGE_SIZE = 50;
    var CACHE_PREFIX = 'ohrbob_waveform_v1:';
    var CACHE_MAX_AGE_MS = 24 * 60 * 60 * 1000;
    var MIN_GAP_SECONDS = 1;

    function numberOrNull(value) {
        if (value === undefined || value === null || value === '') return null;
        var parsed = Number(value);
        return Number.isFinite(parsed) ? parsed : null;
    }

    function clamp(value, min, max) {
        return Math.min(max, Math.max(min, value));
    }

    function roundTenths(value) {
        return Math.round(value * 10) / 10;
    }

    function formatTime(seconds) {
        var total = Math.max(0, Math.round(Number(seconds) || 0));
        var hours = Math.floor(total / 3600);
        var minutes = Math.floor((total % 3600) / 60);
        var secs = total % 60;
        if (hours > 0) {
            return hours + ':' + String(minutes).padStart(2, '0') + ':' + String(secs).padStart(2, '0');
        }
        return minutes + ':' + String(secs).padStart(2, '0');
    }

    // Accepts "m:ss", "h:mm:ss", or plain seconds, so the field stays
    // forgiving while presenting the value in minutes and seconds.
    function parseTimeInput(value) {
        var text = String(value == null ? '' : value).trim();
        if (!text) return null;

        var parts = text.split(':');
        if (parts.length === 1) {
            var single = Number(parts[0]);
            return Number.isFinite(single) && single >= 0 ? single : null;
        }
        if (parts.length > 3) return null;

        var total = 0;
        for (var i = 0; i < parts.length; i++) {
            var part = Number(parts[i]);
            if (!Number.isFinite(part) || part < 0) return null;
            total = total * 60 + part;
        }
        return total;
    }

    function showToast(message, type) {
        document.body.dispatchEvent(new CustomEvent('showToast', {
            detail: { message: message, type: type || 'success' }
        }));
    }

    // Drop waveform entries that are older than the TTL even if the user never
    // revisits that episode, so the origin's storage does not accumulate them.
    function pruneExpiredCache() {
        try {
            var now = Date.now();
            for (var i = localStorage.length - 1; i >= 0; i--) {
                var key = localStorage.key(i);
                if (!key || key.indexOf(CACHE_PREFIX) !== 0) continue;
                try {
                    var parsed = JSON.parse(localStorage.getItem(key));
                    var age = now - Number(parsed && parsed.cachedAt);
                    if (!Number.isFinite(age) || age > CACHE_MAX_AGE_MS) {
                        localStorage.removeItem(key);
                    }
                } catch (error) {
                    localStorage.removeItem(key);
                }
            }
        } catch (error) {
            // Storage unavailable: nothing to prune.
        }
    }

    function init(root) {
        if (!root || root._fmBound) return;
        root._fmBound = true;

        var el = {
            list: root.querySelector('#resolvedList'),
            wave: root.querySelector('#fmWaveform'),
            canvas: root.querySelector('#fmCanvas'),
            waveStatus: root.querySelector('#fmWaveStatus'),
            startMarker: root.querySelector('#fmStartMarker'),
            endMarker: root.querySelector('#fmEndMarker'),
            suggestedStart: root.querySelector('#fmSuggestedStart'),
            suggestedEnd: root.querySelector('#fmSuggestedEnd'),
            playhead: root.querySelector('#fmPlayhead'),
            currentTime: root.querySelector('#fmTimeCurrent'),
            totalTime: root.querySelector('#fmTimeDuration'),
            audio: root.querySelector('#fmAudio'),
            playButton: root.querySelector('#fmPlay'),
            backButton: root.querySelector('#fmBack'),
            forwardButton: root.querySelector('#fmForward'),
            startInput: root.querySelector('#fmStartInput'),
            endInput: root.querySelector('#fmEndInput'),
            endLabel: root.querySelector('#fmEndLabel'),
            suggestion: root.querySelector('#fmSuggestion'),
            saveButton: root.querySelector('#fmSave'),
            useSuggestionButton: root.querySelector('#fmUseSuggestion'),
            token: root.querySelector('input[name="__RequestVerificationToken"]')
        };

        if (!el.wave || !el.canvas || !el.audio) return;

        var state = {
            duration: 0,
            peaks: null,
            start: numberOrNull(root.dataset.startSeconds),
            endOffset: numberOrNull(root.dataset.endOffsetSeconds),
            hasOverride: root.dataset.hasOverride === 'true',
            suggestedStart: numberOrNull(root.dataset.suggestedStartSeconds),
            suggestedEndOffset: numberOrNull(root.dataset.suggestedEndOffsetSeconds),
            suggestionCount: Number(root.dataset.suggestionCount) || 0,
            dragging: null,
            started: false,
            decodeToken: 0
        };

        if (state.start === null) state.start = 0;
        if (state.endOffset === null) state.endOffset = 0;

        function episodeOptions() {
            if (!el.list) return [];
            return Array.prototype.slice.call(el.list.querySelectorAll('.fm-episode-item'));
        }

        function currentOption() {
            if (el.list) {
                return el.list.querySelector('.fm-episode-item.is-active') || episodeOptions()[0] || null;
            }

            if (!root.dataset.episodeId || !root.dataset.audioSrc) return null;
            return {
                dataset: {
                    episodeId: root.dataset.episodeId,
                    audioSrc: root.dataset.audioSrc
                }
            };
        }

        function setActiveEpisode(option) {
            if (!el.list) return;
            episodeOptions().forEach(function (item) {
                var active = item === option;
                item.classList.toggle('is-active', active);
                item.setAttribute('aria-pressed', active ? 'true' : 'false');
                if (active) item.setAttribute('aria-current', 'true');
                else item.removeAttribute('aria-current');
            });
        }

        function hasSuggestion() {
            return state.suggestedStart !== null && state.suggestedEndOffset !== null;
        }

        function endAbsolute() {
            if (!state.duration) return null;
            return clamp(state.duration - state.endOffset, 0, state.duration);
        }

        function startPercent() {
            if (!state.duration) return 0;
            return clamp(state.start / state.duration, 0, 1) * 100;
        }

        function endPercent() {
            if (!state.duration) return 100;
            return clamp((state.duration - state.endOffset) / state.duration, 0, 1) * 100;
        }

        function setWaveStatus(text) {
            if (!el.waveStatus) return;
            if (!text) {
                el.waveStatus.textContent = '';
                el.waveStatus.classList.add('is-hidden');
            } else {
                el.waveStatus.textContent = text;
                el.waveStatus.classList.remove('is-hidden');
            }
        }

        function updateSuggestion() {
            if (!el.suggestion) return;
            var parts = [];
            if (state.hasOverride) {
                if (hasSuggestion()) {
                    parts.push('Suggestion: start ' + formatTime(state.suggestedStart) +
                        ', end ' + formatTime(state.suggestedEndOffset) + ' from the end (' +
                        (state.suggestionCount === 1 ? '1 edit' : state.suggestionCount + ' edits') + ').');
                } else {
                    parts.push('No suggestion yet. Your pair is the first for this feed.');
                }
            } else if (hasSuggestion()) {
                parts.push('Using the suggestion: start ' + formatTime(state.suggestedStart) +
                    ', end ' + formatTime(state.suggestedEndOffset) + ' from the end (' +
                    (state.suggestionCount === 1 ? '1 edit' : state.suggestionCount + ' edits') + ').');
            } else {
                parts.push('No markers yet. Set the first pair for this feed.');
            }
            el.suggestion.textContent = parts.join(' ');
            if (el.useSuggestionButton) {
                el.useSuggestionButton.disabled = !state.hasOverride || !hasSuggestion();
            }
        }

        function updateInputs() {
            if (el.startInput) el.startInput.value = formatTime(state.start);
            if (el.endInput) el.endInput.value = formatTime(state.endOffset);
            if (el.endLabel) {
                el.endLabel.textContent = state.duration
                    ? 'at ' + formatTime(state.duration - state.endOffset)
                    : '';
            }
        }

        function updateMarkerPositions() {
            var startPct = startPercent();
            var endPct = endPercent();
            if (el.startMarker) {
                el.startMarker.style.left = startPct + '%';
                el.startMarker.setAttribute('aria-valuenow', String(roundTenths(state.start)));
                if (state.duration) el.startMarker.setAttribute('aria-valuemax', String(Math.round(state.duration)));
            }
            if (el.endMarker) {
                el.endMarker.style.left = endPct + '%';
                el.endMarker.setAttribute('aria-valuenow', String(roundTenths(state.endOffset)));
                if (state.duration) {
                    el.endMarker.setAttribute('aria-valuemax', String(Math.round(state.duration)));
                    el.endMarker.setAttribute('aria-valuetext',
                        formatTime(state.endOffset) + ' before the end');
                }
            }

            if (el.suggestedStart && el.suggestedEnd) {
                var showSuggestion = state.hasOverride && hasSuggestion() && state.duration > 0;
                el.suggestedStart.hidden = !showSuggestion;
                el.suggestedEnd.hidden = !showSuggestion;
                if (showSuggestion) {
                    el.suggestedStart.style.left = (clamp(state.suggestedStart / state.duration, 0, 1) * 100) + '%';
                    el.suggestedEnd.style.left =
                        (clamp((state.duration - state.suggestedEndOffset) / state.duration, 0, 1) * 100) + '%';
                }
            }
        }

        function updateMarkers() {
            updateInputs();
            updateMarkerPositions();
            updateSuggestion();
            draw();
        }

        function resizeCanvas() {
            var rect = el.canvas.getBoundingClientRect();
            var dpr = window.devicePixelRatio || 1;
            var width = Math.max(1, rect.width);
            var height = Math.max(1, rect.height);
            el.canvas.width = Math.round(width * dpr);
            el.canvas.height = Math.round(height * dpr);
            var ctx = el.canvas.getContext('2d');
            if (!ctx) return { ctx: null, width: width, height: height };
            ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
            return { ctx: ctx, width: width, height: height };
        }

        function drawTrimOverlay(ctx, width, height) {
            if (!ctx || !(state.duration > 0)) return;
            var trimStartTime = clamp(state.start, 0, state.duration);
            var trimEndTime = clamp(state.duration - state.endOffset, 0, state.duration);
            if (trimStartTime <= 0 && state.endOffset <= 0) return;

            var startX = (trimStartTime / state.duration) * width;
            var endX = (trimEndTime / state.duration) * width;
            ctx.fillStyle = 'rgba(0,0,0,0.34)';
            if (startX > 0) ctx.fillRect(0, 0, startX, height);
            if (endX < width) ctx.fillRect(endX, 0, width - endX, height);
            ctx.fillStyle = 'rgba(255,255,255,0.22)';
            if (startX > 0) ctx.fillRect(Math.max(0, startX - 1), 0, 1, height);
            if (endX < width) ctx.fillRect(Math.min(width - 1, endX), 0, 1, height);
        }

        function drawFlat(ctx, width, height) {
            if (!ctx) return;
            var mid = height / 2;
            ctx.fillStyle = 'rgba(255,255,255,0.18)';
            ctx.fillRect(0, mid - 0.5, width, 1);
            var bars = Math.min(160, Math.floor(width / 6));
            var barWidth = width / bars;
            ctx.fillStyle = 'rgba(255,255,255,0.10)';
            for (var i = 0; i < bars; i++) {
                var wobble = 0.15 + 0.35 * Math.abs(Math.sin(i * 0.7));
                var h = Math.max(2, height * 0.55 * wobble);
                ctx.fillRect(i * barWidth + barWidth * 0.25, mid - h / 2, Math.max(1, barWidth * 0.5), h);
            }
            drawTrimOverlay(ctx, width, height);
        }

        function draw() {
            var size = resizeCanvas();
            var ctx = size.ctx;
            var width = size.width;
            var height = size.height;
            if (!ctx) return;
            ctx.clearRect(0, 0, width, height);

            if (!state.peaks || state.peaks.length === 0) {
                drawFlat(ctx, width, height);
                return;
            }

            var mid = height / 2;
            var count = state.peaks.length;
            var barWidth = width / count;
            var barGap = Math.min(1.5, Math.max(0.4, barWidth * 0.35));
            var playedX = state.duration ? (el.audio.currentTime / state.duration) * width : 0;

            // Flatten the waveform outside the playable window so the intro and
            // outro are unmistakable, and label the two edges with IN/OUT.
            var hasDuration = state.duration > 0;
            var trimStartTime = hasDuration ? clamp(state.start, 0, state.duration) : 0;
            var trimEndTime = hasDuration
                ? clamp(state.duration - state.endOffset, 0, state.duration)
                : 0;
            var hasTrim = hasDuration && (trimStartTime > 0 || state.endOffset > 0);

            ctx.fillStyle = 'rgba(255,255,255,0.34)';
            ctx.beginPath();
            for (var i = 0; i < count; i++) {
                var time = hasDuration ? ((i + 0.5) / count) * state.duration : 0;
                var trimmed = hasTrim && (time < trimStartTime || time > trimEndTime);
                var peak = trimmed ? 0 : clamp(state.peaks[i], 0, 1);
                var h = trimmed ? 1 : Math.max(2, peak * (height - 8));
                var x = i * barWidth;
                if (x + barWidth / 2 <= playedX) {
                    ctx.fillRect(x, mid - h / 2, Math.max(1, barWidth - barGap), h);
                }
            }
            ctx.fill();

            ctx.fillStyle = 'rgba(255,255,255,0.68)';
            ctx.beginPath();
            for (var j = 0; j < count; j++) {
                var time2 = hasDuration ? ((j + 0.5) / count) * state.duration : 0;
                var trimmed2 = hasTrim && (time2 < trimStartTime || time2 > trimEndTime);
                var peak2 = trimmed2 ? 0 : clamp(state.peaks[j], 0, 1);
                var h2 = trimmed2 ? 1 : Math.max(2, peak2 * (height - 8));
                var x2 = j * barWidth;
                if (x2 + barWidth / 2 > playedX) {
                    ctx.fillRect(x2, mid - h2 / 2, Math.max(1, barWidth - barGap), h2);
                }
            }
            ctx.fill();

            if (hasTrim) {
                drawTrimOverlay(ctx, width, height);
            }
        }

        function computePeaks(buffer, buckets) {
            var channel = buffer.getChannelData(0);
            var total = channel.length;
            var count = Math.min(buckets, Math.max(1, total));
            var bucketSize = total / count;
            // Deliberately coarse: visit a bounded number of samples per bucket
            // instead of every sample, so long episodes stay cheap.
            var stride = Math.max(1, Math.floor(bucketSize / 64));
            var peaks = new Array(count);

            for (var b = 0; b < count; b++) {
                var start = Math.floor(b * bucketSize);
                var end = Math.min(total, Math.floor((b + 1) * bucketSize));
                var max = 0;
                for (var i = start; i < end; i += stride) {
                    var value = Math.abs(channel[i]);
                    if (value > max) max = value;
                }
                peaks[b] = Math.min(1, max);
            }
            return peaks;
        }

        function readCache(episodeId) {
            try {
                var raw = localStorage.getItem(CACHE_PREFIX + episodeId);
                if (!raw) return null;
                var parsed = JSON.parse(raw);
                if (!parsed || !Array.isArray(parsed.peaks) || !Number.isFinite(parsed.duration)) {
                    localStorage.removeItem(CACHE_PREFIX + episodeId);
                    return null;
                }

                var age = Date.now() - Number(parsed.cachedAt);
                if (!Number.isFinite(age) || age > CACHE_MAX_AGE_MS) {
                    localStorage.removeItem(CACHE_PREFIX + episodeId);
                    return null;
                }

                return parsed;
            } catch (error) {
                return null;
            }
        }

        function writeCache(episodeId, duration, peaks) {
            try {
                localStorage.setItem(CACHE_PREFIX + episodeId, JSON.stringify({
                    duration: duration,
                    peaks: peaks,
                    cachedAt: Date.now()
                }));
            } catch (error) {
                // Quota/unavailable: decoding again next time is acceptable.
            }
        }

        function applyDuration(duration) {
            if (!Number.isFinite(duration) || duration <= 0) return;
            state.duration = duration;
            if (el.totalTime) el.totalTime.textContent = formatTime(duration);
            updateMarkerPositions();
            updateInputs();
        }

        function loadWaveform(episodeId, audioSrc) {
            var token = ++state.decodeToken;
            state.peaks = null;
            state.duration = 0;
            draw();
            setWaveStatus('Reading waveform…');

            var cached = readCache(episodeId);
            if (cached) {
                state.peaks = cached.peaks;
                applyDuration(cached.duration);
                setWaveStatus('');
                draw();
                updateMarkers();
                return;
            }

            // Decode roughly: an OfflineAudioContext at 8 kHz resamples the
            // buffer while decoding. A waveform needs peaks, not fidelity, and
            // this cuts a long episode's decoded memory by roughly 5x.
            var OfflineCtx = window.OfflineAudioContext || window.webkitOfflineAudioContext;
            var AudioCtx = window.AudioContext || window.webkitAudioContext;
            var ContextCtor = OfflineCtx || AudioCtx;
            if (!ContextCtor || !audioSrc) {
                setWaveStatus('Waveform unavailable');
                var flat = resizeCanvas();
                drawFlat(flat.ctx, flat.width, flat.height);
                return;
            }

            var audioContext = null;
            var isOfflineContext = Boolean(OfflineCtx);
            fetch(audioSrc, { credentials: 'same-origin' })
                .then(function (response) {
                    if (!response.ok) throw new Error('HTTP ' + response.status);
                    return response.arrayBuffer();
                })
                .then(function (buffer) {
                    audioContext = isOfflineContext ? new OfflineCtx(1, 1, 8000) : new AudioCtx();
                    return audioContext.decodeAudioData(buffer);
                })
                .then(function (decoded) {
                    if (token !== state.decodeToken) return;

                    var peaks = computePeaks(decoded, WAVEFORM_BUCKETS);
                    var duration = decoded.duration;
                    state.peaks = peaks;
                    applyDuration(duration);
                    writeCache(episodeId, duration, peaks);
                    setWaveStatus('');
                    draw();
                    updateMarkers();
                })
                .catch(function () {
                    if (token !== state.decodeToken) return;
                    setWaveStatus('Waveform unavailable — markers still work');
                    var fallback = resizeCanvas();
                    drawFlat(fallback.ctx, fallback.width, fallback.height);
                })
                .finally(function () {
                    if (!audioContext || isOfflineContext) return;
                    try { audioContext.close(); } catch (error) { /* already closed */ }
                });
        }

        function episodeUrl(episodeId) {
            var url = new URL(window.location.href, window.location.origin);
            if (episodeId) url.searchParams.set('episodeId', episodeId);
            return url.toString();
        }

        function loadEpisode(option) {
            option = option || currentOption();
            if (!option) return;
            setActiveEpisode(option);
            el.audio.pause();
            el.audio.src = option.dataset.audioSrc || '';
            el.audio.load();
            state.started = false;
            updatePlayButton();
            if (el.currentTime) el.currentTime.textContent = '0:00';
            if (el.playhead) {
                el.playhead.classList.remove('is-visible');
                el.playhead.style.left = '0%';
            }
            try {
                window.history.replaceState(
                    window.history.state, '', episodeUrl(option.dataset.episodeId));
            } catch (error) {
                // Sandboxed contexts may refuse; the page still works.
            }
            loadWaveform(option.dataset.episodeId, option.dataset.audioSrc);
            updateMarkers();
        }

        function updatePlayButton() {
            if (!el.playButton) return;
            var playing = !el.audio.paused && !el.audio.ended;
            var icon = el.playButton.querySelector('i');
            if (icon) icon.className = playing ? 'bi bi-pause-fill' : 'bi bi-play-fill';
            el.playButton.title = playing ? 'Pause' : 'Play';
            el.playButton.setAttribute('aria-label', playing ? 'Pause' : 'Play');
        }

        function updatePlayhead() {
            var duration = state.duration || el.audio.duration;
            if (!Number.isFinite(duration) || duration <= 0) return;
            var pct = clamp(el.audio.currentTime / duration, 0, 1) * 100;
            if (el.playhead) {
                el.playhead.classList.add('is-visible');
                el.playhead.style.left = pct + '%';
            }
            if (el.currentTime) el.currentTime.textContent = formatTime(el.audio.currentTime);
            draw();
        }

        function seekTo(seconds) {
            var duration = state.duration || el.audio.duration;
            if (!Number.isFinite(duration) || duration <= 0) return;
            el.audio.currentTime = clamp(seconds, 0, duration);
            updatePlayhead();
        }

        function timeFromClientX(clientX) {
            var rect = el.wave.getBoundingClientRect();
            var ratio = clamp((clientX - rect.left) / Math.max(1, rect.width), 0, 1);
            return ratio * state.duration;
        }

        function setStartFromSeconds(seconds) {
            var max = state.duration ? state.duration - state.endOffset - MIN_GAP_SECONDS : Infinity;
            state.start = clamp(seconds, 0, Math.max(0, max));
            updateMarkers();
        }

        function setEndOffsetFromSeconds(offset) {
            var max = state.duration ? state.duration - state.start - MIN_GAP_SECONDS : Infinity;
            state.endOffset = clamp(offset, 0, Math.max(0, max));
            updateMarkers();
        }

        function bindMarkerDrag(marker, which) {
            if (!marker) return;

            function onMove(event) {
                if (state.dragging !== which || !state.duration) return;
                var seconds = timeFromClientX(event.clientX);
                if (which === 'start') {
                    setStartFromSeconds(seconds);
                } else {
                    setEndOffsetFromSeconds(state.duration - seconds);
                }
            }

            function stop(event) {
                if (state.dragging !== which) return;
                state.dragging = null;
                marker.classList.remove('is-dragging');
                try { marker.releasePointerCapture(event.pointerId); } catch (error) { /* not captured */ }
            }

            marker.addEventListener('pointerdown', function (event) {
                if (!state.duration) return;
                event.preventDefault();
                event.stopPropagation();
                state.dragging = which;
                marker.classList.add('is-dragging');
                try { marker.setPointerCapture(event.pointerId); } catch (error) { /* ignore */ }
                onMove(event);
            });
            marker.addEventListener('pointermove', onMove);
            marker.addEventListener('pointerup', stop);
            marker.addEventListener('pointercancel', stop);

            marker.addEventListener('keydown', function (event) {
                if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
                event.preventDefault();
                var step = event.shiftKey ? SKIP_SECONDS : 1;
                var direction = event.key === 'ArrowRight' ? 1 : -1;
                if (which === 'start') {
                    setStartFromSeconds(state.start + direction * step);
                } else {
                    setEndOffsetFromSeconds(state.endOffset - direction * step);
                }
            });
        }

        function bindInputs() {
            if (el.startInput) {
                el.startInput.addEventListener('change', function () {
                    var value = parseTimeInput(el.startInput.value);
                    if (value !== null) setStartFromSeconds(value);
                    else updateMarkers();
                });
            }
            if (el.endInput) {
                el.endInput.addEventListener('change', function () {
                    var value = parseTimeInput(el.endInput.value);
                    if (value !== null) setEndOffsetFromSeconds(value);
                    else updateMarkers();
                });
            }
        }

        function applyDto(dto) {
            if (!dto) return;
            state.hasOverride = Boolean(dto.hasOverride);
            state.suggestedStart = numberOrNull(dto.suggestedStartSeconds);
            state.suggestedEndOffset = numberOrNull(dto.suggestedEndOffsetSeconds);
            state.suggestionCount = Number(dto.suggestionSampleCount) || 0;
            state.start = numberOrNull(dto.startSeconds) === null ? 0 : numberOrNull(dto.startSeconds);
            state.endOffset = numberOrNull(dto.endOffsetSeconds) === null ? 0 : numberOrNull(dto.endOffsetSeconds);

            // Keep the DOM snapshot (used by htmx history restore) in step with
            // the in-memory state.
            root.dataset.hasOverride = state.hasOverride ? 'true' : 'false';
            root.dataset.startSeconds = String(roundTenths(state.start));
            root.dataset.endOffsetSeconds = String(roundTenths(state.endOffset));
            root.dataset.suggestedStartSeconds =
                state.suggestedStart === null ? '' : String(roundTenths(state.suggestedStart));
            root.dataset.suggestedEndOffsetSeconds =
                state.suggestedEndOffset === null ? '' : String(roundTenths(state.suggestedEndOffset));
            root.dataset.suggestionCount = String(state.suggestionCount);

            updateMarkers();
        }

        function antiforgeryToken() {
            return el.token ? el.token.value : '';
        }

        function postForm(url, fields) {
            var body = new URLSearchParams();
            Object.keys(fields).forEach(function (key) {
                body.set(key, fields[key]);
            });
            return fetch(url, {
                method: 'POST',
                credentials: 'same-origin',
                headers: {
                    'Content-Type': 'application/x-www-form-urlencoded',
                    'RequestVerificationToken': antiforgeryToken()
                },
                body: body.toString()
            });
        }

        function validMarkers() {
            if (!Number.isFinite(state.start) || state.start < 0) return false;
            if (!Number.isFinite(state.endOffset) || state.endOffset < 0) return false;
            if (state.duration > 0 && state.start + state.endOffset >= state.duration - MIN_GAP_SECONDS) return false;
            return true;
        }

        function saveMarkers() {
            if (!validMarkers()) {
                showToast('The markers must leave at least one second of episode between them.', 'danger');
                return;
            }
            if (el.saveButton) el.saveButton.disabled = true;
            postForm(root.dataset.saveUrl, {
                feedId: root.dataset.feedId,
                startSeconds: String(roundTenths(state.start)),
                endOffsetSeconds: String(roundTenths(state.endOffset))
            })
                .then(function (response) {
                    if (!response.ok) throw new Error('Save failed');
                    return response.json();
                })
                .then(function (dto) {
                    applyDto(dto);
                    showToast('Markers saved.', 'success');
                })
                .catch(function () {
                    showToast('Could not save the markers.', 'danger');
                })
                .finally(function () {
                    if (el.saveButton) el.saveButton.disabled = false;
                });
        }

        function useSuggestion() {
            if (!state.hasOverride) return;
            if (el.useSuggestionButton) el.useSuggestionButton.disabled = true;
            postForm(root.dataset.clearUrl, { feedId: root.dataset.feedId })
                .then(function (response) {
                    if (!response.ok) throw new Error('Clear failed');
                    return response.json();
                })
                .then(function (dto) {
                    applyDto(dto);
                    showToast('Using the suggested markers.', 'success');
                })
                .catch(function () {
                    showToast('Could not clear the marker override.', 'danger');
                })
                .finally(function () {
                    updateSuggestion();
                });
        }

        // --- Preview playback -------------------------------------------------
        if (el.playButton) {
            el.playButton.addEventListener('click', function () {
                if (!el.audio.src) {
                    var option = currentOption();
                    if (option) el.audio.src = option.dataset.audioSrc || '';
                }
                if (!el.audio.paused) {
                    el.audio.pause();
                    return;
                }
                if (!state.started) {
                    state.started = true;
                    var start = state.start || 0;
                    if (start > 0) {
                        try { el.audio.currentTime = start; } catch (error) { /* metadata not ready */ }
                    }
                }
                if (typeof window._ohrbobPauseForPreview === 'function') {
                    window._ohrbobPauseForPreview();
                }
                var promise = el.audio.play();
                if (promise && promise.catch) promise.catch(function () {
                    showToast('The preview could not start.', 'danger');
                });
            });
        }

        if (el.backButton) {
            el.backButton.addEventListener('click', function () {
                seekTo(el.audio.currentTime - SKIP_SECONDS);
            });
        }
        if (el.forwardButton) {
            el.forwardButton.addEventListener('click', function () {
                seekTo(el.audio.currentTime + SKIP_SECONDS);
            });
        }

        el.audio.addEventListener('play', updatePlayButton);
        el.audio.addEventListener('pause', updatePlayButton);
        el.audio.addEventListener('ended', updatePlayButton);
        el.audio.addEventListener('timeupdate', updatePlayhead);
        el.audio.addEventListener('loadedmetadata', function () {
            applyDuration(el.audio.duration);
            updatePlayhead();
        });
        el.audio.addEventListener('error', function () {
            showToast('The episode audio could not be loaded for preview.', 'danger');
        });

        el.wave.addEventListener('click', function (event) {
            if (state.dragging || !state.duration) return;
            if (event.target.closest('.fm-marker')) return;
            seekTo(timeFromClientX(event.clientX));
        });

        bindMarkerDrag(el.startMarker, 'start');
        bindMarkerDrag(el.endMarker, 'end');
        bindInputs();

        if (el.saveButton) el.saveButton.addEventListener('click', saveMarkers);
        if (el.useSuggestionButton) el.useSuggestionButton.addEventListener('click', useSuggestion);

        if (el.list) {
            el.list.addEventListener('click', function (event) {
                var option = event.target.closest('.fm-episode-item');
                if (!option || option === currentOption()) return;
                loadEpisode(option);
            });

            el.list.addEventListener('keydown', function (event) {
                if (event.key !== 'Enter' && event.key !== ' ') return;
                var option = event.target.closest('.fm-episode-item');
                if (!option) return;
                event.preventDefault();
                if (option !== currentOption()) loadEpisode(option);
            });
        }

        if (typeof ResizeObserver !== 'undefined') {
            var observer = new ResizeObserver(function () { draw(); });
            observer.observe(el.wave);
            root._fmResizeObserver = observer;
        } else {
            window.addEventListener('resize', draw);
        }

        // Initial episode: prefer the episode in the URL (htmx history restore
        // can restore an older selection), then the server-selected one.
        // Load metadata immediately so the duration is known even if waveform
        // decoding fails.
        try {
            var requestedEpisode = new URL(window.location.href).searchParams.get('episodeId');
            if (requestedEpisode) {
                var requestedOption = null;
                episodeOptions().some(function (option) {
                    if (option.dataset.episodeId === requestedEpisode) {
                        requestedOption = option;
                        return true;
                    }
                    return false;
                });
                if (requestedOption) setActiveEpisode(requestedOption);
            }
        } catch (error) {
            // Malformed URL: keep the server selection.
        }

        // The station-editor style pivot: large tabs on narrow screens, both
        // panes side by side on desktop. Mirrors initEditorPivot in Stations/Edit.
        function initPivot() {
            var nav = root.querySelector('#fmPivotNav');
            var track = root.querySelector('#fmPivotTrack');
            var viewport = root.querySelector('#fmPivotViewport');
            var pages = root.querySelector('#fmPivotPages');
            var tabs = Array.prototype.slice.call(root.querySelectorAll('.editor-pivot-tab'));
            var panes = [
                root.querySelector('#fmEpisodesPane'),
                root.querySelector('#fmMarkersPane')
            ];
            if (!nav || !track || !viewport || !pages || tabs.length === 0 || panes.some(function (p) { return !p; })) return;

            var mobile = window.matchMedia('(max-width: 991.98px)');
            var active = 0;

            function syncHeight() {
                panes.forEach(function (pane) {
                    pane.style.height = '';
                    pane.style.overflow = '';
                });

                if (!mobile.matches) {
                    viewport.style.height = '';
                    return;
                }

                var tallest = panes.reduce(function (height, pane) {
                    return Math.max(height, pane.offsetHeight);
                }, 0);
                viewport.style.height = tallest + 'px';
            }

            root._fmPivotSync = syncHeight;

            function activate(index, userInitiated) {
                active = Math.max(0, Math.min(panes.length - 1, index));

                tabs.forEach(function (tab, i) {
                    var isActive = i === active;
                    tab.classList.toggle('is-active', isActive);
                    tab.setAttribute('aria-selected', isActive ? 'true' : 'false');
                    tab.setAttribute('tabindex', isActive ? '0' : '-1');
                });

                panes.forEach(function (pane, i) {
                    var isActive = i === active;
                    var hidden = mobile.matches && !isActive;
                    pane.classList.toggle('is-active', isActive);
                    pane.setAttribute('aria-hidden', hidden ? 'true' : 'false');
                    pane.inert = hidden;
                });

                if (mobile.matches) {
                    var offset = panes[active].offsetLeft - panes[0].offsetLeft;
                    pages.style.transform = 'translateX(-' + offset + 'px)';

                    var tab = tabs[active];
                    if (tab) {
                        var padding = parseFloat(getComputedStyle(track).paddingLeft) || 0;
                        track.style.transform = 'translateX(' + (-Math.max(0, tab.offsetLeft - padding)) + 'px)';
                    }

                    syncHeight();
                } else {
                    pages.style.transform = '';
                    track.style.transform = '';
                    viewport.style.height = '';
                }
            }

            tabs.forEach(function (tab) {
                tab.addEventListener('click', function () {
                    activate(Number(tab.dataset.fmTab), true);
                });
            });

            nav.addEventListener('keydown', function (event) {
                if (event.key !== 'ArrowRight' && event.key !== 'ArrowLeft') return;
                event.preventDefault();
                var next = event.key === 'ArrowRight'
                    ? Math.min(panes.length - 1, active + 1)
                    : Math.max(0, active - 1);
                activate(next, true);
                tabs[next].focus();
            });

            if (window.OhrbobPivotDrag) {
                window.OhrbobPivotDrag.attach({
                    nav: track,
                    pages: pages,
                    viewport: viewport,
                    count: panes.length,
                    enabled: function () { return mobile.matches; },
                    getActive: function () { return active; },
                    offset: function (index) { return panes[index].offsetLeft - panes[0].offsetLeft; },
                    navShift: function (index) {
                        var tab = tabs[index];
                        var padding = parseFloat(getComputedStyle(track).paddingLeft) || 0;
                        return -Math.max(0, tab.offsetLeft - padding);
                    },
                    activate: function (index, userInitiated) { activate(index, !!userInitiated); }
                });
            }

            var relayout = function () {
                if (mobile.matches) {
                    activate(active, false);
                } else {
                    viewport.style.height = '';
                    pages.style.transform = '';
                    track.style.transform = '';
                }
            };

            window.addEventListener('resize', relayout);
            if (mobile.addEventListener) mobile.addEventListener('change', relayout);
            else if (mobile.addListener) mobile.addListener(relayout);

            activate(0, false);
        }

        initPivot();

        // Playlist-style paging: append the next page of episode cards.
        function initLoadMore() {
            var button = root.querySelector('#fmLoadMoreEpisodes');
            if (!button) return;

            button.addEventListener('click', function () {
                if (button.disabled) return;

                var skip = Number(button.dataset.skip || EPISODE_PAGE_SIZE);
                var separator = button.dataset.url.indexOf('?') === -1 ? '?' : '&';
                var url = button.dataset.url + separator + 'skip=' + encodeURIComponent(skip);
                var original = button.textContent;

                button.disabled = true;
                button.textContent = 'Loading…';

                fetch(url, { credentials: 'same-origin', cache: 'no-store' })
                    .then(function (response) {
                        if (!response.ok) throw new Error('Could not load more episodes.');
                        return response.text().then(function (html) {
                            return {
                                html: html,
                                hasMore: response.headers.get('X-Has-More') === 'true'
                            };
                        });
                    })
                    .then(function (result) {
                        el.list.insertAdjacentHTML('beforeend', result.html);
                        if (result.hasMore) {
                            button.dataset.skip = String(skip + EPISODE_PAGE_SIZE);
                            button.disabled = false;
                            button.textContent = original;
                        } else {
                            button.remove();
                        }
                        if (typeof root._fmPivotSync === 'function') root._fmPivotSync();
                    })
                    .catch(function () {
                        button.disabled = false;
                        button.textContent = original;
                        showToast('Could not load more episodes.', 'danger');
                    });
            });
        }

        initLoadMore();

        var initial = currentOption();
        if (initial) {
            setActiveEpisode(initial);
            if (el.totalTime) el.totalTime.textContent = '--:--';
            if (!el.audio.getAttribute('src') && initial.dataset.audioSrc) {
                el.audio.src = initial.dataset.audioSrc;
                el.audio.load();
            }
            loadWaveform(initial.dataset.episodeId, initial.dataset.audioSrc);
        }
        updateMarkers();
        draw();
    }

    function initAll() {
        document.querySelectorAll('#feedMarkers').forEach(init);
    }

    pruneExpiredCache();

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initAll);
    } else {
        initAll();
    }

    document.body.addEventListener('htmx:afterSettle', initAll);
    document.body.addEventListener('htmx:historyRestore', initAll);
})();
