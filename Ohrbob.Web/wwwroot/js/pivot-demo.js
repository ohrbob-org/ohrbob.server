// Reference wiring for the shared pivot-tab component. Real pages call the
// same OhrbobPivotTabs.init with their own element ids.
(function () {
    'use strict';

    function init() {
        if (!window.OhrbobPivotTabs) return;

        var labels = ['overview', 'appearance', 'devices', 'support', 'danger zone'];
        var status = document.getElementById('demoPivotStatus');

        window.OhrbobPivotTabs.init({
            nav: document.getElementById('demoPivotNav'),
            track: document.getElementById('demoPivotTrack'),
            viewport: document.getElementById('demoPivotViewport'),
            pages: document.getElementById('demoPivotPages'),
            onActivate: function (index) {
                if (status) status.textContent = labels[index] || String(index + 1);
            }
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();
