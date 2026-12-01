// Refreshes the list of students who are still solving an exam (the teacher's "Наблюдение" page) every
// 10 seconds while the page is visible. The server renders the rows (all text encoded by Razor); this only
// swaps them in. A failed refresh leaves the last list and tries again next time.
(function () {
    "use strict";

    var box = document.getElementById("sl-exam-monitor");
    if (!box || !window.fetch) {
        return;
    }

    var url = box.getAttribute("data-refresh-url");
    var INTERVAL = 10000;
    var busy = false;

    function refresh() {
        // Not while the page is hidden, nor while the teacher is about to press a button in the list
        if (busy || document.hidden || box.contains(document.activeElement)) {
            return;
        }

        busy = true;
        fetch(url, { credentials: "same-origin", headers: { "Accept": "text/html" } })
            .then(function (response) {
                if (!response.ok) {
                    throw new Error(String(response.status));
                }
                return response.text();
            })
            .then(function (html) {
                box.innerHTML = html;
            })
            .catch(function () { /* keep the last list */ })
            .then(function () {
                busy = false;
            });
    }

    window.setInterval(refresh, INTERVAL);
    document.addEventListener("visibilitychange", function () {
        if (!document.hidden) {
            refresh();
        }
    });
})();
