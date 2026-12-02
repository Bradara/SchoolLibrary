// Bookmarks in a Markdown document (on top of sl-markdown-reader.js). A bookmark marks a block of the
// document ("mdblock(12)", the same places as the reading position). Signed in, they are kept on the
// server (Resources/Bookmarks, AddBookmark, DeleteBookmark); a visitor keeps them in this browser.
// The button marks the place on the screen, or removes the bookmark that is already there.
(function () {
    'use strict';

    var reader = window.SlMarkdownReader;
    if (!reader) {
        return;
    }

    var viewer = reader.viewer;
    var group = viewer.querySelector('[data-md-bookmarks]');
    var toggle = viewer.querySelector('[data-md-bookmark-toggle]');
    var list = viewer.querySelector('[data-md-bookmark-list]');
    var count = viewer.querySelector('[data-md-bookmark-count]');
    var listUrl = viewer.dataset.mdBookmarksUrl || '';
    var addUrl = viewer.dataset.mdAddBookmarkUrl || '';
    var deleteUrl = viewer.dataset.mdDeleteBookmarkUrl || '';
    var localKey = viewer.dataset.mdBookmarksKey;
    var signedIn = !!listUrl;
    var MAX = 50;

    // { id (server) , cfi: "mdblock(N)", label, percent }
    var bookmarks = [];

    function blockIndex(location) {
        var match = /^mdblock\((0|[1-9][0-9]{0,4})\)$/.exec(location || '');
        return match ? parseInt(match[1], 10) : -1;
    }

    function token() {
        var input = document.querySelector('#sl-md-token input[name="__RequestVerificationToken"]');
        return input ? input.value : '';
    }

    function loadLocal() {
        try {
            var saved = JSON.parse(localStorage.getItem(localKey) || '[]');
            return Array.isArray(saved) ? saved.filter(function (b) { return blockIndex(b.cfi) >= 0; }) : [];
        } catch (e) {
            return [];
        }
    }

    function saveLocal() {
        try {
            localStorage.setItem(localKey, JSON.stringify(bookmarks.map(function (b) {
                return { cfi: b.cfi, label: b.label, percent: b.percent };
            })));
        } catch (e) {
            // a full or blocked storage only loses the bookmark
        }
    }

    function post(url, fields) {
        var body = new FormData();
        Object.keys(fields).forEach(function (name) { body.append(name, fields[name]); });
        body.append('__RequestVerificationToken', token());
        return fetch(url, { method: 'POST', body: body, credentials: 'same-origin' }).then(function (response) {
            return response.json().catch(function () { return {}; }).then(function (data) {
                if (!response.ok || data.ok === false) {
                    throw new Error(data.message || 'Отметката не можа да се запази.');
                }
                return data;
            });
        });
    }

    // The label: the nearest heading above and the first words of the block
    function labelFor(index) {
        var heading = null;
        for (var i = index; i >= 0 && !heading; i--) {
            if (/^H[1-6]$/.test(reader.blocks[i].tagName)) {
                heading = reader.headingText(reader.blocks[i]);
            }
        }

        var block = reader.blocks[index];
        var words = /^H[1-6]$/.test(block.tagName)
            ? ''
            : (block.textContent || '').replace(/\s+/g, ' ').trim().split(' ').slice(0, 8).join(' ');
        var label = [heading, words].filter(Boolean).join(' — ');
        return (label || 'Отметка').slice(0, 200);
    }

    function sort() {
        bookmarks.sort(function (a, b) { return blockIndex(a.cfi) - blockIndex(b.cfi); });
    }

    function currentIndex() {
        return reader.blocks.indexOf(reader.firstVisibleBlock());
    }

    function at(index) {
        return bookmarks.filter(function (b) { return blockIndex(b.cfi) === index; })[0] || null;
    }

    function render() {
        count.textContent = String(bookmarks.length);
        list.replaceChildren();

        if (!bookmarks.length) {
            var empty = document.createElement('li');
            empty.className = 'dropdown-item-text text-body-secondary small';
            empty.textContent = 'Няма отметки. Бутонът с отметката маркира мястото на екрана.';
            list.appendChild(empty);
        }

        bookmarks.forEach(function (bookmark) {
            var item = document.createElement('li');
            item.className = 'd-flex align-items-start';

            var go = document.createElement('button');
            go.type = 'button';
            go.className = 'dropdown-item flex-grow-1';
            go.textContent = bookmark.label;
            go.addEventListener('click', function () {
                var block = reader.blocks[blockIndex(bookmark.cfi)];
                if (block) {
                    reader.showBlock(block);
                    reader.moved();
                }
            });

            var remove = document.createElement('button');
            remove.type = 'button';
            remove.className = 'btn btn-sm btn-link text-danger px-2';
            remove.setAttribute('aria-label', 'Премахни отметката „' + bookmark.label + '“');
            remove.title = 'Премахни';
            remove.innerHTML = '<i class="bi bi-x-lg" aria-hidden="true"></i>';
            remove.addEventListener('click', function (event) {
                event.stopPropagation();
                removeBookmark(bookmark);
            });

            item.append(go, remove);
            list.appendChild(item);
        });

        updateToggle();
    }

    function updateToggle() {
        var marked = !!at(currentIndex());
        toggle.setAttribute('aria-pressed', marked ? 'true' : 'false');
        toggle.classList.toggle('active', marked);
        toggle.querySelector('i').className = marked ? 'bi bi-bookmark-fill' : 'bi bi-bookmark';
        var text = marked ? 'Премахни отметката на това място' : 'Отметка на това място';
        toggle.title = text;
        toggle.setAttribute('aria-label', text);
    }

    function removeBookmark(bookmark) {
        var done = function () {
            bookmarks = bookmarks.filter(function (b) { return b !== bookmark; });
            if (!signedIn) {
                saveLocal();
            }
            render();
        };

        if (signedIn && bookmark.id) {
            post(deleteUrl, { bookmarkId: bookmark.id }).then(done).catch(function () { });
        } else {
            done();
        }
    }

    function addBookmark(index) {
        var bookmark = {
            cfi: 'mdblock(' + index + ')',
            label: labelFor(index),
            percent: reader.blocks.length > 1 ? Math.round(100 * index / (reader.blocks.length - 1)) : 0
        };

        if (!signedIn) {
            if (bookmarks.length >= MAX) {
                return;
            }
            bookmarks.push(bookmark);
            sort();
            saveLocal();
            render();
            return;
        }

        post(addUrl, { cfi: bookmark.cfi, label: bookmark.label, percent: bookmark.percent }).then(function (data) {
            var saved = data.bookmark;
            if (!bookmarks.some(function (b) { return b.id === saved.id; })) {
                bookmarks.push({ id: saved.id, cfi: saved.cfi, label: saved.label, percent: saved.percent });
                sort();
            }
            render();
        }).catch(function (error) {
            toggle.title = error.message;
        });
    }

    toggle.addEventListener('click', function () {
        var index = currentIndex();
        if (index < 0) {
            return;
        }

        var existing = at(index);
        if (existing) {
            removeBookmark(existing);
        } else {
            addBookmark(index);
        }
    });

    // The button shows whether the place on the screen is marked
    var pending = false;
    function onScroll() {
        if (!pending) {
            pending = true;
            requestAnimationFrame(function () {
                pending = false;
                updateToggle();
            });
        }
    }
    window.addEventListener('scroll', onScroll, { passive: true });
    reader.article.addEventListener('scroll', onScroll, { passive: true });
    viewer.addEventListener('click', function () { setTimeout(updateToggle, 50); });

    group.hidden = false;

    if (signedIn) {
        fetch(listUrl, { credentials: 'same-origin' })
            .then(function (response) { return response.ok ? response.json() : []; })
            .then(function (saved) {
                bookmarks = (saved || []).filter(function (b) { return blockIndex(b.cfi) >= 0; });
                sort();
                render();
            })
            .catch(render);
    } else {
        bookmarks = loadLocal();
        sort();
        render();
    }
})();
