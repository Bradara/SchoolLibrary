// Draws the formulas and diagrams of the questions written in Markdown (div.sl-question-md).
// The HTML is rendered and sanitized on the server; KaTeX and Mermaid are loaded only on a page that
// shows such a question with a formula or a diagram, the same way as on a document's page.
(function () {
    'use strict';

    var script = document.currentScript;

    function addScript(src) {
        return new Promise(function (resolve, reject) {
            var element = document.createElement('script');
            element.src = src;
            element.onload = resolve;
            element.onerror = reject;
            document.head.appendChild(element);
        });
    }

    function loadMath() {
        var link = document.createElement('link');
        link.rel = 'stylesheet';
        link.href = script.dataset.katexCss;
        document.head.appendChild(link);

        // mhchem and sl-markdown-math.js need KaTeX; sl-markdown-math.js draws the page when it loads
        addScript(script.dataset.katex)
            .then(function () { return addScript(script.dataset.mhchem); })
            .then(function () { return addScript(script.dataset.math); })
            .catch(function () { /* the formulas stay as their source */ });
    }

    function start() {
        if (document.querySelector('.sl-question-md .math') && !window.SlMarkdownMath) {
            loadMath();
        }

        if (document.querySelector('.sl-question-md pre.mermaid') && !window.SlMarkdownDiagrams) {
            var module = document.createElement('script');
            module.type = 'module';
            module.src = script.dataset.diagrams;
            document.head.appendChild(module);
        }
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', start);
    } else {
        start();
    }
})();
