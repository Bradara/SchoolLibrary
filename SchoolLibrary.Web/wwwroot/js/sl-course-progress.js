// A visitor's practice answers are kept in this browser by sl-practice-store.js (key "sl-practice-{quiz id}",
// { savedOn, submitted, fields }); on a course page this marks the practices started or handed in. Nothing is sent.
(function () {
    "use strict";

    var MAX_AGE = 7 * 24 * 60 * 60 * 1000; // as long as sl-practice-store.js keeps them

    function read(key) {
        try {
            var value = JSON.parse(localStorage.getItem(key));
            return value && typeof value.savedOn === "number" && Date.now() - value.savedOn <= MAX_AGE ? value : null;
        } catch (e) {
            return null;
        }
    }

    document.querySelectorAll("[data-practice-key]").forEach(function (badge) {
        var stored = read(badge.getAttribute("data-practice-key"));
        if (!stored) {
            return;
        }

        var icon = document.createElement("i");
        icon.className = "bi " + (stored.submitted ? "bi-check2-circle" : "bi-hourglass-split");
        icon.setAttribute("aria-hidden", "true");
        badge.appendChild(icon);
        badge.appendChild(document.createTextNode(stored.submitted ? " предадено в този браузър" : " започнато в този браузър"));
        badge.hidden = false;
    });
})();
