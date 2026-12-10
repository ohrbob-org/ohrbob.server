(function () {
    // The hue slider is a relative rotation (-180..180). The profile colour is
    // derived from the portrait itself: the top-left pixel's colour, rotated by
    // the slider. That keeps the profile colour in sync with the artwork on every
    // surface (tile background, nav, player API) without a server-side decoder.
    var pixels = {};
    // Pending colour measurements per form. Submitting while the portrait is
    // still being measured would save the stale colour, so the submit waits.
    var pending = new WeakMap();

    function rgbToHsl(r, g, b) {
        var red = r / 255;
        var green = g / 255;
        var blue = b / 255;
        var max = Math.max(red, green, blue);
        var min = Math.min(red, green, blue);
        var delta = max - min;
        var lightness = (max + min) / 2;

        if (delta === 0) return { h: 0, s: 0, l: lightness };

        var saturation = delta / (1 - Math.abs(2 * lightness - 1));
        var hue = max === red
            ? ((green - blue) / delta) % 6
            : max === green
                ? (blue - red) / delta + 2
                : (red - green) / delta + 4;

        hue *= 60;
        if (hue < 0) hue += 360;
        return { h: hue, s: saturation, l: lightness };
    }

    function hslToHex(hue, saturation, lightness) {
        var h = ((hue % 360) + 360) % 360 / 360;
        var c = (1 - Math.abs(2 * lightness - 1)) * saturation;
        var x = c * (1 - Math.abs((h * 6) % 2 - 1));
        var m = lightness - c / 2;
        var r = 0, g = 0, b = 0;
        if (h < 1 / 6) { r = c; g = x; }
        else if (h < 2 / 6) { r = x; g = c; }
        else if (h < 3 / 6) { g = c; b = x; }
        else if (h < 4 / 6) { g = x; b = c; }
        else if (h < 5 / 6) { r = x; b = c; }
        else { r = c; b = x; }

        function channel(value) {
            return Math.round((value + m) * 255).toString(16).padStart(2, '0');
        }

        return '#' + channel(r) + channel(g) + channel(b);
    }

    function whenLoaded(img) {
        if (img.complete && img.naturalWidth > 0) return Promise.resolve(true);
        return new Promise(function (resolve) {
            img.addEventListener('load', function () { resolve(true); }, { once: true });
            img.addEventListener('error', function () { resolve(false); }, { once: true });
        });
    }

    function measureTopLeft(img) {
        try {
            var canvas = document.createElement('canvas');
            canvas.width = img.naturalWidth;
            canvas.height = img.naturalHeight;
            var context = canvas.getContext('2d', { willReadFrequently: true });
            context.drawImage(img, 0, 0);
            var pixel = context.getImageData(0, 0, 1, 1).data;
            return rgbToHsl(pixel[0], pixel[1], pixel[2]);
        } catch (error) {
            return null;
        }
    }

    function topLeftColor(img) {
        var key = img.src;
        if (Object.prototype.hasOwnProperty.call(pixels, key)) {
            return Promise.resolve(pixels[key]);
        }

        return whenLoaded(img).then(function (loaded) {
            if (!loaded) return null;
            var pixel = measureTopLeft(img);
            if (pixel !== null) pixels[key] = pixel;
            return pixel;
        });
    }

    function format(offset) {
        return (offset > 0 ? '+' : '') + offset + '\u00b0';
    }

    function apply(picker) {
        var slider = picker.querySelector('[data-hue-slider]');
        if (!slider) return;

        var offset = Number(slider.value);
        var output = picker.querySelector('[data-hue-value]');
        if (output) output.textContent = format(offset);

        var preview = document.querySelector('[data-portrait-preview]');
        if (!preview) return;
        preview.style.setProperty('--avatar-hue', offset + 'deg');

        var img = preview.querySelector('img');
        if (!img || preview.dataset.portraitFallback === 'true') return;

        var measurement = topLeftColor(img).then(function (pixel) {
            if (pixel === null) return;

            // Read the slider again: the measurement may finish after more drags.
            var current = Number(slider.value);
            var color = hslToHex(pixel.h + current, pixel.s, pixel.l);
            preview.style.setProperty('--metro-avatar', color);

            var hidden = picker.querySelector('[data-color-value]');
            if (hidden) hidden.value = color;
        });

        pending.set(picker, measurement);
        measurement.finally(function () {
            if (pending.get(picker) === measurement) pending.delete(picker);
        });
    }

    document.addEventListener('input', function (event) {
        var slider = event.target.closest('[data-hue-slider]');
        if (!slider) return;
        var picker = slider.closest('[data-profile-color]');
        if (picker) apply(picker);
    });

    document.addEventListener('DOMContentLoaded', function () {
        document.querySelectorAll('[data-profile-color]').forEach(apply);
    });

    // A portrait change starts an async measurement. If the form is submitted
    // before it finishes, wait for the measured colour instead of saving a stale one.
    document.addEventListener('submit', function (event) {
        var form = event.target;
        if (!(form instanceof HTMLFormElement)) return;
        var picker = form.querySelector('[data-profile-color]');
        if (!picker) return;
        var measurement = pending.get(picker);
        if (!measurement) return;

        event.preventDefault();
        measurement.finally(function () { form.requestSubmit(); });
    });

    // Double-click (mouse) or double-tap (touch) resets the shift to neutral.
    function reset(picker) {
        var slider = picker.querySelector('[data-hue-slider]');
        if (!slider) return;
        slider.value = '0';
        apply(picker);
    }

    document.addEventListener('dblclick', function (event) {
        var slider = event.target.closest('[data-hue-slider]');
        if (!slider) return;
        event.preventDefault();
        reset(slider.closest('[data-profile-color]'));
    });

    var lastTapTime = 0;
    var lastTapSlider = null;

    document.addEventListener('pointerup', function (event) {
        var slider = event.target.closest('[data-hue-slider]');
        if (!slider) {
            lastTapTime = 0;
            lastTapSlider = null;
            return;
        }

        if (event.pointerType === 'mouse') return; // dblclick handles mice

        var now = Date.now();
        if (lastTapSlider === slider && now - lastTapTime < 350) {
            reset(slider.closest('[data-profile-color]'));
            lastTapTime = 0;
            lastTapSlider = null;
        } else {
            lastTapTime = now;
            lastTapSlider = slider;
        }
    });

    // The portrait picker changes the image, and with it the profile colour.
    window.ohrbobProfileHue = {
        apply: apply,
        // Resolve a colour for an arbitrary portrait image plus hue offset.
        // Used by the Rewind to heal a stale stored profile colour.
        colorFor: function (img, offset) {
            return topLeftColor(img).then(function (pixel) {
                if (pixel === null) return null;
                return hslToHex(pixel.h + offset, pixel.s, pixel.l);
            });
        }
    };

    // The nav lives outside the HTMX-swapped content, so refresh its avatars from the cards.
    function syncNavColors() {
        document.querySelectorAll('#profileDropdown [data-profile-id]').forEach(function (avatar) {
            var card = document.querySelector('#main-content .profile-avatar[data-profile-id="' + avatar.dataset.profileId + '"]');
            if (card) {
                avatar.style.backgroundColor = getComputedStyle(card).backgroundColor;
                avatar.style.setProperty('--avatar-hue', getComputedStyle(card).getPropertyValue('--avatar-hue'));
            }
        });
    }

    document.body.addEventListener('htmx:afterSwap', syncNavColors);
})();
