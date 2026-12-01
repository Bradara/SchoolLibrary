// Saves the exam answers on the server while the student works, so nothing is lost when the page is closed or
// reloaded, the teacher can follow the attempt, and an attempt left open can still be handed in (by the teacher,
// or by the server once the time is up). The whole form is sent a moment after each change, every 30 seconds
// (which also tells the teacher the page is still open) and when the page is left. The server answers whether
// the attempt was already handed in; then the page opens the result.
(function () {
    "use strict";

    var form = document.getElementById("sl-exam-form");
    var status = document.getElementById("sl-exam-draft-status");
    if (!form || !window.fetch || !window.FormData) {
        return;
    }

    var url = form.getAttribute("data-draft-url");
    var resultUrl = form.getAttribute("data-result-url");
    if (!url) {
        return;
    }

    var CHANGE_DELAY = 2000;
    var HEARTBEAT = 30000;

    var timer = null;
    var busy = false;
    var again = false;
    var stopped = false;
    var changedSinceSave = false;

    function setStatus(icon, text, failed) {
        if (!status) {
            return;
        }
        status.textContent = "";
        var i = document.createElement("i");
        i.className = "bi " + icon;
        status.appendChild(i);
        status.appendChild(document.createTextNode(" " + text));
        status.classList.toggle("text-danger", !!failed);
        status.classList.toggle("text-body-secondary", !failed);
    }

    function time() {
        var now = new Date();
        return String(now.getHours()).padStart(2, "0") + ":" + String(now.getMinutes()).padStart(2, "0");
    }

    // The attempt was handed in by the teacher or the server: end the watching (the proctoring and the
    // pager listen for "submit") and open the result
    function openResult() {
        stopped = true;
        form.dispatchEvent(new Event("submit", { cancelable: true }));
        window.location.replace(resultUrl);
    }

    function save(leaving) {
        if (stopped) {
            return;
        }

        if (busy && !leaving) {
            again = true;
            return;
        }

        busy = true;
        changedSinceSave = false;
        var request = fetch(url, {
            method: "POST",
            body: new FormData(form),
            credentials: "same-origin",
            keepalive: !!leaving,
            headers: { "Accept": "application/json" }
        });

        if (leaving) {
            // Nobody waits for the reply; a body over the browser's keepalive limit (64 KB) is simply not sent,
            // and the last regular save stays
            request.catch(function () { });
            busy = false;
            return;
        }

        request
            .then(function (response) {
                if (!response.ok) {
                    throw new Error(String(response.status));
                }
                return response.json();
            })
            .then(function (reply) {
                if (reply.state === "submitted" && resultUrl) {
                    openResult();
                    return;
                }
                if (reply.state === "closed") {
                    // Time is up or proctoring ended the attempt: the timer or the proctoring submits the form
                    stopped = true;
                    return;
                }
                setStatus("bi-cloud-check", "Отговорите са запазени в " + time() + ".");
            })
            .catch(function () {
                changedSinceSave = true;
                setStatus("bi-cloud-slash", "Няма връзка — отговорите ще се запазят, когато връзката се върне.", true);
            })
            .then(function () {
                busy = false;
                if (again) {
                    again = false;
                    save(false);
                }
            });
    }

    function changed() {
        changedSinceSave = true;
        window.clearTimeout(timer);
        timer = window.setTimeout(function () { save(false); }, CHANGE_DELAY);
    }

    form.addEventListener("input", changed);
    form.addEventListener("change", changed);

    // Saving ends with any submit: the button, the timer or the proctoring
    form.addEventListener("submit", function () {
        stopped = true;
        window.clearTimeout(timer);
    });

    window.setInterval(function () {
        if (!document.hidden || changedSinceSave) {
            save(false);
        }
    }, HEARTBEAT);

    // Leaving or hiding the page: send what is there now (a normal request may be cut off)
    document.addEventListener("visibilitychange", function () {
        if (document.visibilityState === "hidden" && changedSinceSave) {
            save(true);
        }
    });
    window.addEventListener("pagehide", function () {
        if (changedSinceSave) {
            save(true);
        }
    });

    // The first save says the page is open (the teacher sees the student as active)
    save(false);
})();
