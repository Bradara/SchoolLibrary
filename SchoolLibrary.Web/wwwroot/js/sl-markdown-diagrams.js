// Draws the Mermaid diagrams of a Markdown document (ES module, loaded only when the page has one).
// The server (Markdig) writes a ```mermaid block as <pre class="mermaid">source</pre>; the source is
// read with textContent, so it is always plain text. securityLevel "strict" encodes HTML in the
// labels, turns off click handlers and sanitizes the SVG. Mermaid itself loads only the code of the
// diagram types the page uses.
const mermaidUrl = new URL('../lib/mermaid/mermaid.esm.min.mjs', import.meta.url);

const root = document.documentElement;
const isDark = () => root.getAttribute('data-bs-theme') === 'dark';

// Each diagram: its source and the element that shows the drawing (or the error)
const diagrams = [...document.querySelectorAll('.sl-markdown pre.mermaid')].map((pre) => {
    const figure = document.createElement('div');
    figure.className = 'sl-diagram';
    pre.replaceWith(figure);
    return { source: (pre.textContent || '').trim(), figure };
});

let counter = 0;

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

async function drawAll(mermaid) {
    mermaid.initialize({
        startOnLoad: false,
        securityLevel: 'strict',
        theme: isDark() ? 'dark' : 'default',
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

    for (const { source, figure } of diagrams) {
        if (!source) {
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

if (diagrams.length) {
    try {
        const { default: mermaid } = await import(mermaidUrl.href);
        await drawAll(mermaid);

        // The site's theme switcher changes data-bs-theme: draw again in the matching colors
        let lastDark = isDark();
        new MutationObserver(() => {
            if (isDark() !== lastDark) {
                lastDark = isDark();
                drawAll(mermaid);
            }
        }).observe(root, { attributes: true, attributeFilter: ['data-bs-theme'] });
    } catch (error) {
        diagrams.forEach(({ source, figure }) => showError(figure, source, error));
    }
}
