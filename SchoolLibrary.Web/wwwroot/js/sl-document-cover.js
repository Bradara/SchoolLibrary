// The picture of a Markdown document for its card: the beginning of the real document (title, text, formulas,
// diagrams, graphs, pictures), drawn in the browser as a JPEG. When the first figure is further down, it is shown
// next to the text. The server renders and sanitizes the Markdown (PreviewMarkdown, as in the editor); the page is
// laid out off the screen in the light colors, copied into an SVG <foreignObject> together with the styles, fonts and
// pictures it uses, and painted on a canvas. Nothing is loaded from another site. The server checks the picture
// (type from the bytes, size).
// Used by the editor (drawn when the form is sent), the upload form (window.SlDocumentCover, for sl-epub-metadata.js)
// and the administration page for the documents saved before (sl-document-covers-admin.js).
const WIDTH = 640;                    // pixels; 16:9 as the pictures of the cards
const HEIGHT = 360;
const MAX_BYTES = 300 * 1024;         // as ResourceCovers.MaxDrawnCoverBytes on the server
const MAX_TEXT = 60000;               // characters looked at: only the beginning is drawn
const MAX_BLOCKS = 30;
const TIMEOUT = 10000;                // a document is saved without a picture rather than late
const QUALITIES = [0.85, 0.7, 0.5];
const XHTML = "http://www.w3.org/1999/xhtml";
const FIGURE = "img, figure.sl-graph, pre.mermaid";

const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

// ---------- the parts the page may not have loaded ----------

function loadScript(url) {
    return new Promise((resolve, reject) => {
        const script = document.createElement("script");
        script.src = url;
        script.onload = resolve;
        script.onerror = reject;
        document.head.append(script);
    });
}

function loadCss(url) {
    return new Promise((resolve, reject) => {
        const link = document.createElement("link");
        link.rel = "stylesheet";
        link.href = url;
        link.onload = resolve;
        link.onerror = reject;
        document.head.append(link);
    });
}

let mathLoading = null;

function loadMath() {
    if (window.SlMarkdownMath) {
        return Promise.resolve();
    }
    const lib = (path) => new URL("../lib/katex/" + path, import.meta.url).href;
    mathLoading ??= Promise.all([
        loadCss(lib("katex.min.css")),
        loadScript(lib("katex.min.js"))
            .then(() => loadScript(lib("contrib/mhchem.min.js")))
            .then(() => loadScript(new URL("sl-markdown-math.js", import.meta.url).href))
    ]);
    return mathLoading;
}

// ---------- the page ----------

function toDataUrl(blob) {
    return new Promise((resolve, reject) => {
        const reader = new FileReader();
        reader.onload = () => resolve(reader.result);
        reader.onerror = reject;
        reader.readAsDataURL(blob);
    });
}

// The pictures are put into the page itself; one that cannot be read is left out
async function embedPictures(root) {
    await Promise.all([...root.querySelectorAll("img")].map(async (img) => {
        try {
            const response = await fetch(img.dataset.coverSrc, { credentials: "same-origin" });
            const blob = await response.blob();
            if (!response.ok || !blob.type.startsWith("image/")) {
                throw new Error("not a picture");
            }
            img.src = await toDataUrl(blob);
            await img.decode();
        } catch {
            img.remove();
        }
    }));
}

function isOwn(src) {
    try {
        return new URL(src, location.href).origin === location.origin;
    } catch {
        return false;
    }
}

// The beginning of the document, and its first figure in a wrapper that can be moved next to the text
function build(html) {
    const template = document.createElement("template"); // inert: nothing is loaded from it
    template.innerHTML = html;
    const content = template.content;
    content.querySelectorAll("img").forEach((img) => {
        const src = img.getAttribute("src") || "";
        if (!isOwn(src)) {
            img.remove();
            return;
        }
        img.dataset.coverSrc = src;
        img.removeAttribute("src");
    });

    const figure = content.querySelector(FIGURE);
    let wrapper = null;
    if (figure) {
        wrapper = document.createElement(figure.matches("img") ? "span" : "div");
        wrapper.className = "cover-figure";
        figure.replaceWith(wrapper);
        wrapper.append(figure);
    }

    const article = document.createElement("article");
    article.className = "sl-markdown";
    const side = document.createElement("div");
    side.className = "sl-markdown cover-side";
    article.append(...[...content.children].slice(0, MAX_BLOCKS));
    if (wrapper && !article.contains(wrapper)) {
        side.append(wrapper);
    }

    const page = document.createElement("div");
    page.className = "sl-document-cover";
    page.dataset.bsTheme = "light";
    page.append(article, side);
    return { page, article, side, wrapper };
}

