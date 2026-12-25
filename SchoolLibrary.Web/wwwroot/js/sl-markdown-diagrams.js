// Draws the Mermaid diagrams of a Markdown document (ES module).
// The server (Markdig) writes a ```mermaid block as <pre class="mermaid">source</pre>; the source is
// read with textContent, so it is always plain text. securityLevel "strict" encodes HTML in the
// labels, turns off click handlers and sanitizes the SVG. Mermaid itself is imported only when there is
// a diagram to draw, and it loads only the code of the diagram types in use.
// The page's diagrams are drawn at load; the editor's preview calls window.SlMarkdownDiagrams.render(root)
// after each update; sl-document-cover.js draws its picture always in the light colors.
const mermaidUrl = new URL('../lib/mermaid/mermaid.esm.min.mjs', import.meta.url);

const html = document.documentElement;
const isDark = () => html.getAttribute('data-bs-theme') === 'dark';

// Every diagram on the page: its source and the element that shows the drawing (or the error)
let diagrams = [];
let counter = 0;
let mermaidPromise = null;
let configuredDark = null;

// A diagram never loads anything from another site (the reader's browser would contact it) and
// never links anywhere: pictures and embedded content are removed, links lose their address (the
// <a> itself stays, it positions the node), and CSS url(...) other than "#id" is dropped
const externalUrl = /url\(\s*(?!['"]?#)[^)]*\)/gi;

function stripExternal(figure) {
    figure.querySelectorAll('img, image, iframe, object, embed, video, audio').forEach((el) => el.remove());
    figure.querySelectorAll('a').forEach((a) => {
        a.removeAttribute('href');
        a.removeAttribute('xlink:href');
        a.removeAttributeNS('http://www.w3.org/1999/xlink', 'href');
    });
    figure.querySelectorAll('style').forEach((style) => {
        style.textContent = style.textContent.replace(externalUrl, 'none');
    });
    figure.querySelectorAll('[style]').forEach((el) => {
        const value = el.getAttribute('style');
        if (externalUrl.test(value)) {
            el.setAttribute('style', value.replace(externalUrl, 'none'));
        }
        externalUrl.lastIndex = 0;
    });
}

function showError(figure, source, error) {
    figure.replaceChildren();
    figure.classList.add('sl-diagram-error');

    const message = document.createElement('p');
    message.className = 'sl-diagram-message';
    message.textContent = 'Диаграмата не може да се начертае. Проверете записа ѝ.';

    const details = document.createElement('pre');
    details.textContent = source;

    figure.append(message, details);
    figure.title = error && error.message ? error.message.split('\n')[0] : '';
}

function loadMermaid() {
    mermaidPromise ??= import(mermaidUrl.href).then((module) => module.default);
    return mermaidPromise;
}

function configure(mermaid, dark) {
    if (configuredDark === dark) {
        return;
    }

    configuredDark = dark;
    mermaid.initialize({
        startOnLoad: false,
        securityLevel: 'strict',
        theme: configuredDark ? 'dark' : 'default',
        fontFamily: getComputedStyle(document.body).fontFamily,
        maxTextSize: 20000,
        maxEdges: 500,
        suppressErrorRendering: true,
        // "strict" sanitizes labels with DOMPurify but would keep an <img> (the reader's browser
        // would then load it from another site): such tags are forbidden outright
        dompurifyConfig: {
            FORBID_TAGS: ['img', 'image', 'picture', 'source', 'video', 'audio', 'iframe', 'object',
                'embed', 'link', 'style', 'form', 'input', 'button'],
            FORBID_ATTR: ['style', 'srcset', 'background', 'poster']
        }
    });
}

async function draw(mermaid, items, dark = isDark()) {
    configure(mermaid, dark);

    for (const { source, figure } of items) {
        if (!source || !figure.isConnected) {
            continue;
        }

        try {
            const { svg } = await mermaid.render('sl-diagram-' + (++counter), source);
            figure.classList.remove('sl-diagram-error');
            figure.removeAttribute('title');
            figure.innerHTML = svg;
            stripExternal(figure);
        } catch (error) {
            showError(figure, source, error);
        }
    }
}

/**
 * Draws the diagrams inside root (a ".sl-markdown" element or the whole document) in the colors of the theme, or
 * always in the light ones.
 */
async function render(root = document, { light = false } = {}) {
    const items = [...root.querySelectorAll('.sl-markdown pre.mermaid')]
        .map((pre) => {
            const figure = document.createElement('div');
            figure.className = 'sl-diagram';
            pre.replaceWith(figure);
            // The reader of a document keeps its top-level blocks in a list (places, bookmarks, highlights,
            // read aloud): the figure takes the place of the code block there too
            const blocks = window.SlMarkdownReader && window.SlMarkdownReader.blocks;
            const index = blocks ? blocks.indexOf(pre) : -1;
            if (index >= 0) {
                blocks[index] = figure;
            }
            return { source: (pre.textContent || '').trim(), figure };
        });

    // Diagrams of an earlier preview are gone from the page
    diagrams = diagrams.filter((d) => d.figure.isConnected).concat(items);

    if (!items.length) {
        return;
    }

    try {
        await draw(await loadMermaid(), items, light ? false : isDark());
    } catch (error) {
        items.forEach(({ source, figure }) => showError(figure, source, error));
    }
}

window.SlMarkdownDiagrams = { render };

// The site's theme switcher changes data-bs-theme: draw again in the matching colors
new MutationObserver(() => {
    if (mermaidPromise && configuredDark !== null && configuredDark !== isDark()) {
        diagrams = diagrams.filter((d) => d.figure.isConnected);
        mermaidPromise.then((mermaid) => draw(mermaid, diagrams));
    }
}).observe(html, { attributes: true, attributeFilter: ['data-bs-theme'] });

render();
