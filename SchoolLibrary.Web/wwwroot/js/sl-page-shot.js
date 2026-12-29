// Takes a picture of another site's page for the card of a resource. A script cannot read a page of another site, so
// the browser is asked (once, with its own question to the user) to share this tab: the page is shown in a frame and
// the picture is cut out of the shared image. The frame has a border of a color that nothing else on the page has; it
// tells where the frame is in the image and that the right tab was shared.
const BORDER = 10;              // px, as in the CSS of .sl-page-shot-frame
const PAGE = { width: 1024, height: 576 };
const SHOT = { width: 960, height: 540 };
const LOAD_LIMIT = 15000;
const SETTLE_LIMIT = 12000;
const SLOW_PAGES = /(^|\.)(geogebra\.org|scratch\.mit\.edu)$/; // show an empty page before their applets start

export const supported = !!(navigator.mediaDevices && navigator.mediaDevices.getDisplayMedia);

/** The user stopped the work: with the button, with Esc or from the browser. */
export class Stopped extends Error { }

const wait = ms => new Promise(resolve => setTimeout(resolve, ms));

function build() {
    const dialog = document.createElement("dialog");
    dialog.className = "sl-page-shot";
    dialog.setAttribute("aria-label", "Снимане на страница");
    dialog.innerHTML = '<div class="sl-page-shot-bar"><span class="me-auto text-truncate" role="status"></span>'
        + '<button type="button" class="btn btn-light" data-take hidden><i class="bi bi-camera" aria-hidden="true"></i> Снимай</button>'
        + '<button type="button" class="btn btn-outline-light" data-stop>Спри</button></div>'
        + '<div class="sl-page-shot-area"><div class="sl-page-shot-frame"></div></div>';
    document.body.append(dialog);
    return dialog;
}

export class PageCamera {
    /** Asks for the shared tab; must be called right after a click. */
    static async open() {
        let stream;
        try {
            stream = await navigator.mediaDevices.getDisplayMedia({
                video: { cursor: "never" }, audio: false,
                preferCurrentTab: true, selfBrowserSurface: "include", surfaceSwitching: "exclude"
            });
        } catch (error) {
            throw error.name === "NotAllowedError"
                ? new Error("Браузърът не получи разрешение да снима раздела.")
                : new Error("Този браузър не може да снима раздела.");
        }
        const camera = new PageCamera(stream);
        try {
            await camera.video.play();
        } catch (error) {
            camera.close();
            throw error;
        }
        return camera;
    }

    constructor(stream) {
        this.stream = stream;
        this.video = document.createElement("video");
        this.video.muted = true;
        this.video.srcObject = stream;
        this.canvas = document.createElement("canvas");
        this.dialog = build();
        this.frame = this.dialog.querySelector(".sl-page-shot-frame");
        this.stopped = new Promise((_, reject) => {
            const stop = () => { this.isStopped = true; reject(new Stopped()); };
            stream.getVideoTracks()[0].addEventListener("ended", stop);
            this.dialog.querySelector("[data-stop]").addEventListener("click", stop);
            this.dialog.addEventListener("cancel", event => { event.preventDefault(); stop(); });
        });
        this.stopped.catch(() => { });
        this.fit = () => {
            const area = this.dialog.querySelector(".sl-page-shot-area").getBoundingClientRect();
            const scale = Math.min(1.5, (area.width - 2 * BORDER) / PAGE.width, (area.height - 2 * BORDER) / PAGE.height);
            this.frame.style.width = Math.floor(PAGE.width * scale) + 2 * BORDER + "px";
            this.frame.style.height = Math.floor(PAGE.height * scale) + 2 * BORDER + "px";
            this.frame.style.setProperty("--scale", scale);
        };
        addEventListener("resize", this.fit);
        this.dialog.showModal();
        this.fit();
    }

    /**
     * Shows the page and returns { blob, blank }. With manual the user takes the picture with the button, after
     * scrolling or closing a window of the page; otherwise it is taken when the page stops changing.
     */
    async shoot(url, text, manual = false) {
        this.dialog.querySelector('[role="status"]').textContent = text;
        const take = this.dialog.querySelector("[data-take]");
        take.hidden = !manual;
        const page = document.createElement("iframe");
        page.title = "Страницата, която се снима";
        page.referrerPolicy = "strict-origin-when-cross-origin";
        // A page must not lead this one away; the PDF viewer of the browser does not work in a sandbox
        if (!/\.pdf$/i.test(new URL(url).pathname)) {
            page.setAttribute("sandbox", "allow-scripts allow-same-origin allow-forms allow-popups");
        }
        const loaded = new Promise(resolve => page.addEventListener("load", resolve, { once: true }));
        page.src = url;
        this.frame.replaceChildren(page);
        try {
            if (manual) {
                take.focus();
                await Promise.race([this.stopped, new Promise(resolve => take.addEventListener("click", resolve, { once: true }))]);
                await wait(200);
            } else {
                await Promise.race([this.stopped, loaded, wait(LOAD_LIMIT)]);
                await Promise.race([this.stopped, this.settle(SLOW_PAGES.test(new URL(url).hostname) ? 7000 : 1500)]);
            }
            const box = await Promise.race([this.stopped, this.locate()]);
            return await this.cut(box);
        } finally {
            take.hidden = true;
            this.frame.replaceChildren();
        }
    }

