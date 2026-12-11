// The lesson path bar: remembers in this browser which stops of the lesson were opened (a tick on them)
// and scrolls the row of stops so the current one is in view on a narrow screen. Nothing is sent anywhere.
// On a stop with a preview (.sl-viewer: a video, PDF, book, document) the full-screen button sits right of
// the stops; full screen takes the bar along, and the next stop of the same lesson opens in full screen too
// (remembered for this tab only) until the student leaves it.
(function () {
    'use strict';

    const MAX_KEYS = 60;
    const KEY_PATTERN = /^(lesson|[rqe]:\d{1,9})$/;

    function storageKey(lessonId) {
        return 'sl-lesson-seen-' + lessonId;
    }

    function readSeen(lessonId) {
        try {
            const value = JSON.parse(localStorage.getItem(storageKey(lessonId)) || '[]');
            return Array.isArray(value) ? value.filter(k => typeof k === 'string' && KEY_PATTERN.test(k)) : [];
        } catch {
            return [];
        }
    }

    function saveSeen(lessonId, keys) {
        try {
            localStorage.setItem(storageKey(lessonId), JSON.stringify(keys.slice(-MAX_KEYS)));
        } catch {
            // Private mode or a full storage: the ticks are only a convenience
        }
    }

    function markSeen(bar, seen) {
        bar.querySelectorAll('.lesson-step[data-lesson-key]').forEach(step => {
            if (!seen.has(step.dataset.lessonKey) || step.querySelector('.seen')) {
                return;
            }

            step.classList.add('is-seen');
            const tick = document.createElement('i');
            tick.className = 'bi bi-check-lg seen';
            tick.setAttribute('aria-hidden', 'true');
            step.appendChild(tick);

            const hint = document.createElement('span');
            hint.className = 'visually-hidden';
            hint.textContent = ' (разгледано)';
            step.appendChild(hint);
        });
    }

    // Only the row moves, never the page
    function showCurrent(bar) {
        const row = bar.querySelector('.lesson-path-steps');
        const current = row && row.querySelector('[aria-current="step"]');
        if (!current || row.scrollWidth <= row.clientWidth) {
            return;
        }

        const rowBox = row.getBoundingClientRect();
        const box = current.getBoundingClientRect();
        row.scrollLeft += (box.left - rowBox.left) - (row.clientWidth - box.width) / 2;
    }

    const FULLSCREEN_KEY = 'sl-lesson-fullscreen';

    function rememberFullscreen(lessonId, on) {
        try {
            if (on) {
                sessionStorage.setItem(FULLSCREEN_KEY, lessonId);
            } else {
                sessionStorage.removeItem(FULLSCREEN_KEY);
            }
        } catch {
            // Without storage the next stop just opens normally
        }
    }

    function fullscreenRemembered(lessonId) {
        try {
            return sessionStorage.getItem(FULLSCREEN_KEY) === lessonId;
        } catch {
            return false;
        }
    }

    function setupFullscreen(bar, lessonId) {
        const button = bar.querySelector('.lesson-path-fullscreen');
        // A preview (video, PDF, book, document) or, on a practice or an exam's entry, the whole stop
        const viewer = document.querySelector('.sl-viewer');
        if (!button || !viewer || !window.SlMaximize) {
            return;
        }

        // The preview's own button gives way to the one in the bar (a bar left empty goes too)
        viewer.querySelectorAll('.sl-viewer-toggle').forEach(own => {
            own.hidden = true;
            const ownBar = own.parentElement;
            if (ownBar.classList.contains('sl-viewer-bar') && ownBar.children.length === 1) {
                ownBar.hidden = true;
            }
        });
        button.hidden = false;

        // Where the bar goes back to when full screen ends
        const home = document.createComment('lesson-path');
        bar.before(home);

        viewer.addEventListener('sl-maximize', event => {
            const on = event.detail.on;
            if (on) {
                viewer.prepend(bar);
            } else {
                home.after(bar);
            }
            button.setAttribute('aria-pressed', on ? 'true' : 'false');
            button.setAttribute('aria-label', on ? 'Изход от цял екран' : 'На цял екран');
            button.title = on ? 'Изход от цял екран (Esc)' : 'На цял екран';
            button.querySelector('i').className = on ? 'bi bi-fullscreen-exit' : 'bi bi-arrows-fullscreen';
            rememberFullscreen(lessonId, on);
            showCurrent(bar);
        });

        button.addEventListener('click', () => window.SlMaximize.toggle(viewer));

        if (fullscreenRemembered(lessonId)) {
            window.SlMaximize.toggle(viewer, true);
        }
    }

    function init(bar) {
        const lessonId = bar.dataset.lessonPath;
        if (!/^\d+$/.test(lessonId || '')) {
            return;
        }

        const keys = readSeen(lessonId);
        const current = bar.dataset.lessonCurrentKey;
        if (current && KEY_PATTERN.test(current) && !keys.includes(current)) {
            keys.push(current);
            saveSeen(lessonId, keys);
        }

        markSeen(bar, new Set(keys));
        showCurrent(bar);
        setupFullscreen(bar, lessonId);
    }

    function start() {
        document.querySelectorAll('nav.lesson-path[data-lesson-path]').forEach(init);
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', start);
    } else {
        start();
    }
})();
