// Sends an upload form in the background and shows how much of the file is gone: a large book takes minutes on a
// slow line, and the browser alone shows nothing. When the server refuses, the reasons are shown and the form keeps
// the chosen file. Without this script the form is sent as usual.
(function () {
    'use strict';

    var MB = 1024 * 1024;

    function megabytes(bytes) {
        return (bytes / MB).toFixed(1).replace('.', ',');
    }

    function timeLeft(seconds) {
        if (seconds < 60) return 'остава по-малко от минута';
        var minutes = Math.ceil(seconds / 60);
        return 'остават около ' + minutes + ' мин.';
    }

    // The messages of the form the server sent back
    function reasons(html) {
        var doc = new DOMParser().parseFromString(html, 'text/html');
        var texts = [];
        doc.querySelectorAll('.validation-summary-errors li, .field-validation-error').forEach(function (e) {
            var text = e.textContent.trim();
            if (text && texts.indexOf(text) === -1) texts.push(text);
        });
        return texts;
    }

    function failure(xhr) {
        if (/\/Account\/Login/i.test(xhr.responseURL)) {
            return ['Влизането ви е изтекло. Влезте отново в друг раздел и натиснете бутона пак.'];
        }
        if (xhr.status === 413) return ['Сървърът отказа файла, защото е твърде голям.'];
        if (xhr.status === 200) {
            var found = reasons(xhr.responseText);
            if (found.length) return found;
        }
        return ['Файлът не беше записан (код ' + xhr.status + '). Опитайте отново.'];
    }

    var box = document.querySelector('[data-upload-progress]');
    var form = box && box.closest('form');
    if (!form) return;

    var error = form.querySelector('[data-upload-error]');
    var progress = box.querySelector('[role="progressbar"]');
    var bar = box.querySelector('.progress-bar');
    var status = box.querySelector('[data-upload-status]');
    var live = box.querySelector('[data-upload-live]');
    var cancel = box.querySelector('[data-upload-cancel]');
    var submit = form.querySelector('[type="submit"]');
    var current = null;

    function showPercent(percent) {
        progress.setAttribute('aria-valuenow', percent);
        bar.style.width = percent + '%';
        bar.textContent = percent >= 8 ? percent + '%' : '';
    }

    function finish(messages) {
        current = null;
        box.hidden = true;
        submit.disabled = false;
        if (!messages) return;
        error.textContent = '';
        messages.forEach(function (message) {
            var line = document.createElement('div');
            line.textContent = message;
            error.appendChild(line);
        });
        error.hidden = false;
        error.focus();
    }

    function send() {
        var xhr = current = new XMLHttpRequest();
        var started = Date.now();
        error.hidden = true;
        submit.disabled = true;
        cancel.hidden = false;
        box.hidden = false;
        box.scrollIntoView({ block: 'nearest' });
        showPercent(0);
        status.textContent = live.textContent = 'Файлът се изпраща…';

        xhr.upload.addEventListener('progress', function (e) {
            if (!e.lengthComputable || e.loaded >= e.total) return;
            var seconds = (Date.now() - started) / 1000;
            showPercent(Math.floor(e.loaded / e.total * 100));
            status.textContent = megabytes(e.loaded) + ' от ' + megabytes(e.total) + ' МБ' +
                (seconds >= 3 ? ', ' + timeLeft(seconds * (e.total - e.loaded) / e.loaded) : '');
        });
        // Everything is sent; the server now checks and stores the file
        xhr.upload.addEventListener('load', function () {
            showPercent(100);
            cancel.hidden = true;
            status.textContent = live.textContent = 'Файлът е изпратен. Сървърът го записва…';
        });
        xhr.addEventListener('load', function () {
            var target = null;
            if (xhr.status === 200 && /json/.test(xhr.getResponseHeader('Content-Type') || '')) {
                try { target = JSON.parse(xhr.responseText).url; } catch (e) { target = null; }
            }
            if (target) {
                current = null;
                location.assign(target);
                return;
            }
            finish(failure(xhr));
        });
        xhr.addEventListener('error', function () {
            finish(['Връзката прекъсна и файлът не беше изпратен. Опитайте отново.']);
        });
        xhr.addEventListener('abort', function () { finish(null); });

        xhr.open('POST', form.action);
        xhr.setRequestHeader('X-Requested-With', 'fetch');
        xhr.send(new FormData(form));
    }

    // On the document: after the checks of the form itself, which stop a wrong form
    document.addEventListener('submit', function (e) {
        if (e.target !== form || e.defaultPrevented) return;
        e.preventDefault();
        if (!current) send();
    });

    cancel.addEventListener('click', function () {
        if (current) current.abort();
    });

    window.addEventListener('beforeunload', function (e) {
        if (current) e.preventDefault();
    });

    window.addEventListener('pageshow', function (e) {
        if (e.persisted) finish(null);
    });
})();
