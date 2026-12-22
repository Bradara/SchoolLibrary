// The preview page: shows the document as rendered by the server (the site's renderer and sanitizer),
// draws formulas and diagrams with the site's scripts, and refreshes when the file is saved, keeping
// the place on the screen. The HTML comes sanitized from the server; every other text is set as text.
const id = location.pathname.split('/')[2];
const base = `/doc/${id}/`;

const article = document.getElementById('pv-article');
const fileLabel = document.getElementById('pv-file');
const status = document.getElementById('pv-status');
const checks = document.getElementById('pv-checks');
const themeSelect = document.getElementById('pv-theme');
const root = document.documentElement;

// Loaded before the first document is inserted: the module draws the diagrams already on the page when it
// loads, and those would be drawn without the page waiting for them (and seeing their errors)
const diagramsReady = import('/js/sl-markdown-diagrams.js');
let loading = null;
let pending = false;

// ---------- theme (the same key as on the site) ----------
themeSelect.value = root.getAttribute('data-theme') || 'light';
themeSelect.addEventListener('change', () => {
    const theme = themeSelect.value;
    root.setAttribute('data-theme', theme);
    root.setAttribute('data-bs-theme', theme === 'dark' || theme === 'dracula' ? 'dark' : 'light');
    try {
        localStorage.setItem('theme', theme);
    } catch (e) { /* private mode */ }
});

// ---------- the place on the screen across refreshes ----------
const barHeight = () => document.querySelector('.pv-bar').getBoundingClientRect().height;

// A block is recognized by its tag and text, so that text added above it does not move the screen
const signature = (block) => block.tagName + '|' + (block.textContent || '').slice(0, 300);

// The first top-level block that is visible below the bar, and how far below the bar it starts
function captureAnchor() {
    const blocks = [...article.children];
    const top = barHeight();
    for (let i = 0; i < blocks.length; i++) {
        const rect = blocks[i].getBoundingClientRect();
        if (rect.bottom > top) {
            return {
                index: i,
                signature: signature(blocks[i]),
                offset: rect.top - top,
                atEnd: window.scrollY > 0 && window.innerHeight + window.scrollY >= document.body.scrollHeight - 4
            };
        }
    }
    return null;
}

// The block with the same text nearest to the old place, or the block at the old place
function findBlock(anchor) {
    const blocks = [...article.children];
    let best = null;
    blocks.forEach((block, i) => {
        if (signature(block) === anchor.signature
            && (best === null || Math.abs(i - anchor.index) < Math.abs(best - anchor.index))) {
            best = i;
        }
    });
    return blocks[best ?? Math.min(anchor.index, blocks.length - 1)];
}

function restoreAnchor(anchor) {
    if (!anchor || window.scrollY === 0 && anchor.index === 0 && anchor.offset >= 0) {
        return;
    }
    // "instant": the page uses smooth scrolling (Bootstrap), which would slide after every save
    if (anchor.atEnd) {
        window.scrollTo({ top: document.body.scrollHeight, behavior: 'instant' });
        return;
    }
    const block = findBlock(anchor);
    if (block) {
        window.scrollTo({ top: window.scrollY + block.getBoundingClientRect().top - barHeight() - anchor.offset, behavior: 'instant' });
    }
}

// ---------- checks before uploading to the site ----------
function addCheck(list, text, code) {
    const item = document.createElement('li');
    item.append(text);
    if (code) {
        const c = document.createElement('code');
        c.textContent = code;
        item.append(' ', c);
    }
    list.append(item);
}

function showChecks(data) {
    const list = document.createElement('ul');

    article.querySelectorAll('.math-error').forEach((el) =>
        addCheck(list, 'Грешка във формула:', el.textContent.trim().slice(0, 120)));
    article.querySelectorAll('.sl-diagram-error').forEach((el) =>
        addCheck(list, 'Диаграма не може да се начертае' + (el.title ? ': ' + el.title : '.')));
    if (data.graphErrors > 0) {
        addCheck(list, `Графики или чертежи с грешка: ${data.graphErrors} (причината е над всяка).`);
    }
    (data.missingImages || []).forEach((src) => addCheck(list, 'Липсва картинка:', src));
    if (data.localImages && data.localImages.length) {
        addCheck(list, `Картинки от този компютър: ${data.localImages.length}. В сайта ги качете с бутона „Картинка“ в редактора — адресите им ще се сменят:`,
            data.localImages.join(', '));
    }
    (data.warnings || []).forEach((text) => addCheck(list, text));

    checks.replaceChildren();
    if (list.children.length) {
        const title = document.createElement('strong');
        title.textContent = 'Преди качване в SchoolLibrary:';
        checks.append(title, list);
    }
    checks.hidden = !list.children.length;
}

function setStatus(text, kind) {
    status.textContent = text;
    status.className = 'pv-status' + (kind ? ' is-' + kind : '');
}

// ---------- loading ----------
async function render() {
    const anchor = captureAnchor();
    let data;
    try {
        const response = await fetch(base + '_render', { cache: 'no-store' });
        if (!response.ok) {
            setStatus('Документът не е отворен в прегледа — отворете го пак от Kate.', 'down');
            return;
        }
        data = await response.json();
    } catch (e) {
        setStatus('Прегледът е спрян — пуснете го пак от Kate.', 'down');
        return;
    }

    document.title = `${data.fileName} — преглед`;
    fileLabel.textContent = data.fileName;
    fileLabel.title = data.path;

    if (data.error) {
        setStatus(data.error, 'down');
        return;
    }

    await diagramsReady;
    article.innerHTML = data.html;
    if (window.SlMarkdownMath) {
        window.SlMarkdownMath.render(document);
    }
    restoreAnchor(anchor);
    showChecks(data);

    const length = new Intl.NumberFormat('bg-BG').format(data.length);
    setStatus(data.draft ? `Незаписани промени · ${length} знака` : `Записан в ${data.updated} · ${length} знака`, 'fresh');
    setTimeout(() => status.classList.remove('is-fresh'), 1500);

    if (article.querySelector('pre.mermaid')) {
        await window.SlMarkdownDiagrams.render(document);
        restoreAnchor(anchor);
        showChecks(data);
    }
}

// A save during a refresh refreshes once more afterwards
async function refresh() {
    if (loading) {
        pending = true;
        return;
    }
    loading = render();
    try {
        await loading;
    } finally {
        loading = null;
        if (pending) {
            pending = false;
            refresh();
        }
    }
}

// ---------- live updates ----------
let down = false;
const events = new EventSource(base + '_events');
events.addEventListener('change', refresh);
events.onopen = () => {
    if (down) {
        down = false;
        refresh();
    }
};
events.onerror = () => {
    down = true;
    setStatus('Няма връзка с прегледа — пуснете го пак от Kate.', 'down');
};

refresh();
