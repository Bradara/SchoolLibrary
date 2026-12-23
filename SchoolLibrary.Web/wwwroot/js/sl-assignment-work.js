// A student's work on an assignment: the text is saved on the server a moment after each change, and the files are
// uploaded as soon as they are chosen, one by one. Photos are made smaller first; drawing them again also drops what
// a phone writes inside them (the place where the photo was taken). Without JavaScript the buttons send the form.
(function () {
    'use strict';

    var form = document.querySelector('form[data-assignment-work]');
    if (!form || !window.fetch || !window.FormData) {
        return;
    }

    var SAVE_DELAY = 1500;
    var RETRY_DELAY = 15000;
    var MAX_SIDE = 2200;
    var KEEP_PNG_BYTES = 2 * 1024 * 1024;

    var textarea = form.querySelector('textarea[name="Content"]');
    var status = form.querySelector('[data-work-status]');
    var filesBox = form.querySelector('[data-work-files]');
    var filesStatus = form.querySelector('[data-files-status]');
    var fileInput = form.querySelector('input[type="file"][name="files"]');
    var addButton = form.querySelector('[data-add-files]');
    var saveButton = form.querySelector('[data-save-work]');
    var submitButton = form.querySelector('[data-submit-work]');

    var timer = 0;
    var saving = null;      // the request on its way
    var changed = false;
    var stopped = false;    // handed in, or refused for good
    var uploading = false;

    function show(node, text, failed) {
        if (node) {
            node.textContent = text;
            node.classList.toggle('text-danger', !!failed);
            node.classList.toggle('text-body-secondary', !failed);
        }
    }

    function fields() {
        var body = new FormData();
        ['__RequestVerificationToken', 'seen'].forEach(function (name) {
            body.append(name, form.querySelector('input[name="' + name + '"]').value);
        });
        return body;
    }

    function post(url, body, leaving) {
        return fetch(url, {
            method: 'POST',
            body: body,
            credentials: 'same-origin',
            keepalive: !!leaving,
            headers: { 'X-Requested-With': 'fetch' }
        });
    }

    function time() {
        return new Date().toLocaleTimeString('bg-BG', { hour: '2-digit', minute: '2-digit' });
    }

    // ---------- the text ----------

    function save() {
        clearTimeout(timer);
        if (stopped || !textarea || !changed) {
            return saving || Promise.resolve();
        }
        if (saving) {
            return saving.then(save);
        }

        changed = false;
        var body = fields();
        body.append('content', textarea.value);
        show(status, 'Записва се…');
        saving = post(form.dataset.saveUrl, body).then(function (response) {
            if (response.ok && !response.redirected) {
                show(status, 'Черновата е запазена в ' + time() + '.');
                return;
            }
            if (response.status === 429 || response.status >= 500) {
                // Too many requests, or the site is restarting: the text is still here, so it is sent again
                changed = true;
                show(status, 'Черновата още не е запазена — ще опитаме пак след малко.', true);
                timer = setTimeout(save, RETRY_DELAY);
                return;
            }
            // Handed in elsewhere, closed, signed out: trying again would not help
            stopped = true;
            changed = true;
            return response.json().catch(function () { return {}; }).then(function (data) {
                show(status, (data.error || 'Черновата не може да се запази.') + ' Копирайте текста, ако ви трябва, и презаредете страницата.', true);
            });
        }, function () {
            changed = true;
            show(status, 'Няма връзка — черновата ще се запази, когато се върне.', true);
            timer = setTimeout(save, RETRY_DELAY);
        }).then(function () {
            saving = null;
        });
        return saving;
    }

    function textChanged() {
        changed = true;
        clearTimeout(timer);
        timer = setTimeout(save, SAVE_DELAY);
    }

    if (textarea) {
        textarea.addEventListener('input', textChanged);
        document.addEventListener('sl-markdown-editor-ready', function (event) {
            // The editor copies its text into the field on every change, before this
            event.detail.editor.on('change', textChanged);
        });
    }

    // Leaving: nobody waits for the reply; a text over the browser's limit for this (64 KB) is not sent
    function leave() {
        if (changed && !stopped && textarea) {
            changed = false;
            var body = fields();
            body.append('content', textarea.value);
            post(form.dataset.saveUrl, body, true).catch(function () { changed = true; });
        }
    }

    document.addEventListener('visibilitychange', function () {
        if (document.visibilityState === 'hidden') {
            leave();
        }
    });
    window.addEventListener('pagehide', leave);
    window.addEventListener('beforeunload', function (event) {
        if (uploading) {
            event.preventDefault();
            event.returnValue = '';
        }
    });

    // ---------- the files ----------

    // A smaller JPEG of the photo; the file itself when the browser cannot read it (the server then says why)
    function prepare(file) {
        var isPhoto = file.type === 'image/jpeg' || file.type === 'image/webp'
            || (file.type === 'image/png' && file.size > KEEP_PNG_BYTES);
        if (!isPhoto || !window.createImageBitmap) {
            return Promise.resolve(file);
        }

        return createImageBitmap(file, { imageOrientation: 'from-image' }).then(function (bitmap) {
            var scale = Math.min(1, MAX_SIDE / Math.max(bitmap.width, bitmap.height));
            var canvas = document.createElement('canvas');
            canvas.width = Math.max(1, Math.round(bitmap.width * scale));
            canvas.height = Math.max(1, Math.round(bitmap.height * scale));
            var context = canvas.getContext('2d');
            context.fillStyle = '#fff';
            context.fillRect(0, 0, canvas.width, canvas.height);
            context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
            bitmap.close();
            return new Promise(function (resolve) {
                canvas.toBlob(function (blob) {
                    resolve(blob ? new File([blob], file.name, { type: 'image/jpeg' }) : file);
                }, 'image/jpeg', 0.85);
            });
        }).catch(function () {
            return file;
        });
    }

    function busy(on) {
        uploading = on;
        [fileInput, addButton, submitButton].forEach(function (node) {
            if (node) {
                node.disabled = on;
            }
        });
        filesBox.querySelectorAll('button').forEach(function (button) { button.disabled = on; });
    }

    // Shows the list of files the server answers with. Resolves to whether everything was accepted
    function showFiles(response) {
        if (!response.ok || response.redirected) {
            throw new Error(response.status === 413 ? 'Файлът е твърде голям.'
                : response.status === 429 ? 'Твърде много качвания наведнъж. Опитайте отново след минута.'
                : 'Файлът не може да се качи. Презаредете страницата и опитайте отново.');
        }
        return response.text().then(function (html) {
            // Rendered by the server; names are encoded there
            filesBox.innerHTML = html;
            return !filesBox.querySelector('[role="alert"]');
        });
    }

    function failed(error) {
        show(filesStatus, error instanceof TypeError ? 'Няма връзка. Опитайте отново.' : error.message, true);
    }

    function upload(files) {
        if (!files.length || uploading) {
            return;
        }

        busy(true);
        var done = 0;
        files.reduce(function (chain, file) {
            return chain.then(function (goOn) {
                if (!goOn) {
                    return false;
                }
                show(filesStatus, 'Качва се ' + (++done) + ' от ' + files.length + '…');
                return prepare(file).then(function (ready) {
                    var body = fields();
                    body.append('files', ready, file.name);
                    return post(form.dataset.filesUrl, body);
                }).then(showFiles);
            });
        }, Promise.resolve(true)).then(function (all) {
            show(filesStatus, all ? 'Файловете са качени.' : '');
        }).catch(failed).then(function () {
            fileInput.value = '';
            busy(false);
        });
    }

    if (fileInput && filesBox) {
        addButton.hidden = true;
        fileInput.addEventListener('change', function () {
            upload(Array.prototype.slice.call(fileInput.files));
        });

        filesBox.addEventListener('click', function (event) {
            var button = event.target.closest('[data-remove-file]');
            if (!button) {
                return;
            }
            event.preventDefault();
            var url = button.formAction;
            busy(true);
            show(filesStatus, '');
            post(url, fields()).then(showFiles).catch(failed).then(function () { busy(false); });
        });
    }

    // ---------- the buttons ----------

    if (saveButton) {
        saveButton.addEventListener('click', function (event) {
            event.preventDefault();
            changed = true;
            save();
        });
    }

    // A save on its way could arrive after the work was handed in, so it is waited for
    form.addEventListener('submit', function (event) {
        clearTimeout(timer);
        if (uploading) {
            event.preventDefault();
            return;
        }
        if (saving) {
            event.preventDefault();
            var waiting = saving;
            changed = false;
            submitButton.disabled = true;
            waiting.then(function () {
                stopped = true;
                form.submit();
            });
            return;
        }
        stopped = true;
        submitButton.disabled = true;
    });

    // Back from the next page with the browser's button: the page works again
    window.addEventListener('pageshow', function (event) {
        if (event.persisted) {
            window.location.reload();
        }
    });
})();
