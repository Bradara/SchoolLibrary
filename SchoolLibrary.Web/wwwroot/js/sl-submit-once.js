// A form with data-submit-once is sent once: a second click while the server works would do the work twice.
(function () {
    'use strict';
    function buttons(form) {
        return form.querySelectorAll('button[type="submit"]');
    }

    document.querySelectorAll('form[data-submit-once]').forEach(function (form) {
        form.addEventListener('submit', function (event) {
            if (event.defaultPrevented) {
                return;
            }

            buttons(form).forEach(function (button) { button.disabled = true; });
        });

        // Back in the browser may show the page as it was left, with the button still off
        window.addEventListener('pageshow', function () {
            buttons(form).forEach(function (button) { button.disabled = false; });
        });
    });
})();
