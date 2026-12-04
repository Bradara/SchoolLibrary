// Formatting of a question's text with Markdown (the question forms of the bank and of a quiz).
// The switch "Форматиране" sends TextFormat=Markdown with the form. When it is on, the question text and
// the task of a code question become CodeMirror editors that share the toolbar of the document editor
// (sl-markdown-tools.js: it works on the field used last), and each field gets a preview under it,
// rendered by the server (POST Resources/PreviewMarkdown: the same renderer and sanitizer as the quiz
// pages). Turning it off gives back the plain fields with the text as written.
// Without JavaScript the switch and the plain fields still work.
(function () {
    'use strict';

    var boxes = document.querySelectorAll('form.question-form [data-question-format]');
    if (!boxes.length) {
        return;
    }

    var codeMirrorPromise = null;

    function isDark() {
        return document.documentElement.getAttribute('data-bs-theme') === 'dark';
    }

    function loadCodeMirror(lib) {
        if (codeMirrorPromise) {
            return codeMirrorPromise;
        }

        function css(href) {
            var link = document.createElement('link');
            link.rel = 'stylesheet';
            link.href = lib + href;
            document.head.appendChild(link);
        }

        function script(src) {
            return new Promise(function (resolve, reject) {
                var node = document.createElement('script');
                node.src = lib + src;
                node.onload = resolve;
                node.onerror = reject;
                document.head.appendChild(node);
            });
        }

        // The code editor of the form (sl-code-editor.js) may be loading CodeMirror already: it is not
        // loaded twice, or the second copy would replace the first under the editors made with it
        function core() {
            if (window.CodeMirror) {
                return Promise.resolve();
            }
            var loading = document.querySelector('script[src$="codemirror.min.js"]');
            if (loading) {
                return new Promise(function (resolve, reject) {
                    loading.addEventListener('load', resolve);
                    loading.addEventListener('error', reject);
                });
            }
            return script('codemirror.min.js');
        }

        css('codemirror.min.css');
        css('theme/dracula.min.css');
        codeMirrorPromise = core().then(function () {
            return Promise.all([script('mode/markdown.js'), script('addon/continuelist.js')]);
        });
        return codeMirrorPromise;
    }

    function setup(box) {
        var form = box.closest('form');
        var toggle = box.querySelector('[data-question-format-toggle]');
        var tools = box.querySelector('[data-question-format-tools]');
        var toolbar = tools.querySelector('[data-markdown-toolbar]');
        var status = tools.querySelector('[data-markdown-status]');
        var lib = box.dataset.codemirrorLib;
        var previewUrl = box.dataset.previewUrl;
        var token = form.querySelector('input[name="__RequestVerificationToken"]');

        // Pictures of a question are added on its edit page (the panel "Изображения", [[img:N]])
        toolbar.querySelectorAll('[data-md-action="image"], [data-md-image-input]').forEach(function (node) {
            node.remove();
        });

        var fields = [
            { textarea: form.querySelector('textarea[name="Text"]'), label: 'Текст на въпроса', css: 'qt-not-code' },
            { textarea: form.querySelector('textarea[name="Statement"]'), label: 'Условие на задачата', css: 'qt-code' }
        ].filter(function (field) { return field.textarea; });

        var toolsApi = null;
        var on = false;

        function fetchPreview(markdown, signal) {
            var body = new FormData();
            body.append('markdown', markdown);
            body.append('__RequestVerificationToken', token ? token.value : '');
            return fetch(previewUrl, { method: 'POST', body: body, credentials: 'same-origin', signal: signal })
                .then(function (response) {
                    if (!response.ok) {
                        throw new Error(String(response.status));
                    }
                    return response.text();
                });
        }

        function renderPreview(field) {
            var value = field.cm ? field.cm.getValue() : field.textarea.value;
            if (value === field.previewed) {
                return;
            }
            field.previewed = value;

            if (!value.trim()) {
                field.preview.replaceChildren();
                field.preview.hidden = true;
                return;
            }

            var id = field.request = (field.request || 0) + 1;
            if (field.controller) {
                field.controller.abort();
            }
            field.controller = window.AbortController ? new AbortController() : null;

            fetchPreview(value, field.controller ? field.controller.signal : undefined).then(function (html) {
                if (id !== field.request) {
                    return;
                }
                // The HTML comes from the server's sanitizer
                field.preview.innerHTML = html;
                field.preview.hidden = false;
                if (window.SlMarkdownMath) {
                    window.SlMarkdownMath.render(field.preview);
                }
                if (window.SlMarkdownDiagrams) {
                    window.SlMarkdownDiagrams.render(field.preview);
                }
                status.textContent = '';
            }).catch(function (error) {
                if (id === field.request && (!error || error.name !== 'AbortError')) {
                    status.textContent = 'Прегледът не може да се обнови. Текстът не е загубен.';
                    field.previewed = null;
                }
            });
        }

        function previewBox(field) {
            if (!field.preview) {
                var wrapper = document.createElement('div');
                wrapper.className = 'sl-question-preview-box mt-1 mb-2 ' + field.css;
                var title = document.createElement('div');
                title.className = 'small text-body-secondary mb-1';
                title.textContent = 'Преглед: ' + field.label.toLowerCase();
                field.preview = document.createElement('div');
                field.preview.className = 'sl-markdown sl-question-md sl-question-preview border rounded p-2';
                field.preview.setAttribute('aria-live', 'polite');
                field.preview.hidden = true;
                wrapper.append(title, field.preview);
                field.previewBox = wrapper;
            }
            return field.previewBox;
        }

        function createEditor(field) {
            var textarea = field.textarea;
            var limit = Number(textarea.getAttribute('maxlength')) || 4000;
            // A hidden required field would stop the form without showing why; the server still checks it
            field.required = textarea.required;
            textarea.required = false;
            var cm = window.CodeMirror.fromTextArea(textarea, {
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
                    // Tab moves to the next field, so keyboard users are not trapped in the editor
                    Tab: false,
                    'Shift-Tab': false
                },
                screenReaderLabel: field.label
            });
            cm.getWrapperElement().classList.add('sl-md-codemirror', 'sl-question-codemirror', 'form-control', 'p-0');

            // The textarea's maxlength does not apply to CodeMirror
            cm.on('beforeChange', function (editor, change) {
                if (change.origin === 'setValue' || !change.update) {
                    return;
                }
                var removed = editor.indexFromPos(change.to) - editor.indexFromPos(change.from);
                var added = change.text.join('\n').length;
                if (editor.getValue().length - removed + added > limit) {
                    change.cancel();
                    status.textContent = 'Достигнат е най-големият размер на текста.';
                }
            });

            cm.on('change', function () {
                cm.save();
                clearTimeout(field.timer);
                field.timer = setTimeout(function () { renderPreview(field); }, 500);
            });

            // "Вмъкни в текста" (sl-question-images.js) knows the field it works on by its focus
            cm.on('focus', function () {
                textarea.dispatchEvent(new Event('focus'));
            });
            textarea.slMarkdownEditor = cm;

            cm.getWrapperElement().after(previewBox(field));
            field.cm = cm;
            return cm;
        }

        function turnOn() {
            loadCodeMirror(lib).then(function () {
                if (!on) {
                    return;
                }
                var editors = fields.filter(function (field) { return !field.cm; }).map(createEditor);
                if (!toolsApi) {
                    toolsApi = window.SlMarkdownTools.attach(toolbar, editors, { preview: fetchPreview });
                } else {
                    editors.forEach(toolsApi.add);
                }
                fields.forEach(function (field) {
                    field.previewed = null;
                    renderPreview(field);
                });
            }).catch(function () {
                status.textContent = 'Редакторът не може да се зареди. Можете да пишете Markdown и в обикновеното поле.';
            });
        }

        function turnOff() {
            fields.forEach(function (field) {
                if (!field.cm) {
                    return;
                }
                if (toolsApi) {
                    toolsApi.remove(field.cm);
                }
                field.cm.toTextArea();
                field.textarea.required = field.required;
                delete field.textarea.slMarkdownEditor;
                field.cm = null;
                if (field.previewBox) {
                    field.previewBox.remove();
                }
            });
        }

        function apply() {
            on = toggle.checked;
            tools.hidden = !on;
            if (on) {
                turnOn();
            } else {
                turnOff();
            }
        }

        toggle.addEventListener('change', apply);

        // The task of a code question is shown only for that type: its editor is drawn again when it appears
        form.querySelectorAll('input[name="Type"]').forEach(function (radio) {
            radio.addEventListener('change', function () {
                fields.forEach(function (field) {
                    if (field.cm) {
                        field.cm.refresh();
                    }
                });
            });
        });

        new MutationObserver(function () {
            fields.forEach(function (field) {
                if (field.cm) {
                    field.cm.setOption('theme', isDark() ? 'dracula' : 'default');
                }
            });
        }).observe(document.documentElement, { attributes: true, attributeFilter: ['data-bs-theme'] });

        form.addEventListener('submit', function () {
            fields.forEach(function (field) {
                if (field.cm) {
                    field.cm.save();
                }
            });
        });

        if (toggle.checked) {
            apply();
        }
    }

    boxes.forEach(setup);
})();
