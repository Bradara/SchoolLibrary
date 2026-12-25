// Administration → "Миниатюри на документите": draws the first page of every PDF (sl-pdf-cover.js) and the beginning
// of every Markdown document (sl-document-cover.js) without a cover in this browser and sends each picture to the
// server, one at a time. The server checks the picture again (type from the bytes, size) and refuses a document that
// already has a cover.
import { readPdf } from "./sl-pdf-cover.js";
import { drawMarkdown } from "./sl-document-cover.js";

const area = document.getElementById("sl-document-covers");

function token() {
    const input = document.querySelector('#sl-document-covers-token input[name="__RequestVerificationToken"]');
    return input ? input.value : "";
}

function saveUrl(id) {
    // the address is made by the server with id 0, which is replaced here
    return area.dataset.saveUrl.replace(/\/0(?=$|\?)/, "/" + encodeURIComponent(id));
}

async function draw(item, base) {
    if (item.dataset.markdown !== "true") {
        return (await readPdf(item.dataset.url, base)).cover;
    }
    const response = await fetch(item.dataset.url, { credentials: "same-origin" });
    if (!response.ok) {
        throw new Error("Файлът липсва.");
    }
    return drawMarkdown(await response.text(), area.dataset.previewUrl, token());
}

async function makeCover(item, base) {
    const result = item.querySelector("[data-document-cover-result]");
    result.className = "small text-muted";
    result.textContent = "Рисува се…";
    try {
        const cover = await draw(item, base);
        if (!cover) {
            throw new Error("Миниатюрата не можа да се нарисува.");
        }

        const body = new FormData();
        body.append("picture", cover, "cover.jpg");
        body.append("__RequestVerificationToken", token());
        const response = await fetch(saveUrl(item.dataset.id), { method: "POST", body, credentials: "same-origin" });
        const answer = await response.json().catch(() => ({}));
        if (!response.ok) {
            throw new Error(answer.message || "Сървърът не прие обложката.");
        }

        const img = item.querySelector("img");
        img.src = URL.createObjectURL(cover);
        img.classList.remove("d-none");
        result.className = "small text-success";
        result.textContent = "Готово";
        return true;
    } catch (error) {
        result.className = "small text-danger";
        result.textContent = error && error.name === "PasswordException"
            ? "Защитен с парола"
            : (error && error.message) || "Грешка";
        return false;
    }
}

if (area) {
    const start = document.getElementById("sl-document-covers-start");
    const status = document.getElementById("sl-document-covers-status");
    const items = [...area.querySelectorAll("[data-document-cover-item]")];
    start.disabled = false;

    start.addEventListener("click", async () => {
        start.disabled = true;
        let done = 0;
        let failed = 0;
        for (const item of items) {
            if (item.dataset.done === "true") {
                continue;
            }
            status.textContent = `${done + failed + 1} от ${items.length}…`;
            if (await makeCover(item, area.dataset.pdfjsBase)) {
                item.dataset.done = "true";
                done++;
            } else {
                failed++;
            }
        }
        status.textContent = failed
            ? `Готови: ${done}. Неуспешни: ${failed} (може да опитате пак).`
            : `Готови: ${done}.`;
        start.disabled = failed === 0;
    });
}
