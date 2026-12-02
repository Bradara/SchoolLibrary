// Search in a Markdown document (on top of sl-markdown-reader.js), in the browser only. The text of the
// document is searched without regard to case; formulas, diagrams and graphs are left out (their text
// is drawing, not words). Matches are shown with the CSS Custom Highlight API, so the document's HTML is
// never changed; the current one is brought into view (opening its chapter). Enter / Shift+Enter go to
// the next / previous match, Esc clears the search.
(function () {
    'use strict';

    var reader = window.SlMarkdownReader;
    if (!reader) {
        return;
    }

    var box = reader.viewer.querySelector('[data-md-search]');
    var input = box.querySelector('[data-md-search-input]');
    var counter = box.querySelector('[data-md-search-count]');
    var prevButton = box.querySelector('[data-md-search-prev]');
    var nextButton = box.querySelector('[data-md-search-next]');
    var article = reader.article;
    var MAX_MATCHES = 500;
    var SKIP = '.katex, .math, .sl-diagram, pre.mermaid, figure.sl-graph, .sl-graph-error, script, style';
    var canHighlight = !!(window.CSS && CSS.highlights && window.Highlight);

    var matches = [];
    var current = -1;
    var timer = 0;

    function textNodes() {
        var walker = document.createTreeWalker(article, NodeFilter.SHOW_TEXT, {
            acceptNode: function (node) {
                if (!node.nodeValue.trim()) {
                    return NodeFilter.FILTER_REJECT;
                }
                return node.parentElement && node.parentElement.closest(SKIP)
                    ? NodeFilter.FILTER_REJECT
                    : NodeFilter.FILTER_ACCEPT;
            }
        });

        var nodes = [];
        while (walker.nextNode()) {
            nodes.push(walker.currentNode);
        }
        return nodes;
    }

    function clearHighlights() {
        if (canHighlight) {
            CSS.highlights.delete('sl-md-search');
            CSS.highlights.delete('sl-md-search-current');
        }
    }

    function showCount() {
        if (!input.value.trim()) {
            counter.textContent = '';
        } else if (!matches.length) {
            counter.textContent = 'няма';
        } else {
            counter.textContent = (current + 1) + ' от ' + matches.length + (matches.length >= MAX_MATCHES ? '+' : '');
        }
        prevButton.disabled = nextButton.disabled = matches.length === 0;
    }

    function search() {
        clearHighlights();
        matches = [];
        current = -1;

        var query = input.value.trim().toLocaleLowerCase('bg');
        if (query.length < 2) {
            showCount();
            return;
        }

        var nodes = textNodes();
        for (var n = 0; n < nodes.length && matches.length < MAX_MATCHES; n++) {
            var text = nodes[n].nodeValue.toLocaleLowerCase('bg');
            var from = 0;
            var index;
            while ((index = text.indexOf(query, from)) >= 0 && matches.length < MAX_MATCHES) {
                var range = document.createRange();
                range.setStart(nodes[n], index);
                range.setEnd(nodes[n], index + query.length);
                matches.push(range);
                from = index + query.length;
            }
        }

        if (canHighlight && matches.length) {
            CSS.highlights.set('sl-md-search', new Highlight(...matches));
        }

        // The first match at or after the place on the screen
        if (matches.length) {
            var place = reader.firstVisibleBlock();
            current = 0;
            for (var i = 0; i < matches.length; i++) {
                var block = blockOf(matches[i]);
                if (block && reader.blocks.indexOf(block) >= reader.blocks.indexOf(place)) {
                    current = i;
                    break;
                }
            }
            show();
        }
        showCount();
    }

    // The top-level block a match is in
    function blockOf(range) {
        var node = range.startContainer.parentElement;
        while (node && node.parentElement && reader.blocks.indexOf(node) < 0) {
            node = node.parentElement;
        }
        return reader.blocks.indexOf(node) >= 0 ? node : null;
    }

    // Highlights the current match and brings it into the middle of the screen
    function show() {
        if (current < 0 || !matches[current]) {
            return;
        }

        var range = matches[current];
        if (canHighlight) {
            CSS.highlights.set('sl-md-search-current', new Highlight(range));
        }

        var block = blockOf(range);
        if (block) {
            // Opens the chapter when the document is read by chapter
            reader.showBlock(block);
        }

        var element = range.startContainer.parentElement;
        if (element && element.scrollIntoView) {
            element.scrollIntoView({ block: 'center' });
        }
        showCount();
    }

    function step(delta) {
        if (!matches.length) {
            return;
        }
        current = (current + delta + matches.length) % matches.length;
        show();
    }

    input.addEventListener('input', function () {
        clearTimeout(timer);
        timer = setTimeout(search, 300);
    });

    input.addEventListener('keydown', function (event) {
        if (event.key === 'Enter') {
            event.preventDefault();
            clearTimeout(timer);
            if (!matches.length || input.value.trim().toLocaleLowerCase('bg') !== lastQuery()) {
                search();
            } else {
                step(event.shiftKey ? -1 : 1);
            }
        } else if (event.key === 'Escape') {
            input.value = '';
            search();
        }
    });

    function lastQuery() {
        return matches.length ? matches[0].toString().toLocaleLowerCase('bg') : '';
    }

    prevButton.addEventListener('click', function () { step(-1); });
    nextButton.addEventListener('click', function () { step(1); });

    box.hidden = false;
    showCount();

    window.SlMarkdownSearch = { search: search, matches: function () { return matches.length; } };
})();
