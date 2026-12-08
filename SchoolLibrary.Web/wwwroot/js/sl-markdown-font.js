// Text size of the Markdown reader: A− / A+ change it in steps, the percent in the middle resets it.
// The size is kept in this browser (localStorage) for every document; the place being read stays on
// the screen while the text grows or shrinks.
(function () {
    'use strict';

    var reader = window.SlMarkdownReader;
    var group = reader && reader.viewer.querySelector('[data-md-font]');
    if (!group) {
        return;
    }

    var KEY = 'sl-md-font';
    var MIN = 80;
    var MAX = 200;
    var STEP = 10;

    var decrease = group.querySelector('[data-md-font-dec]');
    var increase = group.querySelector('[data-md-font-inc]');
    var reset = group.querySelector('[data-md-font-reset]');

    function load() {
        try {
            return parseInt(localStorage.getItem(KEY), 10);
        } catch (e) {
            return NaN;
        }
    }

    function store(value) {
        try {
            if (value === 100) {
                localStorage.removeItem(KEY);
            } else {
                localStorage.setItem(KEY, String(value));
            }
        } catch (e) {
            // a full or blocked storage only loses the setting
        }
    }

    function clamp(value) {
        return Math.min(MAX, Math.max(MIN, value));
    }

    var percent = load();
    percent = isNaN(percent) ? 100 : clamp(Math.round(percent / STEP) * STEP);

    function apply() {
        reader.article.style.setProperty('--sl-md-font-scale', String(percent / 100));
        reset.textContent = percent + '%';
        reset.disabled = percent === 100;
        decrease.disabled = percent <= MIN;
        increase.disabled = percent >= MAX;
    }

    function change(value) {
        value = clamp(value);
        if (value === percent) {
            return;
        }
        // The first block on the screen stays where it was
        var block = reader.firstVisibleBlock();
        var before = block.getBoundingClientRect().top;
        percent = value;
        apply();
        window.scrollBy(0, block.getBoundingClientRect().top - before);
        store(percent);
    }

    decrease.addEventListener('click', function () { change(percent - STEP); });
    increase.addEventListener('click', function () { change(percent + STEP); });
    reset.addEventListener('click', function () { change(100); });

    apply();
    group.hidden = false;
})();
