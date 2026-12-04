// The helpers of the Markdown editor: the toolbar, the formula dialog, the diagram templates and the
// graph dialog. A toolbar works on one or more CodeMirror editors (the one used last): the document
// editor of sl-markdown-editor.js starts it when it is ready (event "sl-markdown-editor-ready"); the
// question forms call window.SlMarkdownTools.attach (sl-question-editor.js). The dialogs are shared and
// work on the editor whose toolbar opened them. All text is put into the editor as plain Markdown:
// nothing here builds HTML from what the user typed (the previews use KaTeX and the server).
(function () {
    'use strict';

    var HOLE = '□';

    // The editor and the helpers the shared dialogs work on (set by the toolbar that opens them)
    var dialogTarget = { editor: null, insertBlock: null, preview: null };
    var formulaDialog = null;
    var graphDialog = null;

    // Starts a toolbar for the given editors; more can be added later with the returned add(editor).
    // options.preview(markdown, signal) renders Markdown on the server (the graph dialog's preview).
    function attach(toolbar, editors, options) {
        if (!toolbar) {
            return null;
        }
        options = options || {};

        // The editor the toolbar works on: the one that had the focus last
        var editor = editors[0] || null;

        // ---------- small editing helpers ----------

        // Wraps the selection ("**текст**"); without one, inserts a placeholder word and selects it
        function wrap(before, after, placeholder) {
            var selected = editor.getSelection();
            if (selected) {
                editor.replaceSelection(before + selected + after);
            } else {
                var from = editor.getCursor();
                editor.replaceSelection(before + placeholder + after);
                var start = { line: from.line, ch: from.ch + before.length };
                editor.setSelection(start, { line: start.line, ch: start.ch + placeholder.length });
            }
            editor.focus();
        }

        // Adds a prefix to every selected line, or removes it when all of them have it already
        function toggleLinePrefix(pattern, makePrefix) {
            var from = editor.getCursor('from').line;
            var to = editor.getCursor('to').line;
            var lines = [];
            for (var i = from; i <= to; i++) {
                lines.push(editor.getLine(i));
            }

            var all = lines.every(function (line) { return pattern.test(line); });
            editor.operation(function () {
                lines.forEach(function (line, index) {
                    var updated = all
                        ? line.replace(pattern, '')
                        : makePrefix(index) + line.replace(pattern, '');
                    editor.replaceRange(updated, { line: from + index, ch: 0 }, { line: from + index, ch: line.length });
                });
            });
            editor.focus();
        }

        // Puts a block (a table, a diagram, a graph) on lines of its own, with an empty line around it.
        // When a whole block is selected (editing it), it is replaced in place.
        function insertBlock(text, replaceSelection) {
            if (replaceSelection && editor.somethingSelected()) {
                editor.replaceSelection(text);
                editor.focus();
                return;
            }

            var cursor = editor.getCursor('to');
            var line = editor.getLine(cursor.line);
            var before = '';
            var position = cursor;

            if (line.trim()) {
                position = { line: cursor.line, ch: line.length };
                before = '\n\n';
            } else if (cursor.line > 0 && editor.getLine(cursor.line - 1).trim()) {
                before = '\n';
            }

            var nextLine = position.line + 1 <= editor.lastLine() ? editor.getLine(position.line + 1) : '';
            var after = nextLine.trim() ? '\n\n' : '\n';

            editor.replaceRange(before + text + after, position);
            var lines = (before + text).split('\n');
            editor.setCursor({ line: position.line + lines.length - 1, ch: lines[lines.length - 1].length });
            editor.focus();
        }

        // A block of code in a language ("" = without one). A selected block gets the new language; other
        // selected text becomes the block, on lines of its own; with nothing selected, a block is inserted
        // with the word "код" selected, ready to be typed over.
        function codeBlock(language) {
            var fence = '```' + language;
            var selected = editor.getSelection().replace(/\r\n/g, '\n');
            var existing = /^```[^\n`]*\n([\s\S]*?)\n?```$/.exec(selected);

            if (existing) {
                editor.replaceSelection(fence + '\n' + existing[1] + '\n```', 'around');
            } else if (selected) {
                var from = editor.getCursor('from');
                var to = editor.getCursor('to');
                var before = from.ch > 0 ? '\n\n' : '';
                var after = to.ch < editor.getLine(to.line).length ? '\n\n' : '';
                editor.replaceSelection(before + fence + '\n' + selected.replace(/\n+$/, '') + '\n```' + after);
            } else {
                insertBlock(fence + '\nкод\n```');
                var line = editor.getCursor().line - 1;
                editor.setSelection({ line: line, ch: 0 }, { line: line, ch: 3 });
            }
            editor.focus();
        }

        // ---------- toolbar ----------

        var actions = {
            heading: function () {
                toggleLinePrefix(/^#{1,6}\s+/, function () { return '## '; });
            },
            bold: function () { wrap('**', '**', 'удебелен текст'); },
            italic: function () { wrap('*', '*', 'курсив'); },
            quote: function () {
                toggleLinePrefix(/^>\s?/, function () { return '> '; });
            },
            bullets: function () {
                toggleLinePrefix(/^\s*[-*+]\s+/, function () { return '- '; });
            },
            numbers: function () {
                toggleLinePrefix(/^\s*\d+[.)]\s+/, function (index) { return (index + 1) + '. '; });
            },
            link: function () {
                var selected = editor.getSelection();
                var text = selected || 'текст на връзката';
                var from = editor.getCursor('from');
                editor.replaceSelection('[' + text + '](https://)');
                // The address is selected, ready to be pasted over
                var urlStart = from.ch + text.length + 3;
                editor.setSelection({ line: from.line, ch: urlStart }, { line: from.line, ch: urlStart + 8 });
                editor.focus();
            },
            table: function () {
                insertBlock('| Колона 1 | Колона 2 | Колона 3 |\n|---|---|---|\n| | | |\n| | | |');
            },
            // Code inside a line: `код`
            code: function () { wrap('`', '`', 'код'); },
            image: function () {
                if (imageInput) {
                    imageInput.click();
                }
            },
            formula: function () { openDialog(formulaDialog); },
            graph: function () { openDialog(graphDialog); }
        };

        function openDialog(dialog) {
            dialogTarget.editor = editor;
            dialogTarget.insertBlock = insertBlock;
            dialogTarget.preview = options.preview || null;
            dialog.open();
        }

        // ---------- pictures: the button, Ctrl+V and dropping a file into the text ----------

        var form = toolbar.closest('form');
        var imageInput = toolbar.querySelector('[data-md-image-input]');
        var status = form.querySelector('[data-markdown-status]') || document.createElement('span');
        var uploadUrl = form.dataset.imageUploadUrl;

        function imageFiles(list) {
            return Array.prototype.filter.call(list || [], function (file) {
                return /^image\//.test(file.type);
            });
        }

        // The alt text of a picture: its file name without the extension (and without characters
        // that would end the Markdown)
        function altText(name) {
            return (name || 'изображение').replace(/\.[^.]+$/, '').replace(/[\[\]\r\n]/g, ' ').trim() || 'изображение';
        }

        function upload(files, position) {
            if (!uploadUrl || !files.length) {
                return;
            }

            // The place is kept while the files are uploaded, even if the text around it changes; it moves
            // past each inserted picture, so several pictures keep their order
            var mark = editor.setBookmark(position || editor.getCursor(), { insertLeft: true });
            status.textContent = files.length > 1 ? 'Качват се ' + files.length + ' изображения…' : 'Качва се изображението…';

            files.reduce(function (chain, file) {
                return chain.then(function () {
                    var body = new FormData();
                    body.append('file', file);
                    body.append('__RequestVerificationToken', form.querySelector('input[name="__RequestVerificationToken"]').value);

                    return fetch(uploadUrl, { method: 'POST', body: body, credentials: 'same-origin' })
                        .then(function (response) {
                            return response.json().catch(function () { return {}; }).then(function (data) {
                                if (!response.ok || !data.url) {
                                    throw new Error(data.error || (response.status === 413
                                        ? 'Изображението е по-голямо от 2 МБ.'
                                        : 'Изображението не може да се качи.'));
                                }
                                return data;
                            });
                        })
                        .then(function (data) {
                            var at = mark.find() || editor.getCursor();
                            var before = at.ch > 0 && editor.getLine(at.line).charAt(at.ch - 1) !== ' ' ? ' ' : '';
                            editor.replaceRange(before + '![' + altText(file.name) + '](' + data.url + ')', at);
                        });
                });
            }, Promise.resolve()).then(function () {
                status.textContent = '';
                editor.focus();
            }).catch(function (error) {
                status.textContent = error.message;
            }).then(function () {
                mark.clear();
            });
        }

        if (imageInput) {
            imageInput.addEventListener('change', function () {
                upload(imageFiles(imageInput.files));
                imageInput.value = '';
            });
        }

        // A form without an upload address (a question) takes no pictures in the text
        function bindPictures(cm) {
            if (!uploadUrl) {
                return;
            }

            cm.on('paste', function (cm, event) {
                var files = imageFiles(event.clipboardData && event.clipboardData.files);
                if (files.length) {
                    event.preventDefault();
                    editor = cm;
                    upload(files);
                }
            });

            cm.on('drop', function (cm, event) {
                var files = imageFiles(event.dataTransfer && event.dataTransfer.files);
                if (files.length) {
                    event.preventDefault();
                    editor = cm;
                    upload(files, cm.coordsChar({ left: event.clientX, top: event.clientY }, 'window'));
                }
            });
        }

        toolbar.addEventListener('click', function (event) {
            var button = event.target.closest('[data-md-action]');
            if (button && actions[button.dataset.mdAction]) {
                actions[button.dataset.mdAction]();
                return;
            }

            var code = event.target.closest('[data-md-code]');
            if (code) {
                codeBlock(code.dataset.mdCode);
                return;
            }

            var diagram = event.target.closest('[data-md-diagram]');
            if (diagram && diagramTemplates[diagram.dataset.mdDiagram]) {
                insertBlock(diagramTemplates[diagram.dataset.mdDiagram]);
            }
        });

        var keys = {
            'Ctrl-B': actions.bold,
            'Cmd-B': actions.bold,
            'Ctrl-I': actions.italic,
            'Cmd-I': actions.italic,
            'Ctrl-K': actions.link,
            'Cmd-K': actions.link
        };

        function add(cm) {
            // The field used last: by the focus, or by the cursor (a click, a key, a picture marker put in)
            cm.on('focus', function () { editor = cm; });
            cm.on('cursorActivity', function () { editor = cm; });
            cm.addKeyMap(keys);
            bindPictures(cm);
            if (!editor) {
                editor = cm;
            }
        }

        // An editor taken away (the question form turns formatting off)
        function remove(cm) {
            if (editor === cm) {
                editor = editors.filter(function (e) { return e !== cm; })[0] || null;
            }
            editors = editors.filter(function (e) { return e !== cm; });
        }

        editors.forEach(add);

        // The toolbar does nothing without an editor
        toolbar.addEventListener('click', function (event) {
            if (!editor) {
                event.stopImmediatePropagation();
            }
        }, true);

        toolbar.hidden = false;
        if (editor) {
            editor.refresh();
        }

        // The space above the preview is as tall as the toolbar (one or two rows, depending on the width),
        // so the preview starts level with the text
        var spacer = document.querySelector('.sl-md-toolbar-spacer');
        if (spacer && window.ResizeObserver) {
            new ResizeObserver(function () {
                spacer.style.height = (toolbar.offsetHeight + parseFloat(getComputedStyle(toolbar).marginBottom || '0')) + 'px';
            }).observe(toolbar);
        }

        // ---------- diagram templates ----------

        var diagramTemplates = {
            flowchart: '```mermaid\nflowchart TD\n  A[Начало] --> B{Условие?}\n  B -->|да| C[Действие 1]\n  B -->|не| D[Действие 2]\n  C --> E[Край]\n  D --> E\n```',
            pie: '```mermaid\npie title Заглавие\n  "Първо" : 40\n  "Второ" : 35\n  "Трето" : 25\n```',
            bar: '```mermaid\nxychart-beta\n  title "Заглавие"\n  x-axis ["А", "Б", "В", "Г"]\n  y-axis "Стойност" 0 --> 100\n  bar [30, 55, 70, 45]\n```',
            line: '```mermaid\nxychart-beta\n  title "Заглавие"\n  x-axis ["Септ", "Окт", "Ноем", "Дек"]\n  y-axis "Стойност" 0 --> 10\n  line [3, 5, 4, 8]\n```',
            timeline: '```mermaid\ntimeline\n  title Заглавие\n  681 : Създаване на българската държава\n  864 : Покръстване\n  1185 : Въстание на Асен и Петър\n```',
            mindmap: '```mermaid\nmindmap\n  root((Тема))\n    Идея 1\n      Подробност\n    Идея 2\n    Идея 3\n```',
            sequence: '```mermaid\nsequenceDiagram\n  Ученик->>Учител: Въпрос\n  Учител-->>Ученик: Отговор\n```',
            // Geometric drawings (```geometry, drawn on the server like the graphs)
            geoTriangle: '```geometry\nзаглавие: Триъгълник ABC\nA = (0; 0)\nB = (6; 0)\nC = (2; 4)\nH = (2; 0)\nтриъгълник: ABC\nотсечка: CH h\nъгъл: BAC α\nъгъл: CHB\n```',
            geoCircle: '```geometry\nзаглавие: Вписан триъгълник\nO = (0; 0)\nA = (-3; 0)\nB = (3; 0)\nC = (1,8; 2,4)\nокръжност: O A\nтриъгълник: ABC\nотсечка: OC r\nъгъл: ACB\n```',
            geoQuadrilateral: '```geometry\nзаглавие: Успоредник ABCD\nA = (0; 0)\nB = (5; 0)\nC = (7; 3)\nD = (2; 3)\nчетириъгълник: ABCD\nотсечка: AC\nотсечка: BD\nъгъл: DAB α\n```',
            geoAxes: '```geometry\nзаглавие: Права през две точки\nA = (1; 1)\nB = (4; 3)\nправа: AB\nоси: да\n```'
        };

        // ---------- dialogs (one of each on the page) ----------

        formulaDialog = formulaDialog || createFormulaDialog(dialogTarget);
        graphDialog = graphDialog || createGraphDialog(dialogTarget);

        return {
            add: function (cm) {
                editors.push(cm);
                add(cm);
            },
            remove: remove,
            setActive: function (cm) { editor = cm; }
        };
    }

    // ===================================================================================
    // Formula: buttons that show the formula they insert, the source with □ for the blanks,
    // a live KaTeX preview; a selected $…$ or $$…$$ opens for editing.
    // ===================================================================================

    var formulaGroups = [
        {
            name: 'Основни',
            items: [
                ['\\frac{□}{□}', '\\frac{a}{b}', 'Дроб'],
                ['^{□}', 'x^{2}', 'Степен'],
                ['_{□}', 'x_{1}', 'Индекс'],
                ['\\sqrt{□}', '\\sqrt{x}', 'Корен'],
                ['\\sqrt[□]{□}', '\\sqrt[3]{x}', 'Корен n-ти'],
                ['\\left(□\\right)', '\\left(\\frac{a}{b}\\right)', 'Скоби по височината'],
                ['\\left|□\\right|', '|x|', 'Модул'],
                ['^{\\circ}', '30^{\\circ}', 'Градуси'],
                ['\\overline{□}', '\\overline{AB}', 'Отсечка'],
                ['\\vec{□}', '\\vec{a}', 'Вектор'],
                ['\\%', '\\%', 'Процент'],
                ['\\text{□}', '\\text{текст}', 'Текст във формулата']
            ]
        },
        {
            name: 'Знаци',
            items: ['+', '-', '\\pm', '\\cdot', '\\times', '\\div', '=', '\\neq', '<', '>', '\\leq', '\\geq',
                '\\approx', '\\equiv', '\\infty', '\\to', '\\Rightarrow', '\\Leftrightarrow', '\\in', '\\notin',
                '\\subset', '\\cup', '\\cap', '\\varnothing', '\\angle', '\\triangle', '\\perp', '\\parallel',
                '\\sim', '\\cong', '\\mathbb{N}', '\\mathbb{Z}', '\\mathbb{Q}', '\\mathbb{R}']
        },
        {
            name: 'Гръцки',
            items: ['\\alpha', '\\beta', '\\gamma', '\\delta', '\\varepsilon', '\\theta', '\\lambda', '\\mu',
                '\\pi', '\\rho', '\\sigma', '\\tau', '\\varphi', '\\omega', '\\Delta', '\\Sigma', '\\Omega']
        },
        {
            name: 'Функции',
            items: [
                ['\\sin □', '\\sin x', 'Синус'],
                ['\\cos □', '\\cos x', 'Косинус'],
                ['\\operatorname{tg} □', '\\operatorname{tg} x', 'Тангенс'],
                ['\\operatorname{cotg} □', '\\operatorname{cotg} x', 'Котангенс'],
                ['\\log_{□} □', '\\log_{2} x', 'Логаритъм'],
                ['\\lg □', '\\lg x', 'Десетичен логаритъм'],
                ['\\ln □', '\\ln x', 'Натурален логаритъм'],
                ['\\sum_{□}^{□}', '\\sum_{i=1}^{n}', 'Сума'],
                ['\\int_{□}^{□}', '\\int_{a}^{b}', 'Интеграл'],
                ['\\lim_{□ \\to □}', '\\lim_{x \\to 0}', 'Граница'],
                ['\\begin{cases} □ \\\\ □ \\end{cases}', '\\begin{cases} x+y=5 \\\\ x-y=1 \\end{cases}', 'Система'],
                ['\\begin{pmatrix} □ & □ \\\\ □ & □ \\end{pmatrix}', '\\begin{pmatrix} a & b \\\\ c & d \\end{pmatrix}', 'Матрица']
            ]
        },
        {
            name: 'Химия',
            items: [
                ['\\ce{□}', '\\ce{H2SO4}', 'Химична формула'],
                ['\\ce{□ -> □}', '\\ce{2H2 + O2 -> 2H2O}', 'Реакция'],
                ['\\ce{□ <=> □}', '\\ce{N2 + 3H2 <=> 2NH3}', 'Обратима реакция'],
                ['\\ce{□^{2+}}', '\\ce{Ca^{2+}}', 'Йон'],
                ['\\ce{□ ^}', '\\ce{CO2 ^}', 'Газ (отделя се)'],
                ['\\ce{□ v}', '\\ce{BaSO4 v}', 'Утайка']
            ]
        }
    ];

    function renderKatex(tex, element, display) {
        if (!window.katex) {
            element.textContent = tex;
            return true;
        }

        try {
            window.katex.render(tex, element, {
                displayMode: display, throwOnError: true, trust: false, strict: 'ignore', maxSize: 20, maxExpand: 1000
            });
            return true;
        } catch (e) {
            return false;
        }
    }

    function createFormulaDialog(target) {
        var modalElement = document.getElementById('md-formula-dialog');
        if (!modalElement || !window.bootstrap) {
            return { open: function () { } };
        }

        var modal = window.bootstrap.Modal.getOrCreateInstance(modalElement);
        var tabs = modalElement.querySelector('[data-formula-groups]');
        var buttons = modalElement.querySelector('[data-formula-buttons]');
        var source = modalElement.querySelector('[data-formula-source]');
        var preview = modalElement.querySelector('[data-formula-preview]');
        var error = modalElement.querySelector('[data-formula-error]');
        var modes = modalElement.querySelectorAll('[data-formula-mode]');
        var insertButton = modalElement.querySelector('[data-formula-insert]');
        var editing = false;

        function showGroup(index) {
            tabs.querySelectorAll('button').forEach(function (tab, i) {
                tab.classList.toggle('active', i === index);
                tab.setAttribute('aria-selected', i === index ? 'true' : 'false');
            });

            buttons.replaceChildren();
            formulaGroups[index].items.forEach(function (item) {
                var tex = Array.isArray(item) ? item[0] : item;
                var sample = Array.isArray(item) ? item[1] : item;
                var title = Array.isArray(item) ? item[2] : item.replace(/\\/g, '');

                var button = document.createElement('button');
                button.type = 'button';
                button.className = 'btn btn-outline-secondary btn-sm sl-formula-button';
                button.title = title;
                button.setAttribute('aria-label', title);
                button.dataset.tex = tex;
                var face = document.createElement('span');
                face.setAttribute('aria-hidden', 'true');
                // \displaystyle: a fraction on a button is as tall as in a formula on its own line
                renderKatex('\\displaystyle ' + sample, face, false);
                button.appendChild(face);
                buttons.appendChild(button);
            });
        }

        formulaGroups.forEach(function (group, index) {
            var item = document.createElement('li');
            item.className = 'nav-item';
            item.setAttribute('role', 'presentation');
            var tab = document.createElement('button');
            tab.type = 'button';
            tab.className = 'nav-link py-1 px-2';
            tab.setAttribute('role', 'tab');
            tab.textContent = group.name;
            tab.addEventListener('click', function () { showGroup(index); });
            item.appendChild(tab);
            tabs.appendChild(item);
        });

        // Selects the next □ after the cursor (or the first one); true when there was one
        function selectNextHole(from) {
            var text = source.value;
            var index = text.indexOf(HOLE, from);
            if (index < 0) {
                index = text.indexOf(HOLE);
            }
            if (index < 0) {
                return false;
            }
            source.setSelectionRange(index, index + 1);
            return true;
        }

        // Puts a template at the cursor; the selected text goes into its first □
        buttons.addEventListener('click', function (event) {
            var button = event.target.closest('[data-tex]');
            if (!button) {
                return;
            }

            var tex = button.dataset.tex;
            var startAt = source.selectionStart;
            var selected = source.value.slice(source.selectionStart, source.selectionEnd);
            if (selected && selected !== HOLE && tex.indexOf(HOLE) >= 0) {
                tex = tex.replace(HOLE, selected);
            }

            // A command followed by a letter needs a space: "\cdot x", not "\cdotx"
            var after = source.value.slice(source.selectionEnd);
            if (/[a-zA-Z]$/.test(tex) && /^[a-zA-Z]/.test(after)) {
                tex += ' ';
            }

            source.setRangeText(tex, source.selectionStart, source.selectionEnd, 'end');
            source.focus();
            if (!selectNextHole(startAt)) {
                source.setSelectionRange(startAt + tex.length, startAt + tex.length);
            }
            update();
        });

        source.addEventListener('keydown', function (event) {
            if (event.key === 'Tab' && !event.shiftKey && source.value.indexOf(HOLE) >= 0) {
                event.preventDefault();
                selectNextHole(source.selectionEnd);
            } else if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
                event.preventDefault();
                insert();
            }
        });

        function selectionIsWholeLines() {
            var from = target.editor.getCursor('from');
            var to = target.editor.getCursor('to');
            return !target.editor.getLine(from.line).slice(0, from.ch).trim()
                && !target.editor.getLine(to.line).slice(to.ch).trim();
        }

        function display() {
            return modalElement.querySelector('[data-formula-mode]:checked').value === 'display';
        }

        function update() {
            var tex = source.value.trim();
            error.textContent = '';
            if (!tex) {
                preview.textContent = '';
                return;
            }

            // The blanks are shown as boxes in the preview
            if (!renderKatex(tex.replace(/□/g, '\\square'), preview, display())) {
                preview.textContent = tex;
                error.textContent = 'Формулата не е довършена или има грешка (например липсва скоба).';
            }
        }

        source.addEventListener('input', update);
        modes.forEach(function (mode) { mode.addEventListener('change', update); });

        function insert() {
            var tex = source.value.trim();
            if (!tex) {
                source.focus();
                return;
            }
            if (tex.indexOf(HOLE) >= 0) {
                error.textContent = 'Попълнете празните места (□) — Tab отива на следващото.';
                selectNextHole(0);
                source.focus();
                return;
            }

            modal.hide();
            if (display() && editing && !selectionIsWholeLines()) {
                // A formula inside a sentence stays where it is, shown on a line of its own
                target.editor.replaceSelection('$$' + tex + '$$');
                target.editor.focus();
            } else if (display()) {
                target.insertBlock('$$\n' + tex + '\n$$', editing);
            } else {
                target.editor.replaceSelection('$' + tex + '$');
                target.editor.focus();
            }
        }

        insertButton.addEventListener('click', insert);

        modalElement.addEventListener('shown.bs.modal', function () {
            source.focus();
        });

        return {
            open: function () {
                // A selected formula opens for editing
                var selected = target.editor.getSelection().trim();
                var match = /^\$\$([\s\S]+)\$\$$/.exec(selected) || /^\$([^$]+)\$$/.exec(selected);
                editing = !!match;
                source.value = match ? match[1].trim() : '';
                modes[0].checked = !(match && selected.indexOf('$$') === 0);
                modes[1].checked = !modes[0].checked;
                insertButton.textContent = editing ? 'Запази' : 'Вмъкни';
                showGroup(0);
                update();
                modal.show();
            }
        };
    }

    // ===================================================================================
    // Graph: functions, range and points in fields; the preview is the server's drawing of the
    // ```graph block that will be inserted. A selected ```graph block opens for editing.
    // ===================================================================================

    function createGraphDialog(target) {
        var modalElement = document.getElementById('md-graph-dialog');
        if (!modalElement || !window.bootstrap) {
            return { open: function () { } };
        }

        var modal = window.bootstrap.Modal.getOrCreateInstance(modalElement);
        var caption = modalElement.querySelector('[data-graph-caption]');
        var functions = modalElement.querySelector('[data-graph-functions]');
        var points = modalElement.querySelector('[data-graph-points]');
        var xmin = modalElement.querySelector('[data-graph-xmin]');
        var xmax = modalElement.querySelector('[data-graph-xmax]');
        var ymin = modalElement.querySelector('[data-graph-ymin]');
        var ymax = modalElement.querySelector('[data-graph-ymax]');
        var preview = modalElement.querySelector('[data-graph-preview]');
        var insertButton = modalElement.querySelector('[data-graph-insert]');
        var functionTemplate = document.getElementById('md-graph-function-row');
        var pointTemplate = document.getElementById('md-graph-point-row');
        var names = ['f', 'g', 'h', 'p', 'q', 'r'];
        var maxFunctions = 6;
        var maxPoints = 20;
        var timer = 0;
        var request = 0;
        var editing = false;

        function renumber() {
            functions.querySelectorAll('[data-graph-function]').forEach(function (row, index) {
                row.querySelector('[data-graph-name]').textContent = names[index] + '(x) =';
            });
            modalElement.querySelector('[data-graph-add-function]').disabled =
                functions.children.length >= maxFunctions;
            modalElement.querySelector('[data-graph-add-point]').disabled =
                points.children.length >= maxPoints;
        }

        function addFunction(value) {
            var row = functionTemplate.content.firstElementChild.cloneNode(true);
            row.querySelector('input').value = value || '';
            functions.appendChild(row);
            renumber();
            return row.querySelector('input');
        }

        function addPoint(x, y, label) {
            var row = pointTemplate.content.firstElementChild.cloneNode(true);
            row.querySelector('[data-graph-px]').value = x || '';
            row.querySelector('[data-graph-py]').value = y || '';
            row.querySelector('[data-graph-plabel]').value = label || '';
            points.appendChild(row);
            renumber();
            return row.querySelector('[data-graph-px]');
        }

        modalElement.querySelector('[data-graph-add-function]').addEventListener('click', function () {
            addFunction('').focus();
        });
        modalElement.querySelector('[data-graph-add-point]').addEventListener('click', function () {
            addPoint().focus();
        });

        modalElement.addEventListener('click', function (event) {
            var remove = event.target.closest('[data-graph-remove]');
            if (remove) {
                remove.closest('[data-graph-function], [data-graph-point]').remove();
                if (!functions.children.length) {
                    addFunction('');
                }
                renumber();
                schedule();
            }
        });

        modalElement.addEventListener('input', schedule);

        function oneLine(text) {
            return (text || '').replace(/[\r\n]+/g, ' ').trim();
        }

        // The ```graph block of the fields (names follow the rows: f, g, h, …)
        function block() {
            var lines = [];
            var title = oneLine(caption.value);
            if (title) {
                lines.push('заглавие: ' + title);
            }

            functions.querySelectorAll('[data-graph-function]').forEach(function (row, index) {
                var formula = oneLine(row.querySelector('input').value).replace(/^(y|[a-z]\(x\))\s*=\s*/i, '');
                if (formula) {
                    lines.push((functions.children.length > 1 ? names[index] + '(x)' : 'y') + ' = ' + formula);
                }
            });

            points.querySelectorAll('[data-graph-point]').forEach(function (row) {
                var x = oneLine(row.querySelector('[data-graph-px]').value);
                var y = oneLine(row.querySelector('[data-graph-py]').value);
                var label = oneLine(row.querySelector('[data-graph-plabel]').value);
                if (x && y) {
                    lines.push('точка: (' + x + '; ' + y + ')' + (label ? ' ' + label : ''));
                }
            });

            var x1 = oneLine(xmin.value);
            var x2 = oneLine(xmax.value);
            if ((x1 || x2) && !(x1 === '-10' && x2 === '10')) {
                lines.push('x: ' + (x1 || '-10') + '..' + (x2 || '10'));
            }

            var y1 = oneLine(ymin.value);
            var y2 = oneLine(ymax.value);
            if (y1 && y2) {
                lines.push('y: ' + y1 + '..' + y2);
            }

            return '```graph\n' + lines.join('\n') + '\n```';
        }

        function hasContent() {
            return /\n(y|[a-z]\(x\)|точка)/.test(block());
        }

        function schedule() {
            clearTimeout(timer);
            timer = setTimeout(render, 400);
        }

        function render() {
            if (!hasContent()) {
                var hint = document.createElement('p');
                hint.className = 'text-body-secondary mb-0';
                hint.textContent = 'Напишете функция — графиката ще се появи тук.';
                preview.replaceChildren(hint);
                return;
            }

            var id = ++request;
            var preview$ = target.preview;
            if (!preview$) {
                return;
            }

            preview$(block()).then(function (html) {
                if (id === request) {
                    // The server's sanitized drawing (or its error box)
                    preview.innerHTML = html;
                }
            }).catch(function () {
                if (id === request) {
                    preview.textContent = 'Прегледът не може да се обнови.';
                }
            });
        }

        // Fills the fields from a ```graph block (editing it)
        function load(text) {
            caption.value = '';
            xmin.value = '-10';
            xmax.value = '10';
            ymin.value = '';
            ymax.value = '';
            functions.replaceChildren();
            points.replaceChildren();

            text.split('\n').slice(1, -1).forEach(function (raw) {
                var line = raw.trim();
                var m;
                if ((m = /^(?:заглавие|title)\s*:\s*(.*)$/i.exec(line))) {
                    caption.value = m[1];
                } else if ((m = /^(?:точка|point)\s*:\s*\((.*)\)\s*(.*)$/i.exec(line))) {
                    var parts = m[1].split(m[1].indexOf(';') >= 0 ? ';' : ',');
                    addPoint((parts[0] || '').trim(), (parts[1] || '').trim(), m[2]);
                } else if ((m = /^x\s*:\s*(.+?)\s*(?:\.\.\.?|…)\s*(.+)$/.exec(line))) {
                    xmin.value = m[1];
                    xmax.value = m[2];
                } else if ((m = /^y\s*:\s*(.+?)\s*(?:\.\.\.?|…)\s*(.+)$/.exec(line))) {
                    ymin.value = m[1];
                    ymax.value = m[2];
                } else if ((m = /^(?:y|[a-zA-Z]\w*\s*\(\s*x\s*\))\s*=\s*(.+)$/.exec(line))) {
                    addFunction(m[1]);
                }
            });

            if (!functions.children.length) {
                addFunction('');
            }
            renumber();
        }

        insertButton.addEventListener('click', function () {
            if (!hasContent()) {
                functions.querySelector('input').focus();
                return;
            }
            modal.hide();
            target.insertBlock(block(), editing);
        });

        modalElement.addEventListener('shown.bs.modal', function () {
            var first = functions.querySelector('input');
            if (first) {
                first.focus();
            }
        });

        return {
            open: function () {
                var selected = target.editor.getSelection().trim();
                editing = /^```graph\n[\s\S]*\n```$/.test(selected);
                load(editing ? selected : '```graph\n```');
                insertButton.textContent = editing ? 'Запази' : 'Вмъкни';
                preview.replaceChildren();
                render();
                modal.show();
            }
        };
    }

    // ---------- start ----------

    window.SlMarkdownTools = { attach: attach };

    // The document editor ("Нов документ", "Редактирай текста")
    function startDocument(editor) {
        attach(document.querySelector('[data-markdown-toolbar]'), [editor], {
            preview: window.SlMarkdownEditor && window.SlMarkdownEditor.preview
        });
    }

    if (window.SlMarkdownEditor && window.SlMarkdownEditor.editor) {
        startDocument(window.SlMarkdownEditor.editor);
    } else {
        document.addEventListener('sl-markdown-editor-ready', function (event) {
            startDocument(event.detail.editor);
        }, { once: true });
    }
})();