    // Until two looks in a row are the same and not empty
    async settle(least) {
        const start = performance.now();
        await wait(least);
        let last = this.look();
        while (performance.now() - start < least + SETTLE_LIMIT && !this.isStopped) {
            await wait(700);
            const now = this.look();
            const same = now && last && !now.some((value, i) => Math.abs(value - last[i]) > 12);
            if (same && !isBlank(now)) return;
            last = now;
        }
    }

    // A small copy of the frame, to compare; null while the frame is not in the image
    look() {
        const box = this.find();
        if (!box) return null;
        const small = document.createElement("canvas");
        small.width = 64;
        small.height = 36;
        const context = small.getContext("2d", { willReadFrequently: true });
        context.drawImage(this.video, box.x, box.y, box.width, box.height, 0, 0, 64, 36);
        return context.getImageData(0, 0, 64, 36).data;
    }

    // Shared images stand still while the tab is hidden, so this waits a little for the frame to appear
    async locate() {
        for (let i = 0; i < 20; i++) {
            const box = this.find();
            if (box) return box;
            await wait(250);
        }
        throw new Error("Рамката не се вижда в споделеното. Споделете текущия раздел и го оставете отворен отпред.");
    }

    // The inside of the colored border, in pixels of the shared image
    find() {
        const { videoWidth: width, videoHeight: height } = this.video;
        if (!width || !height) return null;
        this.canvas.width = width;
        this.canvas.height = height;
        const context = this.canvas.getContext("2d", { willReadFrequently: true });
        context.drawImage(this.video, 0, 0);
        const data = context.getImageData(0, 0, width, height).data;
        const marked = i => data[i] > 200 && data[i + 1] < 70 && data[i + 2] > 200;
        const columns = new Uint32Array(width), rows = new Uint32Array(height);
        for (let y = 0, i = 0; y < height; y++) {
            for (let x = 0; x < width; x++, i += 4) {
                if (marked(i)) { columns[x]++; rows[y]++; }
            }
        }
        // The sides of the border are long lines; a few pixels of the same color elsewhere do not count
        const ends = (counts, least) => [counts.findIndex(n => n >= least), counts.findLastIndex(n => n >= least)];
        const [left, right] = ends(columns, height * 0.2), [top, bottom] = ends(rows, width * 0.2);
        if (left < 0 || top < 0 || right - left < 200 || bottom - top < 100) return null;
        const outer = this.frame.getBoundingClientRect();
        const scale = (right - left + 1) / outer.width;
        if (Math.abs((bottom - top + 1) / outer.height / scale - 1) > 0.04) return null;
        const inset = Math.ceil(BORDER * scale) + 1;
        return { x: left + inset, y: top + inset, width: right - left + 1 - 2 * inset, height: bottom - top + 1 - 2 * inset };
    }

    async cut(box) {
        const picture = document.createElement("canvas");
        picture.width = SHOT.width;
        picture.height = SHOT.height;
        const context = picture.getContext("2d");
        context.imageSmoothingQuality = "high";
        context.drawImage(this.video, box.x, box.y, box.width, box.height, 0, 0, SHOT.width, SHOT.height);
        const blank = isBlank(this.look() ?? []);
        const blob = await new Promise(resolve => picture.toBlob(resolve, "image/jpeg", 0.85));
        if (!blob) throw new Error("Снимката не можа да се направи.");
        return { blob, blank };
    }

    close() {
        removeEventListener("resize", this.fit);
        this.stream.getTracks().forEach(track => track.stop());
        this.video.srcObject = null;
        this.dialog.close();
        this.dialog.remove();
    }
}

// Almost everything in one color: the page did not open or has not started yet
function isBlank(data) {
    const counts = new Map();
    for (let i = 0; i < data.length; i += 4) {
        const color = (data[i] >> 4) << 8 | (data[i + 1] >> 4) << 4 | data[i + 2] >> 4;
        counts.set(color, (counts.get(color) ?? 0) + 1);
    }
    return data.length === 0 || Math.max(...counts.values()) > data.length / 4 * 0.97;
}
