// The Markdown editor of "Нов документ": CodeMirror with Markdown colouring on the left, a live preview
// on the right. The preview is rendered by the server (POST PreviewMarkdown: the same renderer and
// sanitizer as the document page), then formulas and diagrams are drawn in the browser. The text is
// also kept as a draft in localStorage, so a closed tab does not lose it.
// Without JavaScript the plain textarea still works; the document is saved by the form.
(function () {
    'use strict';

    var form = document.querySelector('form[data-markdown-editor-form]');
    if (!form) {
        return;
    }

    var textarea = form.querySelector('textarea[data-markdown-editor]');
    var preview = form.querySelector('[data-markdown-preview]');
    var placeholder = preview.querySelector('[data-markdown-placeholder]');
    var status = form.querySelector('[data-markdown-status]');
    var count = form.querySelector('[data-markdown-count]');
    var draftNote = form.querySelector('[data-markdown-draft-note]');
    var tokenInput = form.querySelector('input[name="__RequestVerificationToken"]');
    var lib = form.dataset.codemirrorLib;
    var draftKey = form.dataset.draftKey;
    var limit = Number(textarea.getAttribute('maxlength')) || 200000;

    var editor = null;
    var previewTimer = 0;
    var draftTimer = 0;
    var request = 0;
    var controller = null;
    var lastPreviewed = null;
    var dirty = false;
    var submitting = false;

    var numberFormat = new Intl.NumberFormat('bg-BG');

    function text() {
        return editor ? editor.getValue() : textarea.value;
    }

    // ---------- draft ----------

    // A form without data-draft-key keeps its draft elsewhere (a student's work is saved on the server)
    function readDraft() {
        if (!draftKey) {
            return null;
        }
        try {
            return localStorage.getItem(draftKey);
        } catch (e) {
            return null;
        }
    }

    function writeDraft(value) {
        if (!draftKey) {
            return;
        }
        try {
            if (value) {
                localStorage.setItem(draftKey, value);
            } else {
                localStorage.removeItem(draftKey);
            }
        } catch (e) {
            // a full or blocked storage only loses the draft
        }
    }

    // ---------- preview ----------

    function showPlaceholder() {
        preview.replaceChildren(placeholder);
    }

    function updateCount() {
        var length = text().length;
        count.textContent = numberFormat.format(length) + ' / ' + numberFormat.format(limit) + ' знака';
        count.classList.toggle('text-danger', length > limit * 0.95);
    }

    // The server renders and sanitizes the Markdown (also used by the graph dialog of sl-markdown-tools.js)
    function fetchPreview(value, signal) {
        var body = new FormData();
        body.append('markdown', value);
        body.append('__RequestVerificationToken', tokenInput.value);

        return fetch(form.dataset.previewUrl, {
            method: 'POST',
            body: body,
            credentials: 'same-origin',
            signal: signal
        }).then(function (response) {
            if (!response.ok) {
                throw new Error(String(response.status));
            }
            return response.text();
        });
    }

    function renderPreview() {
        var value = text();
        if (value === lastPreviewed) {
            return;
        }

        lastPreviewed = value;
        if (!value.trim()) {
            showPlaceholder();
            status.textContent = '';
            return;
        }

        var id = ++request;
        if (controller) {
            controller.abort();
        }
        controller = window.AbortController ? new AbortController() : null;

        status.textContent = 'Прегледът се обновява…';

        fetchPreview(value, controller ? controller.signal : undefined).then(function (html) {
            if (id !== request) {
                return;
            }

            // The HTML comes from the server's sanitizer
            preview.innerHTML = html;
            if (window.SlMarkdownMath) {
                window.SlMarkdownMath.render(preview);
            }
            if (window.SlMarkdownDiagrams) {
                window.SlMarkdownDiagrams.render(preview);
            }
            syncScroll();
            // Diagrams are drawn a moment later and change the height
            setTimeout(syncScroll, 800);
            status.textContent = '';
        }).catch(function (error) {
            if (id === request && (!error || error.name !== 'AbortError')) {
                status.textContent = 'Прегледът не може да се обнови. Текстът не е загубен — запазете документа.';
                lastPreviewed = null;
            }
        });
    }

    // The preview follows the text: scrolled to the same share of its height as the editor
    function syncScroll() {
        if (!editor) {
            return;
        }
        var info = editor.getScrollInfo();
        var ratio = info.height > info.clientHeight ? info.top / (info.height - info.clientHeight) : 0;
        // Typing at the very end shows the end of the preview
        if (editor.hasFocus() && editor.getCursor().line >= editor.lastLine() - 1) {
            ratio = 1;
        }
        preview.scrollTop = ratio * (preview.scrollHeight - preview.clientHeight);
    }

    function changed() {
        dirty = true;
        updateCount();
        clearTimeout(previewTimer);
        previewTimer = setTimeout(renderPreview, 500);
        clearTimeout(draftTimer);
        draftTimer = setTimeout(function () { writeDraft(text()); }, 1000);
    }

    // ---------- editor ----------

    function loadCss(href) {
        var link = document.createElement('link');
        link.rel = 'stylesheet';
        link.href = lib + href;
        document.head.appendChild(link);
    }

    function loadScript(src) {
        return new Promise(function (resolve, reject) {
            var node = document.createElement('script');
            node.src = lib + src;
            node.onload = resolve;
            node.onerror = reject;
            document.head.appendChild(node);
        });
    }

    function isDark() {
        return document.documentElement.getAttribute('data-bs-theme') === 'dark';
    }

    function createEditor() {
        editor = window.CodeMirror.fromTextArea(textarea, {
            mode: { name: 'markdown', fencedCodeBlockHighlighting: false },
            lineWrapping: true,
            lineNumbers: false,
            indentUnit: 2,
            tabSize: 2,
            theme: isDark() ? 'dracula' : 'default',
            spellcheck: true,
            inputStyle: 'contenteditable',
            extraKeys: {
                Enter: 'newlineAndIndentContinueMarkdownList',
                // Tab is left to the browser (moves to the next field), so keyboard users are not
                // trapped inside the editor; lists are indented with the toolbar or spaces
                Tab: false,
                'Shift-Tab': false
            },
            screenReaderLabel: 'Текст на документа'
        });
        editor.getWrapperElement().classList.add('sl-md-codemirror', 'form-control', 'p-0');

        editor.on('change', function () {
            editor.save();
            changed();
        });
        editor.on('scroll', syncScroll);

        // The textarea's maxlength does not apply to CodeMirror
        editor.on('beforeChange', function (cm, change) {
            if (change.origin === 'setValue' || !change.update) {
                return;
            }
            var removed = cm.indexFromPos(change.to) - cm.indexFromPos(change.from);
            var added = change.text.join('\n').length;
            if (cm.getValue().length - removed + added > limit) {
                change.cancel();
                status.textContent = 'Достигнат е най-големият размер на документа.';
            }
        });

        new MutationObserver(function () {
            editor.setOption('theme', isDark() ? 'dracula' : 'default');
        }).observe(document.documentElement, { attributes: true, attributeFilter: ['data-bs-theme'] });

        window.SlMarkdownEditor = { editor: editor, preview: fetchPreview };
        document.dispatchEvent(new CustomEvent('sl-markdown-editor-ready', { detail: { editor: editor } }));
    }

    function startEditor() {
        loadCss('codemirror.min.css');
        loadCss('theme/dracula.min.css');

        var core = window.CodeMirror ? Promise.resolve() : loadScript('codemirror.min.js');
        core.then(function () {
            return Promise.all([loadScript('mode/markdown.js'), loadScript('addon/continuelist.js')]);
        }).then(createEditor).catch(function () {
            // Without CodeMirror the textarea works on its own
            textarea.addEventListener('input', changed);
        });
    }

    // ---------- start ----------

    function setText(value) {
        if (editor) {
            editor.setValue(value);
        } else {
            textarea.value = value;
            changed();
        }
    }

    var draft = readDraft();
    var draftOffer = form.querySelector('[data-markdown-draft-offer]');

    if (form.dataset.draftMode === 'offer') {
        // An existing document: its saved text is shown; a different unsaved draft may be older than it,
        // so it is only offered
        if (draft && draft.replace(/\r\n/g, '\n') !== textarea.value.replace(/\r\n/g, '\n')) {
            draftOffer.hidden = false;
        } else if (draft) {
            writeDraft(null);
        }

        form.querySelector('[data-markdown-draft-restore]').addEventListener('click', function () {
            setText(draft);
            draftOffer.hidden = true;
        });

        form.querySelector('[data-markdown-draft-discard]').addEventListener('click', function () {
            writeDraft(null);
            draftOffer.hidden = true;
        });
    } else if (draft && !textarea.value.trim()) {
        // A new document: a draft from an earlier visit comes back when the form is empty (not after a
        // refused save, which shows the text that was sent)
        textarea.value = draft;
        draftNote.hidden = false;
    }

    form.querySelector('[data-markdown-draft-clear]').addEventListener('click', function () {
        writeDraft(null);
        if (editor) {
            editor.setValue('');
        } else {
            textarea.value = '';
        }
        draftNote.hidden = true;
        dirty = false;
        lastPreviewed = null;
        updateCount();
        showPlaceholder();
    });

    form.addEventListener('submit', function (event) {
        if (editor) {
            editor.save();
        }

        // After a successful save the document is on the server, after a refused one the form comes
        // back with the same text, so the draft goes now (before the page starts to unload). When the
        // client-side validation stops the form, the draft and the warning come back.
        submitting = true;
        writeDraft(null);
        setTimeout(function () {
            if (event.defaultPrevented) {
                submitting = false;
                writeDraft(text());
            }
        }, 0);
    });

    window.addEventListener('beforeunload', function (event) {
        if (dirty && !submitting && draftKey) {
            writeDraft(text());
            event.preventDefault();
            event.returnValue = '';
        }
    });

    updateCount();
    renderPreview();
    startEditor();
})();
