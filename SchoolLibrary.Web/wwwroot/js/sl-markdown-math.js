// Renders the formulas of a Markdown document with KaTeX.
// The server (Markdig) wraps each formula in <span class="math">\(…\)</span> or
// <div class="math">\[…\]</div>; the source is read with textContent, so it is always plain text.
// trust: false keeps commands such as \href and \includegraphics off, and the size limits stop a
// document from hanging the page with a huge or endlessly expanding macro.
(function () {
    'use strict';

    if (!window.katex) {
        return;
    }

    var options = {
        throwOnError: true,
        trust: false,
        strict: 'ignore',
        maxSize: 20,
        maxExpand: 1000,
        output: 'htmlAndMathml'
    };

    // Strips the delimiters around the source: \( \) inline, \[ \] on its own line
    // ($$…$$ inside a paragraph is a span with \[ \], see DisplayMathExtension)
    function source(element) {
        var text = (element.textContent || '').trim();
        var match = /^\\([([])([\s\S]*)\\[)\]]$/.exec(text);
        return match
            ? { tex: match[2].trim(), display: match[1] === '[' }
            : { tex: text, display: false };
    }

    function render(element) {
        var parsed = source(element);
        var tex = parsed.tex;
        var display = element.tagName === 'DIV' || parsed.display;
        if (!tex) {
            return;
        }

        try {
            katex.render(tex, element, Object.assign({ displayMode: display }, options));
            element.classList.add('math-rendered');
        } catch (error) {
            // Shows the source so the reader still sees the formula, with a short reason
            element.textContent = tex;
            element.classList.add('math-error');
            element.title = 'Грешка във формулата: ' + (error && error.message ? error.message : '');
        }
    }

    function renderAll(root) {
        (root || document).querySelectorAll('.sl-markdown .math:not(.math-rendered):not(.math-error)')
            .forEach(render);
    }

    window.SlMarkdownMath = { render: renderAll };

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', function () { renderAll(); });
    } else {
        renderAll();
    }
})();