function layOut({ page, article, side, wrapper }) {
    if (!wrapper || !wrapper.isConnected || !wrapper.childElementCount) {
        side.remove();
        return;
    }
    const top = page.getBoundingClientRect().top;
    const box = wrapper.getBoundingClientRect();
    const seen = Math.min(HEIGHT, box.bottom - top) - (box.top - top);
    if (side.contains(wrapper) || seen < box.height * 0.7) {
        side.append(wrapper);
        page.classList.add("has-side");
    } else {
        side.remove();
    }

    // What is below the edge is not needed
    [...article.children].forEach((block) => {
        if (block.getBoundingClientRect().top - top > HEIGHT) {
            block.remove();
        }
    });
}

// ---------- the styles in use ----------

function matches(root, selector) {
    if (/(^|,)\s*(:root|html|body|\*|\[data-bs-theme)/.test(selector)) {
        return true;
    }
    const plain = selector.replace(/::?(before|after|marker|first-letter|first-line)\b/g, "");
    try {
        return root.querySelector(plain) !== null;
    } catch {
        return false;
    }
}

function collectRules(rules, root, used, base) {
    for (const rule of rules) {
        if (rule instanceof CSSStyleRule) {
            if (matches(root, rule.selectorText)) {
                used.css.push(rule.cssText);
            }
        } else if (rule instanceof CSSMediaRule) {
            if (matchMedia(rule.conditionText).matches) {
                collectRules(rule.cssRules, root, used, base);
            }
        } else if (rule instanceof CSSFontFaceRule) {
            used.fonts.push({ rule, base });
        }
    }
}

const fontCache = new Map();

async function fontFace({ rule, base }) {
    const url = /url\(["']?([^"')]+)["']?\)/.exec(rule.style.getPropertyValue("src"));
    if (!url) {
        return "";
    }
    const address = new URL(url[1], base).href;
    if (!fontCache.has(address)) {
        fontCache.set(address, fetch(address).then((r) => r.blob()).then(toDataUrl));
    }
    const property = (name) => rule.style.getPropertyValue(name);
    return `@font-face{font-family:${property("font-family")};font-weight:${property("font-weight") || "normal"};`
        + `font-style:${property("font-style") || "normal"};src:url("${await fontCache.get(address)}")}`;
}

async function stylesOf(page) {
    const used = { css: [], fonts: [] };
    for (const sheet of document.styleSheets) {
        let rules;
        try {
            rules = sheet.cssRules;
        } catch {
            continue; // from another site
        }
        collectRules(rules, page.parentElement, used, sheet.href || location.href);
    }

    // Only the formulas bring their own fonts; each face that some element of the page uses
    const faces = new Set();
    const nameOf = (family) => family.split(",")[0].replace(/["']/g, "").trim();
    page.querySelectorAll(".katex, .katex *").forEach((element) => {
        const style = getComputedStyle(element);
        faces.add([nameOf(style.fontFamily), style.fontWeight, style.fontStyle].join("|"));
    });
    const weight = (value) => ({ "": "400", normal: "400", bold: "700" })[value] ?? value;
    const fonts = await Promise.all(used.fonts
        .filter(({ rule: { style } }) => faces.has([nameOf(style.getPropertyValue("font-family")),
            weight(style.getPropertyValue("font-weight")), style.getPropertyValue("font-style") || "normal"].join("|")))
        .map(fontFace));
    return fonts.join("\n") + used.css.join("\n");
}

// ---------- the picture ----------

async function paint(page, css) {
    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    svg.setAttribute("width", WIDTH);
    svg.setAttribute("height", HEIGHT);
    svg.setAttribute("style", "font-size:" + getComputedStyle(document.documentElement).fontSize);
    const area = document.createElementNS("http://www.w3.org/2000/svg", "foreignObject");
    area.setAttribute("width", WIDTH);
    area.setAttribute("height", HEIGHT);
    const style = document.createElementNS(XHTML, "style");
    style.textContent = css;
    area.append(style, page.cloneNode(true));
    svg.append(area);

    // Characters that XML does not allow would break the whole picture
    const xml = new XMLSerializer().serializeToString(svg).replace(/[\u0000-\u0008\u000b\u000c\u000e-\u001f]/g, "");
    const image = new Image(WIDTH, HEIGHT);
    image.src = "data:image/svg+xml;charset=utf-8," + encodeURIComponent(xml);
    await image.decode();

    const canvas = document.createElement("canvas");
    canvas.width = WIDTH;
    canvas.height = HEIGHT;
    const context = canvas.getContext("2d");
    context.fillStyle = "#fff";
    context.fillRect(0, 0, WIDTH, HEIGHT);
    context.drawImage(image, 0, 0, WIDTH, HEIGHT);
    for (const quality of QUALITIES) {
        const blob = await new Promise((resolve) => canvas.toBlob(resolve, "image/jpeg", quality));
        if (blob && blob.size <= MAX_BYTES) {
            return blob;
        }
    }
    return null;
}

async function drawHtml(html, signal) {
    const parts = build(html);
    if (!parts.article.childElementCount && !parts.wrapper) {
        return null;
    }
    // Loaded before the page is in the document: the module draws at once what it finds there, and nobody would wait
    if (parts.page.querySelector("pre.mermaid") && !window.SlMarkdownDiagrams) {
        await import(new URL("sl-markdown-diagrams.js", import.meta.url).href);
    }
    const stage = document.createElement("div");
    stage.className = "sl-document-cover-stage";
    stage.setAttribute("aria-hidden", "true");
    stage.inert = true;
    stage.append(parts.page);
    document.body.append(stage);
    try {
        await embedPictures(stage);
        if (stage.querySelector(".math")) {
            await loadMath();
            window.SlMarkdownMath.render(stage);
            await document.fonts.ready;
        }
        if (stage.querySelector("pre.mermaid")) {
            await window.SlMarkdownDiagrams.render(stage, { light: true });
        }
        if (signal.aborted) {
            return null;
        }
        layOut(parts);
        return await paint(parts.page, await stylesOf(parts.page));
    } finally {
        stage.remove();
    }
}

/** The picture of a Markdown text (a Blob), or null when it cannot be drawn or takes too long. Never throws. */
export async function drawMarkdown(markdown, previewUrl, token) {
    const text = markdown.slice(0, MAX_TEXT);
    if (!text.trim()) {
        return null;
    }
    const abort = new AbortController();
    const draw = async () => {
        const body = new FormData();
        body.append("markdown", text);
        body.append("__RequestVerificationToken", token);
        const response = await fetch(previewUrl, { method: "POST", body, credentials: "same-origin", signal: abort.signal });
        return response.ok && !response.redirected ? drawHtml(await response.text(), abort.signal) : null;
    };
    try {
        return await Promise.race([draw(), wait(TIMEOUT).then(() => { abort.abort(); return null; })]);
    } catch {
        return null;
    }
}

const tokenOf = (form) => form.querySelector('input[name="__RequestVerificationToken"]')?.value ?? "";

// The upload form: sl-epub-metadata.js asks for the picture of a chosen .md file
window.SlDocumentCover = {
    read: async (file, form) => drawMarkdown(await file.slice(0, MAX_TEXT * 4).text(), form.dataset.previewUrl, tokenOf(form))
};

// The editor: the form waits for the picture of the text being sent, then goes on as usual (its own checks included)
const form = document.querySelector("form[data-document-cover]");
if (form) {
    const cover = form.querySelector('input[type="file"][name="Cover"]');
    const text = form.querySelector("textarea[data-markdown-editor]");
    const status = form.querySelector("[data-markdown-status]");
    let drawn = null; // the text whose picture is in the form
    let busy = false;

    document.addEventListener("submit", async (event) => {
        if (event.target !== form || (!busy && (drawn === text.value || !text.value.trim()))) {
            return;
        }
        event.preventDefault();
        event.stopImmediatePropagation();
        if (busy) {
            return;
        }

        busy = true;
        const value = text.value;
        status.textContent = "Прави се миниатюра на документа…";
        const picture = await drawMarkdown(value, form.dataset.previewUrl, tokenOf(form));
        const files = new DataTransfer();
        if (picture) {
            files.items.add(new File([picture], "cover.jpg", { type: "image/jpeg" }));
        }
        cover.files = files.files;
        drawn = value;
        busy = false;
        status.textContent = "";
        form.requestSubmit(event.submitter);
    }, true);
}
