(function () {
    // Portrait picker: mirrors the selected catalogue entry into the hidden
    // field and into the tinted preview next to the grid.
    function select(picker, key) {
        var input = picker.querySelector('[data-portrait-value]');
        if (input) {
            input.value = key;
            input.dispatchEvent(new Event('change', { bubbles: true }));
        }

        var option = picker.querySelector('.profile-portrait-option[data-portrait="' + key + '"]');
        picker.querySelectorAll('.profile-portrait-option').forEach(function (button) {
            var isSelected = button === option;
            button.classList.toggle('is-selected', isSelected);
            button.setAttribute('aria-pressed', isSelected ? 'true' : 'false');
        });

        var preview = picker.querySelector('[data-portrait-preview] img');
        var picked = option && option.querySelector('img');
        if (preview && picked) {
            preview.src = picked.src;
            // The profile colour follows the new portrait's background.
            var form = picker.closest('form');
            var huePicker = form && form.querySelector('[data-profile-color]');
            if (huePicker && window.ohrbobProfileHue) window.ohrbobProfileHue.apply(huePicker);
        }
    }

    document.addEventListener('click', function (event) {
        var option = event.target.closest('[data-portrait]');
        if (!option) return;
        var picker = option.closest('[data-profile-portrait]');
        if (picker) select(picker, option.dataset.portrait);
    });
})();
