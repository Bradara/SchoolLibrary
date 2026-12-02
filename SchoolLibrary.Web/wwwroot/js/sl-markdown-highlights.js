// Highlights and notes in a Markdown document (on top of sl-markdown-reader.js).
// Selecting text shows four colors and "Бележка"; clicking highlighted text shows the same with "Премахни".
// A highlight is kept as a quote, so it is found again after the document is edited:
//   place "mdtext(12|text before|text after)" (the block as a hint, up to 32 characters around) and the
//   highlighted text itself. Both are compared in a normalized form (runs of white space and "|" are one
//   space), and the text is looked for with its context, then with a part of it, then alone — in the hinted
//   block first. A highlight whose text is gone stays in the list of notes, without a place.
// Highlights are drawn with the CSS Custom Highlight API (the document's HTML is never changed); without it
// the feature is off. Signed in, they are kept on the server (the same actions as the EPUB reader); a
// visitor keeps them in this browser.
(function () {
    'use strict';

    var reader = window.SlMarkdownReader;
    if (!reader || !(window.CSS && CSS.highlights && window.Highlight)) {
        return;
    }

    var viewer = reader.viewer;
    var article = reader.article;
    var blocks = reader.blocks;
    var notesMenu = viewer.querySelector('[data-md-notes]');
    var notesCount = viewer.querySelector('[data-md-notes-count]');
    var notesList = viewer.querySelector('[data-md-notes-list]');
    var notesHint = viewer.querySelector('[data-md-notes-hint]');
    var exportButton = viewer.querySelector('[data-md-notes-export]');
    var popup = viewer.querySelector('[data-md-hl-popup]');
    var noteBox = popup.querySelector('[data-md-hl-note-box]');
    var noteInput = popup.querySelector('[data-md-hl-note]');
    var noteError = popup.querySelector('[data-md-hl-error]');
    var removeButton = popup.querySelector('[data-md-hl-remove]');

    var urls = {
        list: viewer.dataset.mdHighlightsUrl || '',
        add: viewer.dataset.mdAddHighlightUrl || '',
        update: viewer.dataset.mdUpdateHighlightUrl || '',
        remove: viewer.dataset.mdDeleteHighlightUrl || ''
    };
    var signedIn = !!urls.list;
    var localKey = viewer.dataset.mdHighlightsKey;
    var COLORS = ['yellow', 'green', 'blue', 'pink'];
    var CONTEXT = 32;
    var MAX_TEXT = 1000;
    var MAX_LOCAL = 500;
    var SKIP = '.katex, .math, .sl-diagram, pre.mermaid, figure.sl-graph, .sl-graph-error, script, style';

    // { id?, cfi, text, color, note, percent, range? }
    var highlights = [];
    // The selection waiting for a color, or the highlight being changed
    var pending = null;
    var active = null;

    // ---------- the text of a block, normalized ----------

    var models = new Map();

    function normalizeText(text) {
        return (text || '').replace(/[\s|]+/g, ' ');
    }

    function model(block) {
        if (models.has(block)) {
            return models.get(block);
        }

        var nodes = [];
        var raw = '';
        var walker = document.createTreeWalker(block, NodeFilter.SHOW_TEXT, {
            acceptNode: function (node) {
                return node.parentElement && node.parentElement.closest(SKIP)
                    ? NodeFilter.FILTER_REJECT
                    : NodeFilter.FILTER_ACCEPT;
            }
        });
        while (walker.nextNode()) {
            nodes.push({ node: walker.currentNode, start: raw.length });
            raw += walker.currentNode.nodeValue;
        }

        // norm[i] comes from raw[normToRaw[i]]; a run of white space (or "|") is one space
        var norm = '';
        var normToRaw = [];
        for (var i = 0; i < raw.length; i++) {
            var space = /[\s|]/.test(raw[i]);
            if (space && norm.endsWith(' ')) {
                continue;
            }
            norm += space ? ' ' : raw[i];
            normToRaw.push(i);
        }

        var result = { nodes: nodes, raw: raw, norm: norm, normToRaw: normToRaw };
        models.set(block, result);
        return result;
    }

    function pointAt(m, rawIndex) {
        for (var i = m.nodes.length - 1; i >= 0; i--) {
            if (m.nodes[i].start <= rawIndex) {
                return { node: m.nodes[i].node, offset: Math.min(rawIndex - m.nodes[i].start, m.nodes[i].node.nodeValue.length) };
            }
        }
        return null;
    }

    function rangeFor(m, normStart, normEnd) {
        var start = pointAt(m, m.normToRaw[normStart]);
        var end = pointAt(m, m.normToRaw[normEnd - 1] + 1);
        if (!start || !end) {
            return null;
        }
        var range = document.createRange();
        range.setStart(start.node, start.offset);
        range.setEnd(end.node, end.offset);
        return range;
    }

    // The raw text offset of a boundary point (container, offset) inside a block
    function rawOffset(m, container, offset) {
        for (var i = 0; i < m.nodes.length; i++) {
            if (m.nodes[i].node === container) {
                return m.nodes[i].start + offset;
            }
        }

        // An element boundary (or text inside a skipped formula): count the text before it
        var point = document.createRange();
        point.setStart(container, offset);
        var total = 0;
        for (var j = 0; j < m.nodes.length; j++) {
            if (point.comparePoint(m.nodes[j].node, 0) < 0) {
                total = m.nodes[j].start + m.nodes[j].node.nodeValue.length;
            }
        }
        return total;
    }

    function normIndex(m, raw) {
        for (var i = 0; i < m.normToRaw.length; i++) {
            if (m.normToRaw[i] >= raw) {
                return i;
            }
        }
        return m.norm.length;
    }

    function topBlock(node) {
        var element = node.nodeType === 1 ? node : node.parentElement;
        while (element && blocks.indexOf(element) < 0) {
            element = element.parentElement;
        }
        return element;
    }

    // ---------- anchoring ----------

    function parse(cfi) {
        var match = /^mdtext\((0|[1-9][0-9]{0,4})\|([^|]*)\|([^|]*)\)$/.exec(cfi || '');
        return match ? { block: parseInt(match[1], 10), prefix: match[2], suffix: match[3] } : null;
    }

    function anchor(highlight) {
        var place = parse(highlight.cfi);
        var exact = normalizeText(highlight.text).trim();
        if (!place || !exact) {
            return null;
        }

        // The hinted block first, then the others by distance
        var order = blocks.map(function (b, i) { return i; }).sort(function (a, b) {
            return Math.abs(a - place.block) - Math.abs(b - place.block);
        });

        var tries = [
            [place.prefix + exact + place.suffix, place.prefix.length],
            [exact + place.suffix, 0],
            [place.prefix + exact, place.prefix.length],
            [exact, 0]
        ];

        for (var t = 0; t < tries.length; t++) {
            for (var o = 0; o < order.length; o++) {
                var m = model(blocks[order[o]]);
                var index = m.norm.indexOf(tries[t][0]);
                if (index >= 0) {
                    var start = index + tries[t][1];
                    return rangeFor(m, start, start + exact.length);
                }
            }
        }
        return null;
    }

    function draw() {
        var byColor = {};
        var withNote = [];
        COLORS.forEach(function (c) { byColor[c] = []; });

        highlights.forEach(function (h) {
            if (h.range) {
                (byColor[h.color] || byColor.yellow).push(h.range);
                if (h.note) {
                    withNote.push(h.range);
                }
            }
        });

        COLORS.forEach(function (c) {
            if (byColor[c].length) {
                CSS.highlights.set('sl-md-hl-' + c, new Highlight(...byColor[c]));
            } else {
                CSS.highlights.delete('sl-md-hl-' + c);
            }
        });

        if (withNote.length) {
            CSS.highlights.set('sl-md-hl-note', new Highlight(...withNote));
        } else {
            CSS.highlights.delete('sl-md-hl-note');
        }
    }

    function blockIndexOf(h) {
        return h.range ? blocks.indexOf(topBlock(h.range.startContainer)) : Number.MAX_SAFE_INTEGER;
    }

    // ---------- storage ----------

    function token() {
        var input = document.querySelector('#sl-md-token input[name="__RequestVerificationToken"]');
        return input ? input.value : '';
    }

    function post(url, fields) {
        var body = new FormData();
        Object.keys(fields).forEach(function (name) {
            if (fields[name] !== null && fields[name] !== undefined) {
                body.append(name, fields[name]);
            }
        });
        body.append('__RequestVerificationToken', token());
        return fetch(url, { method: 'POST', body: body, credentials: 'same-origin' }).then(function (response) {
            return response.json().catch(function () { return {}; }).then(function (data) {
                if (!response.ok || data.ok === false) {
                    throw new Error(data.message || 'Промяната не можа да се запази.');
                }
                return data;
            });
        });
    }

    function saveLocal() {
        try {
            localStorage.setItem(localKey, JSON.stringify(highlights.map(function (h) {
                return { cfi: h.cfi, text: h.text, color: h.color, note: h.note || null, percent: h.percent };
            })));
        } catch (e) {
            // a full or blocked storage only loses the change
        }
    }

    function loadLocal() {
        try {
            var saved = JSON.parse(localStorage.getItem(localKey) || '[]');
            return Array.isArray(saved) ? saved : [];
        } catch (e) {
            return [];
        }
    }

    // Server answer → the same shape as the local ones
    function fromServer(h) {
        return { id: h.id, cfi: h.cfi, text: h.text, color: h.color, note: h.note || null, percent: h.percent };
    }

    function add(item) {
        if (!signedIn) {
            if (highlights.length >= MAX_LOCAL) {
                return Promise.reject(new Error('Можете да имате най-много 500 подчертавания в един документ.'));
            }
            highlights.push(item);
            saveLocal();
            return Promise.resolve(item);
        }

        return post(urls.add, { cfi: item.cfi, text: item.text, color: item.color, note: item.note, percent: item.percent })
            .then(function (data) {
                var saved = fromServer(data.highlight);
                saved.range = item.range;
                // The same passage again: the server gives back the one that is there
                var known = highlights.filter(function (h) { return h.id === saved.id; })[0];
                if (known) {
                    return known;
                }
                highlights.push(saved);
                return saved;
            });
    }

    function update(item, color, note) {
        if (!signedIn) {
            item.color = color;
            item.note = note || null;
            saveLocal();
            return Promise.resolve(item);
        }

        return post(urls.update, { highlightId: item.id, color: color, note: note || '' }).then(function (data) {
            item.color = data.highlight.color;
            item.note = data.highlight.note || null;
            return item;
        });
    }

    function remove(item) {
        var done = function () {
            highlights = highlights.filter(function (h) { return h !== item; });
            if (!signedIn) {
                saveLocal();
            }
        };
        return signedIn && item.id ? post(urls.remove, { highlightId: item.id }).then(done) : Promise.resolve(done());
    }

    // ---------- the popup ----------

    function place(rect) {
        popup.hidden = false;
        var width = popup.offsetWidth;
        var height = popup.offsetHeight;
        var top = rect.bottom + 8;
        if (top + height > window.innerHeight - 8) {
            top = Math.max(8, rect.top - height - 8);
        }
        popup.style.top = top + 'px';
        popup.style.left = Math.max(8, Math.min(rect.left, window.innerWidth - width - 8)) + 'px';
    }

    function closePopup() {
        popup.hidden = true;
        pending = null;
        active = null;
        noteBox.hidden = true;
        noteError.textContent = '';
    }

    function markColor(color) {
        popup.querySelectorAll('[data-md-hl-color]').forEach(function (button) {
            var on = button.dataset.mdHlColor === color;
            button.classList.toggle('active', on);
            button.setAttribute('aria-pressed', on ? 'true' : 'false');
        });
    }

    // A new selection inside the document
    function selectionToPending() {
        var selection = window.getSelection();
        if (!selection || selection.isCollapsed || !selection.rangeCount) {
            return null;
        }

        var range = selection.getRangeAt(0);
        if (!article.contains(range.commonAncestorContainer)) {
            return null;
        }

        var block = topBlock(range.startContainer);
        if (!block) {
            return null;
        }

        var m = model(block);
        var rawStart = rawOffset(m, range.startContainer, range.startOffset);
        var rawEnd = topBlock(range.endContainer) === block
            ? rawOffset(m, range.endContainer, range.endOffset)
            : m.raw.length;

        var start = normIndex(m, rawStart);
        var end = normIndex(m, rawEnd);
        while (start < end && m.norm[start] === ' ') {
            start++;
        }
        while (end > start && m.norm[end - 1] === ' ') {
            end--;
        }
        if (end <= start) {
            return null;
        }

        var index = blocks.indexOf(block);
        return {
            tooLong: end - start > MAX_TEXT,
            item: {
                cfi: 'mdtext(' + index + '|' + m.norm.slice(Math.max(0, start - CONTEXT), start) + '|' + m.norm.slice(end, end + CONTEXT) + ')',
                text: m.norm.slice(start, end),
                color: 'yellow',
                note: null,
                percent: blocks.length > 1 ? Math.round(100 * index / (blocks.length - 1)) : 0,
                range: rangeFor(m, start, end)
            },
            rect: range.getBoundingClientRect()
        };
    }

    function openForSelection() {
        var found = selectionToPending();
        if (!found) {
            if (!active) {
                closePopup();
            }
            return;
        }

        active = null;
        pending = found;
        removeButton.hidden = true;
        noteBox.hidden = true;
        noteInput.value = '';
        markColor(null);
        noteError.textContent = found.tooLong ? 'Изберете по-кратък откъс — до 1000 знака.' : '';
        place(found.rect);
    }

    function openFor(item) {
        pending = null;
        active = item;
        removeButton.hidden = false;
        noteInput.value = item.note || '';
        noteBox.hidden = !item.note;
        noteError.textContent = '';
        markColor(item.color);
        place(item.range.getBoundingClientRect());
    }

    function refresh() {
        draw();
        render();
    }

    function fail(error) {
        noteBox.hidden = false;
        noteError.textContent = error.message;
    }

    // Creates the pending highlight (with a color, and maybe a note)
    function create(color, note) {
        if (!pending || pending.tooLong) {
            return Promise.resolve(null);
        }
        var item = pending.item;
        item.color = color;
        item.note = note || null;
        return add(item).then(function (saved) {
            window.getSelection().removeAllRanges();
            refresh();
            return saved;
        });
    }

    popup.addEventListener('click', function (event) {
        var colorButton = event.target.closest('[data-md-hl-color]');
        if (colorButton) {
            var color = colorButton.dataset.mdHlColor;
            if (pending) {
                create(color, null).then(closePopup).catch(fail);
            } else if (active) {
                update(active, color, active.note).then(function () { refresh(); closePopup(); }).catch(fail);
            }
            return;
        }

        if (event.target.closest('[data-md-hl-note-toggle]')) {
            noteBox.hidden = !noteBox.hidden;
            if (!noteBox.hidden) {
                noteInput.focus();
            }
            return;
        }

        if (event.target.closest('[data-md-hl-note-save]')) {
            var note = noteInput.value.trim();
            if (pending) {
                create(active ? active.color : 'yellow', note).then(closePopup).catch(fail);
            } else if (active) {
                update(active, active.color, note).then(function () { refresh(); closePopup(); }).catch(fail);
            }
            return;
        }

        if (event.target.closest('[data-md-hl-remove]') && active) {
            remove(active).then(function () { refresh(); closePopup(); }).catch(fail);
        }
    });

    // Text chosen with the mouse, a finger or the keyboard
    article.addEventListener('mouseup', function () { setTimeout(openForSelection, 0); });
    article.addEventListener('keyup', function (event) {
        if (event.shiftKey) {
            openForSelection();
        }
    });
    document.addEventListener('selectionchange', function () {
        var selection = window.getSelection();
        if (pending && (!selection || selection.isCollapsed) && !popup.contains(document.activeElement)) {
            closePopup();
        }
    });

    // A click on highlighted text opens it
    article.addEventListener('click', function (event) {
        var selection = window.getSelection();
        if (selection && !selection.isCollapsed) {
            return;
        }

        var point = null;
        if (document.caretPositionFromPoint) {
            var position = document.caretPositionFromPoint(event.clientX, event.clientY);
            point = position && { node: position.offsetNode, offset: position.offset };
        } else if (document.caretRangeFromPoint) {
            var caret = document.caretRangeFromPoint(event.clientX, event.clientY);
            point = caret && { node: caret.startContainer, offset: caret.startOffset };
        }
        if (!point) {
            return;
        }

        var hit = highlights.filter(function (h) {
            try {
                return h.range && h.range.isPointInRange(point.node, point.offset);
            } catch (e) {
                return false;
            }
        })[0];

        if (hit) {
            openFor(hit);
        } else if (!pending) {
            closePopup();
        }
    });

    document.addEventListener('keydown', function (event) {
        if (event.key === 'Escape' && !popup.hidden) {
            closePopup();
        }
    });
    document.addEventListener('mousedown', function (event) {
        if (!popup.hidden && !popup.contains(event.target) && !article.contains(event.target)) {
            closePopup();
        }
    });
    window.addEventListener('scroll', function () {
        if (!popup.hidden && !popup.contains(document.activeElement)) {
            closePopup();
        }
    }, { passive: true });

    // ---------- the list of notes ----------

    function render() {
        highlights.sort(function (a, b) { return blockIndexOf(a) - blockIndexOf(b) || (a.percent - b.percent); });
        notesCount.textContent = String(highlights.length);
        notesHint.hidden = highlights.length > 0;
        exportButton.hidden = highlights.length === 0;
        notesList.replaceChildren();

        highlights.forEach(function (h) {
            var item = document.createElement('li');
            item.className = 'sl-md-note mb-2';

            var go = document.createElement('button');
            go.type = 'button';
            go.className = 'btn btn-link p-0 text-start text-body sl-md-note-text sl-md-note-' + h.color;
            go.textContent = h.text.length > 160 ? h.text.slice(0, 160) + '…' : h.text;
            go.disabled = !h.range;
            go.addEventListener('click', function () {
                var block = topBlock(h.range.startContainer);
                reader.showBlock(block);
                reader.moved();
                setTimeout(function () { openFor(h); }, 100);
            });
            item.appendChild(go);

            if (h.note) {
                var note = document.createElement('div');
                note.className = 'small text-body-secondary sl-md-note-body';
                note.textContent = h.note;
                item.appendChild(note);
            }

            if (!h.range) {
                var lost = document.createElement('div');
                lost.className = 'small text-warning';
                lost.textContent = 'Този текст вече не е в документа.';
                var drop = document.createElement('button');
                drop.type = 'button';
                drop.className = 'btn btn-link btn-sm p-0 ms-1 align-baseline';
                drop.textContent = 'Премахни';
                drop.addEventListener('click', function () { remove(h).then(refresh); });
                lost.appendChild(drop);
                item.appendChild(lost);
            }

            notesList.appendChild(item);
        });
    }

    function safeFileName(text) {
        return (text || 'документ').replace(/[\\/:*?"<>|\u0000-\u001f]+/g, ' ').replace(/\s+/g, ' ').trim().slice(0, 80) || 'документ';
    }

    exportButton.addEventListener('click', function () {
        var title = viewer.dataset.mdTitle || '';
        var lines = ['# Бележки' + (title ? ': ' + title : ''), ''];
        highlights.forEach(function (h) {
            lines.push('> ' + h.text);
            lines.push('');
            if (h.note) {
                lines.push(h.note);
                lines.push('');
            }
            lines.push('---');
            lines.push('');
        });
        var blob = new Blob([lines.join('\n')], { type: 'text/markdown;charset=utf-8' });
        var link = document.createElement('a');
        link.href = URL.createObjectURL(blob);
        link.download = 'Бележки - ' + safeFileName(title) + '.md';
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);
        setTimeout(function () { URL.revokeObjectURL(link.href); }, 1000);
    });

    // ---------- start ----------

    function start(list) {
        highlights = (list || []).filter(function (h) { return parse(h.cfi); });
        highlights.forEach(function (h) {
            if (COLORS.indexOf(h.color) < 0) {
                h.color = 'yellow';
            }
            h.range = anchor(h);
        });
        refresh();
        notesMenu.hidden = false;
    }

    // Formulas and diagrams are drawn after the page loads and change the text nodes around them: the
    // highlights are placed once they are done
    function whenDrawn(callback) {
        setTimeout(callback, document.querySelector('.sl-markdown pre.mermaid, .sl-markdown .math:not(.math-rendered)') ? 1500 : 0);
    }

    whenDrawn(function () {
        if (signedIn) {
            fetch(urls.list, { credentials: 'same-origin' })
                .then(function (response) { return response.ok ? response.json() : []; })
                .then(function (list) { start(list.map(fromServer)); })
                .catch(function () { start([]); });
        } else {
            start(loadLocal());
        }
    });

    window.SlMarkdownHighlights = { count: function () { return highlights.length; } };
})();
