// The page for the picture of a resource: a chosen, pasted or dropped picture is made smaller in the browser, shown in
// the place of the present one, and put into the file field of the form. The server checks it again.
(function () {
    'use strict';

    var form = document.querySelector('[data-picture-form]');
    if (!form) return;

    var MAX_SIDE = 960; // the card shows it at 300–400 px (sharp on any screen)
    var TYPES = ['image/png', 'image/jpeg', 'image/webp'];

    var input = form.querySelector('input[type="file"]');
    var submit = form.querySelector('[type="submit"]');
    var error = form.querySelector('[data-picture-error]');
    var flag = form.querySelector('[data-page-shot-flag]');
    var preview = document.querySelector('[data-picture-preview]');
    var thumb = preview.querySelector('.item-thumb');
    var caption = preview.querySelector('[data-picture-caption]');
    var original = { html: thumb.innerHTML, className: thumb.className, caption: caption.textContent };
    var shown = null;
    var latest = 0; // a later choice wins over one still being read

    form.querySelector('[data-picture-js]').hidden = false;

    function smaller(file) {
        return createImageBitmap(file, { imageOrientation: 'from-image' }).then(function (bitmap) {
            var scale = Math.min(1, MAX_SIDE / Math.max(bitmap.width, bitmap.height));
            var canvas = document.createElement('canvas');
            canvas.width = Math.max(1, Math.round(bitmap.width * scale));
            canvas.height = Math.max(1, Math.round(bitmap.height * scale));
            var context = canvas.getContext('2d');
            context.fillStyle = '#fff'; // a transparent picture gets a white background
            context.fillRect(0, 0, canvas.width, canvas.height);
            context.imageSmoothingQuality = 'high';
            context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
            bitmap.close();
            return new Promise(function (resolve, reject) {
                canvas.toBlob(function (blob) { blob ? resolve(blob) : reject(new Error('no picture')); }, 'image/jpeg', 0.85);
            });
        });
    }

    function show(blob) {
        if (shown) URL.revokeObjectURL(shown);
        shown = blob ? URL.createObjectURL(blob) : null;
        if (!blob) {
            thumb.innerHTML = original.html;
            thumb.className = original.className;
            caption.textContent = original.caption;
            return;
        }
        thumb.textContent = '';
        thumb.classList.add('has-cover');
        ['cover-bg', 'cover'].forEach(function (name) {
            var image = document.createElement('img');
            image.className = name;
            image.alt = '';
            image.src = shown;
            thumb.appendChild(image);
        });
        caption.textContent = 'Новата картинка — още не е запазена.';
    }

    function setFile(blob) {
        var files = new DataTransfer();
        if (blob) files.items.add(new File([blob], 'picture.jpg', { type: 'image/jpeg' }));
        input.files = files.files;
    }

    function refuse(message) {
        setFile(null);
        show(null);
        error.textContent = message;
        error.hidden = false;
    }

    // pageShot: the picture is of the page of the resource, so the server adds its author and license
    function take(file, pageShot) {
        var mine = ++latest;
        flag.value = pageShot ? 'true' : 'false';
        error.hidden = true;
        if (TYPES.indexOf(file.type) === -1) {
            refuse('Разрешени са само картинки PNG, JPEG и WebP.');
            return;
        }
        submit.disabled = true;
        smaller(file).then(function (blob) {
            if (mine !== latest) return;
            setFile(blob);
            show(blob);
        }).catch(function () {
            if (mine === latest) refuse('Картинката не може да се прочете. Опитайте с друга.');
        }).finally(function () {
            if (mine === latest) submit.disabled = false;
        });
    }

    function pictureIn(transfer) {
        return Array.prototype.find.call((transfer && transfer.files) || [], function (file) {
            return file.type.indexOf('image/') === 0;
        });
    }

    input.addEventListener('change', function () {
        if (input.files[0]) {
            take(input.files[0]);
            return;
        }
        latest++;
        submit.disabled = false;
        show(null);
    });

    document.addEventListener('paste', function (e) {
        var file = pictureIn(e.clipboardData);
        if (file) {
            e.preventDefault();
            take(file);
            return;
        }
        error.textContent = 'В клипборда няма картинка. Копирайте самата картинка, не адреса ѝ.';
        error.hidden = false;
    });

    var page = form.querySelector('[data-page-shot]');
    if (page) {
        // Loaded at once: the browser asks for the tab only right after a click
        import(page.dataset.script).then(function (shots) {
            if (!shots.supported) return;
            page.hidden = false;
            page.querySelector('button').addEventListener('click', async function () {
                var camera;
                error.hidden = true;
                try {
                    camera = await shots.PageCamera.open();
                    var picture = await camera.shoot(page.dataset.url, page.dataset.title, true);
                    take(picture.blob, true);
                } catch (e) {
                    if (e instanceof shots.Stopped) return;
                    error.textContent = e.message;
                    error.hidden = false;
                } finally {
                    if (camera) camera.close();
                }
            });
        });
    }

    // Anywhere on the page: a file dropped beside the field would otherwise open in the browser and leave the page
    document.addEventListener('dragover', function (e) {
        if (Array.prototype.indexOf.call(e.dataTransfer.types, 'Files') !== -1) e.preventDefault();
    });
    document.addEventListener('drop', function (e) {
        if (!e.dataTransfer.files.length) return;
        e.preventDefault();
        var file = pictureIn(e.dataTransfer);
        if (file) {
            take(file);
        } else {
            refuse('Разрешени са само картинки PNG, JPEG и WebP.');
        }
    });
})();
