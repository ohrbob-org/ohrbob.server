/* One-click add-to-station picker shared by Discover, Share and feed details.
   Delegated document handlers survive htmx swaps and modal re-openings. */
(function () {
    'use strict';

    function toast(message, type) {
        document.body.dispatchEvent(new CustomEvent('showToast', {
            detail: { message: message, type: type || 'success' }
        }));
    }

    function statusOf(picker) {
        return picker ? picker.querySelector('[data-station-status]') : null;
    }

    function setStatus(picker, message) {
        var status = statusOf(picker);
        if (status) status.textContent = message || '';
    }

    function feedCountOf(row) {
        var feeds = (row.dataset.feeds || '').split(';').filter(Boolean);
        return feeds.length;
    }

    function refreshRow(row, feedUrl) {
        if (!row) return;
        var feeds = (row.dataset.feeds || '').split(';').filter(Boolean);
        var already = !!feedUrl && feeds.some(function (f) {
            return f.toLowerCase() === feedUrl.toLowerCase();
        });
        row.classList.toggle('is-added', already);
        var button = row.querySelector('[data-station-add]');
        if (button) button.setAttribute('aria-checked', already ? 'true' : 'false');
        var meta = row.querySelector('[data-station-meta]');
        if (meta) {
            meta.textContent = already
                ? 'Added'
                : feedCountOf(row) + ' ' + (feedCountOf(row) === 1 ? 'podcast' : 'podcasts');
        }
    }

    function refreshPicker(picker) {
        if (!picker) return;
        var feedUrl = picker.dataset.feedUrl || '';
        picker.querySelectorAll('[data-station-row]').forEach(function (row) {
            refreshRow(row, feedUrl);
        });
        var empty = picker.querySelector('[data-station-empty]');
        if (empty) empty.hidden = picker.querySelectorAll('[data-station-row]').length > 0;
    }

    function dispatchTriggers(response) {
        var trigger = response.headers.get('HX-Trigger');
        if (!trigger) return null;
        try {
            var events = JSON.parse(trigger);
            Object.keys(events).forEach(function (name) {
                document.body.dispatchEvent(new CustomEvent(name, { detail: events[name] }));
            });
            return events;
        } catch (error) {
            return null;
        }
    }

    function postFeed(url, payload, fallbackMessage) {
        return fetch(url, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(payload)
        }).then(function (response) {
            if (response.ok) {
                var events = dispatchTriggers(response);
                return { ok: true, events: events || {} };
            }
            var trigger = response.headers.get('HX-Trigger');
            var parsed = null;
            if (trigger) {
                try { parsed = JSON.parse(trigger); } catch (error) { parsed = null; }
            }
            if (!parsed || !parsed.showToast) {
                return response.text().then(function (text) {
                    var message = text || fallbackMessage;
                    toast(message, 'danger');
                    return { ok: false, message: message };
                });
            }
            var events = dispatchTriggers(response);
            return {
                ok: false,
                message: (events && events.showToast && events.showToast.message) || fallbackMessage
            };
        });
    }

    function toggleRow(picker, row, button) {
        var feedUrl = picker.dataset.feedUrl || '';
        var feedTitle = picker.dataset.feedTitle || '';
        var stationId = row.dataset.stationId || '';
        var stationName = row.dataset.stationName || '';
        if (!feedUrl || !stationId) return;

        var feeds = (row.dataset.feeds || '').split(';').filter(Boolean);
        var already = feeds.some(function (f) {
            return f.toLowerCase() === feedUrl.toLowerCase();
        });

        button.disabled = true;
        setStatus(picker, '');

        if (already) {
            postFeed('/Discover/RemoveFeed', { feedUrl: feedUrl, stationId: stationId }, 'Could not remove this podcast.')
                .then(function (result) {
                    if (!result.ok) {
                        setStatus(picker, result.message || 'Could not remove this podcast.');
                        return;
                    }
                    row.dataset.feeds = feeds.filter(function (f) {
                        return f.toLowerCase() !== feedUrl.toLowerCase();
                    }).join(';');
                    refreshRow(row, feedUrl);
                    setStatus(picker, 'Removed podcast from ' + stationName + '.');
                }).catch(function () {
                    setStatus(picker, 'Network error removing podcast.');
                    toast('Network error removing podcast.', 'danger');
                }).finally(function () {
                    button.disabled = false;
                });
            return;
        }

        postFeed('/Discover/AddFeed', {
            feedUrl: feedUrl,
            feedTitle: feedTitle,
            stationIds: [stationId],
            createNewStation: false
        }, 'Could not add this podcast.').then(function (result) {
            if (!result.ok) {
                setStatus(picker, result.message || 'Could not add this podcast.');
                return;
            }
            feeds.push(feedUrl);
            row.dataset.feeds = feeds.join(';');
            refreshRow(row, feedUrl);
            setStatus(picker, 'Podcast added to ' + stationName + '.');
        }).catch(function () {
            setStatus(picker, 'Network error adding podcast.');
            toast('Network error adding podcast.', 'danger');
        }).finally(function () {
            button.disabled = false;
        });
    }

    function buildRow(picker, stationId, stationName, feedUrl) {
        var row = document.createElement('div');
        row.className = 'station-picker-row';
        row.setAttribute('data-station-row', '');
        row.dataset.stationId = stationId;
        row.dataset.stationName = stationName;
        row.dataset.feeds = feedUrl || '';

        var button = document.createElement('button');
        button.type = 'button';
        button.className = 'station-picker-main';
        button.setAttribute('data-station-add', '');
        button.setAttribute('role', 'checkbox');
        button.setAttribute('aria-checked', 'false');

        var check = document.createElement('span');
        check.className = 'station-picker-check';
        check.setAttribute('aria-hidden', 'true');
        check.innerHTML = '<i class="bi bi-check-lg"></i>';

        var name = document.createElement('span');
        name.className = 'station-picker-name';
        name.textContent = stationName;

        var meta = document.createElement('span');
        meta.className = 'station-picker-meta';
        meta.setAttribute('data-station-meta', '');

        button.appendChild(check);
        button.appendChild(name);
        button.appendChild(meta);

        var edit = document.createElement('a');
        edit.className = 'station-picker-edit';
        edit.href = '/Stations/Edit/' + encodeURIComponent(stationId);
        edit.setAttribute('hx-boost', 'false');
        edit.title = 'Edit ' + stationName;
        edit.setAttribute('aria-label', 'Edit ' + stationName);
        edit.innerHTML = '<i class="bi bi-pencil" aria-hidden="true"></i>';

        row.appendChild(button);
        row.appendChild(edit);

        var list = picker.querySelector('[data-station-list]');
        if (list) list.appendChild(row);
        refreshRow(row, picker.dataset.feedUrl || '');
        return row;
    }

    function createStation(picker, button) {
        var feedUrl = picker.dataset.feedUrl || '';
        var feedTitle = picker.dataset.feedTitle || '';
        var input = picker.querySelector('[data-station-new-name]');
        var name = input ? input.value.trim() : '';
        if (!name) {
            if (input) input.focus();
            setStatus(picker, 'Enter a station name.');
            return;
        }

        button.disabled = true;
        setStatus(picker, '');
        postFeed('/Discover/AddFeed', {
            feedUrl: feedUrl,
            feedTitle: feedTitle,
            stationIds: [],
            createNewStation: true,
            newStationName: name
        }, 'Could not create the station.').then(function (result) {
            if (!result.ok) {
                setStatus(picker, result.message || 'Could not create the station.');
                return;
            }
            var events = result.events || {};
            var stationId = events.stationAdded || '';
            var stationName = events.stationName || name;
            if (stationId) {
                buildRow(picker, stationId, stationName, feedUrl);
            }
            var empty = picker.querySelector('[data-station-empty]');
            if (empty) empty.hidden = picker.querySelectorAll('[data-station-row]').length > 0;
            setStatus(picker, 'Created station ' + stationName + '.');
        }).catch(function () {
            setStatus(picker, 'Network error adding podcast.');
            toast('Network error adding podcast.', 'danger');
        }).finally(function () {
            button.disabled = false;
        });
    }

    document.addEventListener('click', function (event) {
        var addButton = event.target.closest('[data-station-add]');
        if (addButton) {
            var picker = addButton.closest('[data-station-picker]');
            var row = addButton.closest('[data-station-row]');
            if (picker && row) toggleRow(picker, row, addButton);
            return;
        }

        var createButton = event.target.closest('[data-station-create]');
        if (createButton) {
            var createPicker = createButton.closest('[data-station-picker]');
            if (createPicker) createStation(createPicker, createButton);
        }
    });

    document.addEventListener('keydown', function (event) {
        if (event.key !== 'Enter') return;
        var input = event.target.closest('[data-station-new-name]');
        if (!input) return;
        var picker = input.closest('[data-station-picker]');
        if (!picker) return;
        var createButton = picker.querySelector('[data-station-create]');
        if (createButton) {
            event.preventDefault();
            createStation(picker, createButton);
        }
    });

    window.OhrbobStationPicker = {
        refreshRow: refreshRow,
        refreshPicker: refreshPicker
    };
})();
