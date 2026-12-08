// Read aloud in the Markdown reader. The buttons, the voices and the queue are in sl-speech.js; this file gives
// it the text of the document (window.SlMarkdownReader), marks the sentence being read and follows it.
// A simple formula is read in words ("x^2 + 1" → "икс на квадрат плюс 1"), any other one as "формула";
// a diagram, a graph, a picture and a block of code are named in a word, their content is not read.
// The text is read up to 30 blocks at a time and never over the end of a chapter, so that "По глави" opens
// the next chapter when the reading gets there. Nothing leaves the browser.
(function () {
    'use strict';

    var CHUNK_BLOCKS = 30;          // top-level blocks given to the player at once
    var MAX_FORMULA_SOURCE = 80;    // a longer formula is read as "формула"
    var HIGHLIGHT_NAME = 'sl-speech';
    var FOLLOW_AT = 0.25;           // a sentence brought on the screen is put at a quarter of its height

    // ---------- formulas in words (pure, tested with Node) ----------

    var WORDS = {
        bg: {
            '+': 'плюс', '-': 'минус', '=': 'равно на', '<': 'по-малко от', '>': 'по-голямо от',
            '/': 'делено на', ':': 'делено на', ',': ',', '!': 'факториел', '%': 'процента',
            le: 'по-малко или равно на', ge: 'по-голямо или равно на', ne: 'различно от', approx: 'приблизително',
            times: 'по', div: 'делено на', pm: 'плюс минус', squared: 'на квадрат', cubed: 'на куб',
            power: 'на степен', sub: 'индекс', sqrt: 'корен квадратен от', cbrt: 'корен кубичен от', root: 'корен', rootOf: 'от',
            over: 'върху', degrees: 'градуса', infinity: 'безкрайност', formula: 'формула',
            letters: {
                a: 'а', b: 'бе', c: 'це', d: 'де', e: 'е', f: 'еф', g: 'же', h: 'аш', i: 'и', j: 'жи', k: 'ка',
                l: 'ел', m: 'ем', n: 'ен', o: 'о', p: 'пе', q: 'ку', r: 'ер', s: 'ес', t: 'те', u: 'у', v: 'ве',
                w: 'дубъл ве', x: 'икс', y: 'игрек', z: 'зет'
            },
            names: {
                pi: 'пи', alpha: 'алфа', beta: 'бета', gamma: 'гама', delta: 'делта', Delta: 'делта',
                epsilon: 'епсилон', varepsilon: 'епсилон', theta: 'тита', lambda: 'ламбда', mu: 'мю',
                sigma: 'сигма', Sigma: 'сигма', phi: 'фи', varphi: 'фи', omega: 'омега', Omega: 'омега',
                sin: 'синус', cos: 'косинус', tan: 'тангенс', tg: 'тангенс', cot: 'котангенс', cotg: 'котангенс',
                log: 'логаритъм', ln: 'натурален логаритъм', lg: 'десетичен логаритъм'
            }
        },
        en: {
            '+': 'plus', '-': 'minus', '=': 'equals', '<': 'is less than', '>': 'is greater than',
            '/': 'divided by', ':': 'divided by', ',': ',', '!': 'factorial', '%': 'percent',
            le: 'is less than or equal to', ge: 'is greater than or equal to', ne: 'is not equal to', approx: 'approximately',
            times: 'times', div: 'divided by', pm: 'plus or minus', squared: 'squared', cubed: 'cubed',
            power: 'to the power of', sub: 'sub', sqrt: 'the square root of', cbrt: 'the cube root of', root: 'root', rootOf: 'of',
            over: 'over', degrees: 'degrees', infinity: 'infinity', formula: 'formula',
            letters: {},
            names: {
                pi: 'pi', alpha: 'alpha', beta: 'beta', gamma: 'gamma', delta: 'delta', Delta: 'delta',
                epsilon: 'epsilon', varepsilon: 'epsilon', theta: 'theta', lambda: 'lambda', mu: 'mu',
                sigma: 'sigma', Sigma: 'sigma', phi: 'phi', varphi: 'phi', omega: 'omega', Omega: 'omega',
                sin: 'sine', cos: 'cosine', tan: 'tangent', tg: 'tangent', cot: 'cotangent', cotg: 'cotangent',
                log: 'log', ln: 'natural log', lg: 'log'
            }
        }
    };

    var COMMAND_WORDS = {
        cdot: 'times', times: 'times', div: 'div', pm: 'pm', le: 'le', leq: 'le', ge: 'ge', geq: 'ge',
        ne: 'ne', neq: 'ne', approx: 'approx', infty: 'infinity', '%': '%', circ: 'degrees'
    };
    // Commands that only change spacing or the size of brackets: nothing to read
    var SILENT = ['left', 'right', 'big', 'Big', 'bigg', 'Bigg', ',', ';', ':', ' ', '!', 'quad', 'qquad', 'displaystyle'];

    function wordsFor(language) {
        return /^bg|^ru|^uk|^mk|^sr/.test(language || 'bg') ? WORDS.bg : WORDS.en;
    }

    // The words for a formula in LaTeX, or null when it is too long or uses anything not known here
    // (matrices, sums, integrals, chemistry, …): such a formula is read as "формула"
    function speakFormula(tex, language) {
        var source = (tex || '').trim();
        if (!source || source.length > MAX_FORMULA_SOURCE) {
            return null;
        }
        var words = wordsFor(language);
        var i = 0;

        function fail() {
            throw new Error('unknown');
        }

        function letter(ch) {
            return words.letters[ch.toLowerCase()] || ch;
        }

        function command() {
            i++; // the backslash
            var match = /^[A-Za-z]+/.exec(source.slice(i));
            var name = match ? match[0] : source.charAt(i);
            i += name.length || 1;
            return name;
        }

        // One argument of ^, _, \sqrt, \frac: a group, a command or one sign
        function argument() {
            while (/\s/.test(source.charAt(i))) {
                i++;
            }
            if (i >= source.length) {
                fail();
            }
            if (source.charAt(i) === '{') {
                i++;
                return sequence('}');
            }
            if (source.charAt(i) === '\\') {
                var start = i;
                command();
                var saved = i;
                i = start;
                var spoken = sequenceOf(source.slice(start, saved));
                i = saved;
                return spoken;
            }
            var ch = source.charAt(i++);
            return /[A-Za-z]/.test(ch) ? [letter(ch)] : [ch];
        }

        function sequenceOf(text) {
            var inner = speakFormula(text, language);
            if (inner === null) {
                fail();
            }
            return [inner];
        }

        function sequence(stop) {
            var out = [];
            while (i < source.length) {
                var ch = source.charAt(i);
                if (stop && ch === stop) {
                    i++;
                    return out;
                }
                if (/\s/.test(ch)) {
                    i++;
                } else if (ch === '{') {
                    i++;
                    out = out.concat(sequence('}'));
                } else if (/[0-9.]/.test(ch)) {
                    var number = /^[0-9]+(?:(?:\.|\{,\}|,(?=[0-9]))[0-9]+)?/.exec(source.slice(i))[0];
                    i += number.length;
                    out.push(number.replace('{,}', ',').replace('.', ','));
                } else if (/[A-Za-z]/.test(ch)) {
                    i++;
                    out.push(letter(ch));
                } else if (/[Ѐ-ӿ]/.test(ch)) {
                    var word = /^[Ѐ-ӿ]+/.exec(source.slice(i))[0];
                    i += word.length;
                    out.push(word);
                } else if (ch === '^') {
                    i++;
                    var power = argument();
                    var said = power.join(' ');
                    if (said === '2') {
                        out.push(words.squared);
                    } else if (said === '3') {
                        out.push(words.cubed);
                    } else if (said === words.degrees) {
                        out.push(words.degrees);
                    } else {
                        out.push(words.power, said);
                    }
                } else if (ch === '_') {
                    i++;
                    out.push(words.sub, argument().join(' '));
                } else if (ch === '(' || ch === ')' || ch === '[' || ch === ']' || ch === '|') {
                    i++; // brackets are heard in the pauses of the voice
                } else if (words[ch] && ch.length === 1) {
                    i++;
                    out.push(words[ch]);
                } else if (ch === '*') {
                    i++;
                    out.push(words.times);
                } else if (ch === '\\') {
                    var name = command();
                    if (SILENT.indexOf(name) >= 0) {
                        continue;
                    }
                    if (name === 'frac' || name === 'dfrac' || name === 'tfrac') {
                        var top = argument().join(' ');
                        out.push(top, words.over, argument().join(' '));
                    } else if (name === 'sqrt') {
                        if (source.charAt(i) === '[') {
                            i++;
                            var degree = sequence(']').join(' ');
                            if (degree === '3') {
                                out.push(words.cbrt, argument().join(' '));
                            } else {
                                out.push(words.root, degree, words.rootOf, argument().join(' '));
                            }
                        } else {
                            out.push(words.sqrt, argument().join(' '));
                        }
                    } else if (name === 'text' || name === 'mathrm' || name === 'textrm' || name === 'operatorname') {
                        if (source.charAt(i) !== '{') {
                            fail();
                        }
                        var end = source.indexOf('}', i);
                        if (end < 0) {
                            fail();
                        }
                        out.push(source.slice(i + 1, end).trim());
                        i = end + 1;
                    } else if (COMMAND_WORDS[name]) {
                        out.push(words[COMMAND_WORDS[name]]);
                    } else if (words.names[name]) {
                        out.push(words.names[name]);
                    } else {
                        fail();
                    }
                } else {
                    fail();
                }
            }
            if (stop) {
                fail(); // a group that is not closed
            }
            return out;
        }

        try {
            var spoken = sequence(null).filter(function (w) { return w; }).join(' ')
                .replace(/\s+,/g, ',').replace(/\s+/g, ' ').trim();
            return spoken ? spoken : null;
        } catch (e) {
            return null;
        }
    }

    if (typeof module === 'object' && module.exports) {
        module.exports = { speakFormula: speakFormula };
        return;
    }

    var reader = window.SlMarkdownReader;
    var speech = window.SlSpeech;
    if (!reader || !speech || !speech.supported()) {
        return;
    }

    var viewer = reader.viewer;
    var article = reader.article;
    var blocks = reader.blocks;
    var bar = viewer.querySelector('.sl-viewer-bar');
    var SENTENCE_KEY = (viewer.dataset.mdKey || 'md-pos') + '-speech'; // "block:offset" of the last sentence read

    // The language of the document: Markdown has none declared, so the text decides
    var language = speech.guessLanguage('bg', (article.textContent || '').slice(0, 4000));
    var words = wordsFor(language);
    var isBulgarian = words === WORDS.bg;

    function say(bg, en) {
        return isBulgarian ? bg : en;
    }

    // ---------- the text of the document as pieces for splitSentences ----------

    // The element whose text is one sentence group (a new one always starts a new sentence)
    var BLOCK_LIKE = 'p, li, td, th, h1, h2, h3, h4, h5, h6, dt, dd, figcaption, caption, blockquote';

    function topIndexOf(node) {
        var element = node.nodeType === 1 ? node : node.parentElement;
        for (var i = 0; i < blocks.length; i++) {
            if (blocks[i] === element || blocks[i].contains(element)) {
                return i;
            }
        }
        return -1;
    }

    function tex(element) {
        var annotation = element.querySelector('annotation[encoding="application/x-tex"]');
        var text = (annotation ? annotation.textContent : element.textContent) || '';
        var match = /^\s*\\([([])([\s\S]*)\\[)\]]\s*$/.exec(text);
        return (match ? match[2] : text).trim();
    }

    function graphTitle(figure) {
        var caption = figure.querySelector('figcaption');
        var title = caption ? caption.textContent.replace(/\s+/g, ' ').trim() : '';
        if (figure.classList.contains('sl-geometry')) {
            return title ? say('Чертеж: ', 'Drawing: ') + title + '.' : say('Чертеж.', 'Drawing.');
        }
        return title ? say('Графика: ', 'Graph: ') + title + '.' : say('Графика.', 'Graph.');
    }

    // What is read for an element in place of its content, or undefined to go inside it.
    // own = true: it is a block of its own (a sentence by itself).
    function spoken(element) {
        if (element.matches('script, style, svg, .katex-mathml, .sl-graph-error, hr')) {
            return { text: '' };
        }
        if (element.classList.contains('math')) {
            var display = element.tagName === 'DIV' || !!element.querySelector('.katex-display') || /^\s*\\\[/.test(element.textContent || '');
            var read = speakFormula(tex(element), language) || say("формула", "formula");
            return display ? { text: read.charAt(0).toUpperCase() + read.slice(1) + ".", own: true } : { text: " " + read + " " };
        }
        if (element.matches('.sl-diagram, pre.mermaid')) {
            return { text: say('Диаграма.', 'Diagram.'), own: true };
        }
        if (element.matches('figure.sl-graph')) {
            return { text: graphTitle(element), own: true };
        }
        if (element.tagName === 'PRE') {
            return { text: say('Пример с код.', 'Code sample.'), own: true };
        }
        if (element.tagName === 'IMG') {
            var alt = (element.getAttribute('alt') || '').trim();
            return { text: alt ? ' ' + say('картинка', 'picture') + ': ' + alt + '. ' : '' };
        }
        return undefined;
    }

    // The pieces of top-level blocks [from, to): { node, text, block }. node is a text node, or an element read
    // in words (a formula, a diagram, …). Each node gets its place (block number, offset in the block), so that
    // the last sentence read can be found again after the page is reloaded.
    function piecesOf(from, to, places) {
        var pieces = [];
        var groups = new Map();
        var nextGroup = 0;

        function groupOf(element, top) {
            var key = (element && element.closest(BLOCK_LIKE)) || blocks[top];
            if (!article.contains(key)) {
                key = blocks[top];
            }
            if (!groups.has(key)) {
                groups.set(key, nextGroup++);
            }
            return groups.get(key);
        }

        for (var top = from; top < to; top++) {
            var offset = 0;
            // The block itself may be read in a word (a diagram, a graph, a block of code), like anything in it
            (function visit(node) {
                if (node.nodeType === 3) {
                    if (node.nodeValue) {
                        places.set(node, { top: top, base: offset });
                        pieces.push({ node: node, text: node.nodeValue, block: groupOf(node.parentElement, top) });
                        offset += node.nodeValue.length;
                    }
                    return;
                }
                if (node.nodeType !== 1) {
                    return;
                }
                var said = spoken(node);
                if (said === undefined) {
                    for (var child = node.firstChild; child; child = child.nextSibling) {
                        visit(child);
                    }
                } else if (said.text) {
                    places.set(node, { top: top, base: offset });
                    pieces.push({ node: node, text: said.text, block: said.own ? 'own-' + nextGroup++ : groupOf(node.parentElement, top) });
                    offset += 1;
                }
            })(blocks[top]);
        }
        return pieces;
    }

    function placeOf(sentence, places) {
        var place = places.get(sentence.startNode);
        return {
            top: place.top,
            offset: place.base + (sentence.startNode.nodeType === 3 ? sentence.startOffset : 0)
        };
    }

    // The sentences from a place { top, offset } to the end of its chapter (at most CHUNK_BLOCKS blocks);
    // chunk.next is the first block after it. Blocks without text (a line) are skipped.
    function chunkFrom(place) {
        var top = place.top;
        while (top < blocks.length) {
            var chapter = blocks[top].closest('.sl-md-chapter');
            var to = top + 1;
            while (to < blocks.length && to - top < CHUNK_BLOCKS && blocks[to].closest('.sl-md-chapter') === chapter) {
                to++;
            }
            var places = new Map();
            var sentences = speech.splitSentences(piecesOf(top, to, places)).filter(function (sentence) {
                var at = placeOf(sentence, places);
                sentence.place = at;
                return at.top > place.top || at.offset >= place.offset;
            });
            if (sentences.length) {
                // chapterEnd: the chunk ends its chapter (for the sleep timer "до края на главата")
                var chapterEnd = chapter !== null && (to >= blocks.length || blocks[to].closest('.sl-md-chapter') !== chapter);
                return { sentences: sentences, next: to, chapterEnd: chapterEnd };
            }
            top = to;
            place = { top: to, offset: 0 };
        }
        return null;
    }

    // ---------- the mark and following it ----------

    function canHighlight() {
        return window.CSS && CSS.highlights && typeof window.Highlight === 'function';
    }

    function rangeOf(sentence) {
        var range = document.createRange();
        if (sentence.startNode.nodeType === 3) {
            range.setStart(sentence.startNode, Math.min(sentence.startOffset, sentence.startNode.length));
        } else {
            range.setStartBefore(sentence.startNode);
        }
        if (sentence.endNode.nodeType === 3) {
            range.setEnd(sentence.endNode, Math.min(sentence.endOffset, sentence.endNode.length));
        } else {
            range.setEndAfter(sentence.endNode);
        }
        return range;
    }

    // The part of the screen where the document can be seen (below the reader's bar, which stays on top;
    // on full screen the document scrolls in its own box)
    function scrollsItself() {
        var style = getComputedStyle(article);
        return /(auto|scroll)/.test(style.overflowY) && article.scrollHeight > article.clientHeight + 1;
    }

    function visibleArea() {
        var top = Math.max(0, bar ? bar.getBoundingClientRect().bottom : 0);
        var bottom = window.innerHeight;
        if (scrollsItself()) {
            var box = article.getBoundingClientRect();
            top = Math.max(top, box.top);
            bottom = Math.min(bottom, box.bottom);
        }
        return { top: top, bottom: bottom };
    }

    function follow(range) {
        var rect = range.getBoundingClientRect();
        if (!rect.height && !rect.width) {
            return;
        }
        var area = visibleArea();
        if (rect.top >= area.top && rect.bottom <= area.bottom) {
            return;
        }
        var by = rect.top - area.top - (area.bottom - area.top) * FOLLOW_AT;
        if (scrollsItself()) {
            article.scrollTop += by;
        } else {
            window.scrollBy(0, by);
        }
    }

    function show(sentence) {
        var block = blocks[sentence.place.top];
        if (block.offsetParent === null) {
            reader.showBlock(block); // "По глави": the chapter of the sentence is opened
        }
        var range = rangeOf(sentence);
        if (canHighlight()) {
            CSS.highlights.set(HIGHLIGHT_NAME, new Highlight(range));
        }
        follow(range);
        speech.save(SENTENCE_KEY, sentence.place.top + ':' + sentence.place.offset);
    }

    function clear() {
        if (canHighlight()) {
            CSS.highlights.delete(HIGHLIGHT_NAME);
        }
    }

    // ---------- where to start ----------

    function savedPlace() {
        var parts = (speech.load(SENTENCE_KEY, '') || '').split(':').map(function (part) { return parseInt(part, 10); });
        var valid = parts.length === 2 && parts.every(function (n) { return n >= 0; }) && parts[0] < blocks.length;
        return valid ? { top: parts[0], offset: parts[1] } : null;
    }

    function onScreen(block) {
        if (block.offsetParent === null) {
            return false;
        }
        var rect = block.getBoundingClientRect();
        var area = visibleArea();
        return rect.bottom > area.top && rect.top < area.bottom;
    }

    // The last sentence read when its block is still on the screen, else the first block that can be seen
    function startPlace() {
        var saved = savedPlace();
        if (saved && onScreen(blocks[saved.top])) {
            return saved;
        }
        return { top: Math.max(0, blocks.indexOf(reader.firstVisibleBlock())), offset: 0 };
    }

    var player = speech.createPlayer('sl-md-speech', {
        start: function () {
            var chunk = chunkFrom(startPlace());
            return chunk
                ? { chunk: chunk, index: 0, language: language }
                : { message: 'След това място няма текст за четене.' };
        },
        next: function (chunk) {
            var next = chunk.next < blocks.length ? chunkFrom({ top: chunk.next, offset: 0 }) : null;
            if (!next) {
                speech.save(SENTENCE_KEY, '');
                return { end: 'Краят на документа.' };
            }
            return next;
        },
        show: show,
        clear: clear,
        language: function () { return language; },
        // A formula or a diagram drawn after the reading started replaces its element: the sentences are made again
        refresh: function (chunk, index) {
            var sentence = chunk.sentences[index];
            if (sentence.startNode.isConnected && sentence.endNode.isConnected) {
                return undefined;
            }
            var fresh = chunkFrom(sentence.place);
            // made again from what is on the page now; if even that is not on it, the reading stops
            return fresh && fresh.sentences[0].startNode.isConnected ? { chunk: fresh, index: 0 } : null;
        },
        isStale: function (sentence) {
            return !sentence.startNode.isConnected || !sentence.endNode.isConnected;
        },
        sectionEnd: {
            endsAt: function (chunk) { return !!chunk.chapterEnd; },
            available: function () { return article.querySelectorAll('.sl-md-chapter').length >= 2; },
            hint: 'Документът няма глави.'
        },
        noVoiceMessage: function (lang) {
            return 'В този браузър няма глас за езика на документа (' + lang + '). ' +
                'Опитайте с Microsoft Edge или инсталирайте глас в настройките на системата.';
        }
    });
    if (!player) {
        return;
    }

    // A place chosen by the reader (the contents, the chapters, a bookmark, "Продължи от") ends the reading
    viewer.addEventListener('click', function (event) {
        if (player.isReading() && event.target.closest(
            '[data-md-toc] button, [data-md-prev], [data-md-next], [data-md-continue], [data-md-bookmark-list] button')) {
            player.stop('');
        }
    });
})();
