// The lesson path bar: remembers in this browser which stops of the lesson were opened (a tick on them)
// and scrolls the row of stops so the current one is in view on a narrow screen. Nothing is sent anywhere.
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
