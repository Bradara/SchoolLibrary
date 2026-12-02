// The reader of a Markdown document on its page (Resources/Details): a contents menu made from the
// headings, a "whole document / by chapter" view and the place where the reader stopped.
// The place is the number of a block of the document (a paragraph, heading, list, table, …), saved as
// "mdblock(N)" (MarkdownLocation on the server) for a signed-in user, in localStorage for a visitor.
// The page never jumps by itself: a "Продължи от …" button takes the reader back, and the place is saved
// only after the reader has moved through the document.
// Without JavaScript the document is shown whole, as before.
(function () {
    'use strict';

    var viewer = document.querySelector('[data-md-reader]');
    var article = viewer && viewer.querySelector('[data-md-article]');
    if (!article) {
        return;
    }

    var tocMenu = viewer.querySelector('[data-md-toc-menu]');
    var toc = viewer.querySelector('[data-md-toc]');
    var modes = viewer.querySelector('[data-md-modes]');
    var chapterLabel = viewer.querySelector('[data-md-chapter-label]');
    var chapterNav = viewer.querySelector('[data-md-chapter-nav]');
    var continueButton = viewer.querySelector('[data-md-continue]');
    var syncStatus = viewer.querySelector('[data-md-sync]');
    var MODE_KEY = 'sl-md-view-mode';

    function load(key) {
        try {
            return localStorage.getItem(key);
        } catch (e) {
            return null;
        }
    }

    function store(key, value) {
        try {
            localStorage.setItem(key, value);
        } catch (e) {
            // a full or blocked storage only loses the setting
        }
    }

    // ---------- blocks and headings ----------

    // The top-level elements of the document, in order; they are the places a position points to
    var blocks = Array.prototype.slice.call(article.children);
    if (!blocks.length) {
        return;
    }

    var headings = blocks.filter(function (block) { return /^H[1-3]$/.test(block.tagName); });
    headings.forEach(function (heading, index) {
        // Ids are given here, not by the server: the sanitizer keeps no ids from the document
        heading.id = 'md-h-' + index;
    });

    function headingText(heading) {
        return (heading.textContent || '').replace(/\s+/g, ' ').trim();
    }

    // ---------- chapters ----------

    // Chapters start at the highest heading level used at least twice (usually ## under one # title);
    // the text before the first one is the chapter "Начало"
    var chapterLevel = [1, 2, 3].filter(function (level) {
        return blocks.filter(function (b) { return b.tagName === 'H' + level; }).length >= 2;
    })[0];

    var chapters = [];
    if (chapterLevel) {
        blocks.forEach(function (block) {
            if (block.tagName === 'H' + chapterLevel || !chapters.length) {
                var section = document.createElement('section');
                section.className = 'sl-md-chapter';
                var isHeading = block.tagName === 'H' + chapterLevel;
                chapters.push({ section: section, title: isHeading ? headingText(block) : 'Начало' });
                article.insertBefore(section, block);
            }
            chapters[chapters.length - 1].section.appendChild(block);
        });
    }

    var mode = chapters.length >= 2 && load(MODE_KEY) === 'chapters' ? 'chapters' : 'all';
    var current = 0;

    function chapterOf(element) {
        for (var i = 0; i < chapters.length; i++) {
            if (chapters[i].section.contains(element)) {
                return i;
            }
        }
        return 0;
    }

    function showChapters() {
        var byChapter = mode === 'chapters';
        chapters.forEach(function (chapter, index) {
            chapter.section.hidden = byChapter && index !== current;
        });

        chapterNav.hidden = !byChapter;
        if (byChapter) {
            var prev = chapterNav.querySelector('[data-md-prev]');
            var next = chapterNav.querySelector('[data-md-next]');
            prev.disabled = current === 0;
            next.disabled = current === chapters.length - 1;
            prev.querySelector('[data-md-prev-label]').textContent = current > 0 ? chapters[current - 1].title : 'Предишна глава';
            next.querySelector('[data-md-next-label]').textContent = current < chapters.length - 1 ? chapters[current + 1].title : 'Следваща глава';
            // The chapter's own title: the text before the first chapter is chapter 1, "Начало"
            chapterLabel.textContent = chapters[current].title + ' (' + (current + 1) + ' от ' + chapters.length + ')';
        } else {
            chapterLabel.textContent = '';
        }

        modes.querySelectorAll('[data-md-mode]').forEach(function (button) {
            button.setAttribute('aria-pressed', button.dataset.mdMode === mode ? 'true' : 'false');
            button.classList.toggle('active', button.dataset.mdMode === mode);
        });
    }

    // Brings a block into view (opening its chapter first)
    function showBlock(block) {
        if (mode === 'chapters') {
            var chapter = chapterOf(block);
            if (chapter !== current) {
                current = chapter;
                showChapters();
            }
        }
        block.scrollIntoView({ block: 'start' });
    }

    function goToChapter(index) {
        current = Math.max(0, Math.min(chapters.length - 1, index));
        showChapters();
        article.scrollIntoView({ block: 'start' });
        article.scrollTop = 0;
        moved();
    }

    if (chapters.length >= 2) {
        modes.hidden = false;
        modes.addEventListener('click', function (event) {
            var button = event.target.closest('[data-md-mode]');
            if (!button || button.dataset.mdMode === mode) {
                return;
            }

            // The reader stays at the same place when the view changes
            var place = firstVisibleBlock();
            mode = button.dataset.mdMode;
            store(MODE_KEY, mode);
            if (mode === 'chapters') {
                current = chapterOf(place);
            }
            showChapters();
            if (place) {
                place.scrollIntoView({ block: 'start' });
            }
        });

        chapterNav.querySelector('[data-md-prev]').addEventListener('click', function () { goToChapter(current - 1); });
        chapterNav.querySelector('[data-md-next]').addEventListener('click', function () { goToChapter(current + 1); });
    }

    // ---------- contents ----------

    if (headings.length >= 2) {
        var top = Math.min.apply(null, headings.map(function (h) { return Number(h.tagName[1]); }));
        headings.forEach(function (heading) {
            var item = document.createElement('li');
            var button = document.createElement('button');
            button.type = 'button';
            button.className = 'dropdown-item sl-md-toc-level-' + (Number(heading.tagName[1]) - top);
            button.textContent = headingText(heading) || '—';
            button.addEventListener('click', function () {
                showBlock(heading);
                moved();
            });
            item.appendChild(button);
            toc.appendChild(item);
        });
        tocMenu.hidden = false;
    }

    // ---------- the place where the reader stopped ----------

    var key = viewer.dataset.mdKey;
    var saveUrl = viewer.dataset.mdSaveUrl || '';
    var serverLocation = viewer.dataset.mdPosition || '';
    var savedLocation = serverLocation;
    var started = false;
    var timer = 0;

    function blockOf(location) {
        var match = /^mdblock\((0|[1-9][0-9]{0,4})\)$/.exec(location || '');
        return match ? parseInt(match[1], 10) : -1;
    }

    // The first block whose bottom is below the top of what can be seen: below the reader's bar, which
    // stays at the top of the page, and below the top of the document's own box (on full screen)
    var bar = viewer.querySelector('.sl-viewer-bar');

    function firstVisibleBlock() {
        var limit = Math.max(0, article.getBoundingClientRect().top, bar ? bar.getBoundingClientRect().bottom : 0) + 8;
        for (var i = 0; i < blocks.length; i++) {
            if (blocks[i].offsetParent === null) {
                continue;
            }
            if (blocks[i].getBoundingClientRect().bottom > limit) {
                return blocks[i];
            }
        }
        return blocks[blocks.length - 1];
    }

    function token() {
        var input = document.querySelector('#sl-md-token input[name="__RequestVerificationToken"]');
        return input ? input.value : '';
    }

    function showStatus(ok) {
        if (!syncStatus) {
            return;
        }
        var icon = document.createElement('i');
        icon.className = ok ? 'bi bi-cloud-check' : 'bi bi-cloud-slash text-warning';
        syncStatus.title = ok
            ? 'Докъдето сте стигнали, се пази в профила ви — продължете от всяко устройство.'
            : 'Мястото не можа да се запази в профила ви. Ще опитаме отново.';
        syncStatus.replaceChildren(icon);
    }

    function current$() {
        var block = blocks.indexOf(firstVisibleBlock());
        return {
            location: 'mdblock(' + Math.max(0, block) + ')',
            percent: blocks.length > 1 ? Math.round(100 * Math.max(0, block) / (blocks.length - 1)) : 0
        };
    }

    function save(keepalive) {
        clearTimeout(timer);
        if (!started) {
            return;
        }

        var position = current$();

        // A visitor keeps the place in this browser; a signed-in reader's place is in the profile only,
        // so the next person at the same computer does not get it
        if (!saveUrl) {
            store(key, position.location);
            return;
        }

        if (!token() || position.location === savedLocation) {
            return;
        }

        var body = new FormData();
        body.append('location', position.location);
        body.append('percent', String(position.percent));
        body.append('__RequestVerificationToken', token());

        fetch(saveUrl, { method: 'POST', body: body, credentials: 'same-origin', keepalive: !!keepalive })
            .then(function (response) {
                if (response.ok) {
                    savedLocation = position.location;
                }
                showStatus(response.ok);
            })
            .catch(function () { showStatus(false); });
    }

    // The reader moved: the place is saved a moment later
    function moved() {
        started = true;
        continueButton.hidden = true;
        clearTimeout(timer);
        timer = setTimeout(function () { save(false); }, 1500);
    }

    // Only the reader's own scrolling counts (not the page loading, and only while the document is on screen)
    function scrolled() {
        var rect = article.getBoundingClientRect();
        if (rect.bottom > 0 && rect.top < window.innerHeight) {
            moved();
        }
    }

    window.addEventListener('scroll', scrolled, { passive: true });
    article.addEventListener('scroll', scrolled, { passive: true });

    document.addEventListener('visibilitychange', function () {
        if (document.visibilityState === 'hidden') {
            save(true);
        }
    });
    window.addEventListener('pagehide', function () { save(true); });

    if (saveUrl) {
        showStatus(true);
    }

    // The server place wins (it may come from another device); a place kept in this browser as a visitor
    // is offered when there is none, and moves to the server once the reader goes on
    var startBlock = blockOf(serverLocation);
    if (startBlock < 0) {
        startBlock = blockOf(load(key));
    }

    if (startBlock > 0 && startBlock < blocks.length) {
        var target = blocks[startBlock];
        // The nearest heading above the place names it
        var named = null;
        for (var i = startBlock; i >= 0 && !named; i--) {
            if (/^H[1-6]$/.test(blocks[i].tagName)) {
                named = blocks[i];
            }
        }

        continueButton.querySelector('[data-md-continue-label]').textContent =
            'Продължи от: ' + (named ? headingText(named) : 'мястото, докъдето стигнахте');
        continueButton.hidden = false;
        continueButton.addEventListener('click', function () {
            showBlock(target);
            moved();
        });
    }

    if (mode === 'chapters' && startBlock > 0 && startBlock < blocks.length) {
        // By chapter, the saved chapter is the one open
        current = chapterOf(blocks[startBlock]);
    }

    showChapters();

    // For the next steps of the reader (bookmarks, search, reading aloud)
    window.SlMarkdownReader = {
        viewer: viewer,
        article: article,
        blocks: blocks,
        showBlock: showBlock,
        firstVisibleBlock: firstVisibleBlock,
        // After a jump: the place is saved as if the reader had scrolled there
        moved: moved,
        headingText: headingText
    };
})();
