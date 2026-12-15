// Keeps the answers of a practice quiz in this browser (localStorage), so a student who leaves it, for example
// for another stop of the lesson, finds them again. The server repeats the same questions for the browser
// (PracticeSeedCookie), and here the answers go back into the fields by name. Nothing extra is sent anywhere.
//   <form data-practice-store="key">           - the practice form; the key is per quiz and per signed-in user
//   [data-practice-bar]                        - says what was restored; offers the result and starting over
//   <form data-practice-restart="key">         - "Започни отначало" / "Опитай пак": forgets the stored answers
// Runs before CodeMirror is loaded, so a restored program is already in its textarea when the editor opens.
(function () {
    "use strict";

    var PREFIX = "sl-practice-";
    var MAX_AGE = 7 * 24 * 60 * 60 * 1000; // as long as the server's draw is remembered
    var SAVE_DELAY = 400;
    var FIELD = /^(answers|multi|text|match|code|codeLanguage|wrongChecks)\[\d+\]/;

    function read(key) {
        try {
            var value = JSON.parse(localStorage.getItem(key));
            var valid = value && Array.isArray(value.fields) && typeof value.savedOn === "number"
                && Date.now() - value.savedOn < MAX_AGE;
            return valid ? value : null;
        } catch (e) {
            return null;
        }
    }

    function write(key, value) {
        try {
            localStorage.setItem(key, JSON.stringify(value));
            return true;
        } catch (e) {
            return false; // private mode or full storage
        }
    }

    function remove(key) {
        try {
            localStorage.removeItem(key);
        } catch (e) {
            // Nothing stored
        }
    }

    function removeExpired() {
        try {
            Object.keys(localStorage).forEach(function (key) {
                if (key.indexOf(PREFIX) === 0 && !read(key)) {
                    localStorage.removeItem(key);
                }
            });
        } catch (e) {
            // No storage
        }
    }

    removeExpired();

    var form = document.querySelector("form[data-practice-store]");
    var restarts = document.querySelectorAll("form[data-practice-restart]");
    var restarted = false;
    var timer = null;

    restarts.forEach(function (restart) {
        restart.addEventListener("submit", function (event) {
            if (form && hasAnswers() && !window.confirm("Да изтрия ли отговорите и да започна ли отначало?")) {
                event.preventDefault();
                return;
            }
            restarted = true;
            window.clearTimeout(timer);
            remove(restart.getAttribute("data-practice-restart"));
            if (form) {
                try {
                    sessionStorage.removeItem("sl-quiz-page:" + form.getAttribute("action")); // sl-quiz-pager.js
                } catch (e) {
                    // Nothing stored
                }
            }
        });
    });

    if (!form) {
        return;
    }

    var key = form.getAttribute("data-practice-store");
    var bar = document.querySelector("[data-practice-bar]");
    var initial = JSON.stringify(collect());
    var submitted = false;

    // [name, value] of every answer field that has a value
    function collect() {
        return Array.prototype.filter.call(form.elements, function (field) {
            return FIELD.test(field.name) && !field.disabled
                && ((field.type !== "radio" && field.type !== "checkbox") || field.checked)
                && field.value !== "";
        }).map(function (field) {
            return [field.name, field.value];
        });
    }

    // The starting code and the language of an untouched program are not answers
    function hasAnswers() {
        return JSON.stringify(collect()) !== initial;
    }

    // Puts the stored values back; false when none of them belongs to a question on the page
    function restore(fields) {
        var values = new Map();
        fields.forEach(function (pair) {
            if (Array.isArray(pair) && typeof pair[0] === "string" && typeof pair[1] === "string") {
                values.set(pair[0], (values.get(pair[0]) || []).concat(pair[1]));
            }
        });

        Array.prototype.forEach.call(form.elements, function (field) {
            if (!FIELD.test(field.name)) {
                return;
            }
            var stored = values.get(field.name);
            if (field.type === "radio" || field.type === "checkbox") {
                field.checked = !!stored && stored.indexOf(field.value) >= 0;
            } else if (field.tagName === "SELECT") {
                var known = stored && Array.prototype.some.call(field.options, function (o) { return o.value === stored[0]; });
                if (known) {
                    field.value = stored[0];
                }
            } else if (stored) {
                field.value = stored[0];
            } else if (field.tagName === "TEXTAREA" && values.has(field.name.replace("code[", "codeLanguage["))) {
                field.value = ""; // the starting code was deleted
            }
        });

        // The count of wrong checks is shown next to "Провери" as well (sl-code-check.js continues from it)
        form.querySelectorAll("[data-code-check]").forEach(function (box) {
            var hidden = box.querySelector("[data-code-check-wrong]");
            var counter = box.querySelector("[data-code-check-count]");
            var wrong = hidden ? Number(hidden.value) : 0;
            if (counter && wrong > 0) {
                counter.dataset.wrong = String(wrong);
                counter.textContent = "Грешни проверки: " + wrong;
            }
        });

        return hasAnswers();
    }

    function when(time) {
        return new Date(time).toLocaleString("bg-BG", { day: "numeric", month: "long", hour: "2-digit", minute: "2-digit" });
    }

    function showBar(text, done, failed) {
        if (!bar) {
            return;
        }
        bar.hidden = false;
        bar.classList.toggle("alert-danger", !!failed);
        bar.classList.toggle("alert-light", !failed);
        bar.querySelector("[data-practice-text]").textContent = text;
        bar.querySelector("[data-practice-result]").hidden = !done;
    }

    function showStored(stored) {
        submitted = stored.submitted === true;
        showBar(submitted
            ? "Вече предадохте това упражнение на " + when(stored.savedOn) + "."
            : "Продължавате оттам, докъдето стигнахте на " + when(stored.savedOn) + ".", submitted);
    }

    function save() {
        window.clearTimeout(timer);
        timer = null;
        if (!hasAnswers()) {
            remove(key);
            return;
        }
        if (!write(key, { savedOn: Date.now(), submitted: submitted, fields: collect() })) {
            showBar("Браузърът не позволява отговорите да се запазят. Ако излезете от страницата, те ще се изгубят.", false, true);
        }
    }

    function changed(event) {
        if (restarted || !FIELD.test(event.target.name || "")) {
            return;
        }
        if (submitted) {
            submitted = false;
            showBar("Променихте отговор след предаването. Предайте отново, за да видите новия резултат.", false);
        }
        window.clearTimeout(timer);
        timer = window.setTimeout(save, SAVE_DELAY);
    }

    function flush() {
        if (timer !== null && !restarted) {
            save();
        }
    }

    var stored = read(key);
    if (stored && restore(stored.fields)) {
        showStored(stored);
    } else {
        showBar("Отговорите се пазят само в този браузър, до 7 дни.", false);
    }

    form.addEventListener("input", changed);
    form.addEventListener("change", changed);
    form.addEventListener("submit", function () {
        submitted = true;
        save();
    });
    window.addEventListener("pagehide", flush);
    document.addEventListener("visibilitychange", function () {
        if (document.visibilityState === "hidden") {
            flush();
        }
    });

    // "Back" can show the page as it was left: after starting over its questions are the old ones,
    // after submitting the bar should offer the result
    window.addEventListener("pageshow", function (event) {
        if (!event.persisted) {
            return;
        }
        var now = read(key);
        if (restarted || (!now && hasAnswers())) {
            window.location.reload();
        } else if (now) {
            showStored(now);
        }
    });
})();
