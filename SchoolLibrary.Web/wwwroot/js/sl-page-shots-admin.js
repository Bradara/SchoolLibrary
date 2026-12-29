// Administration → "Снимки на страниците": photographs the pages one after another (sl-page-shot.js), shows every
// picture, and sends the chosen ones after "Запази". The server checks each again and refuses a resource that already
// has a picture.
import { PageCamera, Stopped, supported } from "./sl-page-shot.js";

const area = document.getElementById("sl-page-shots");

if (area) {
    const start = area.querySelector("[data-start]");
    const save = area.querySelector("[data-save]");
    const status = area.querySelector("[data-status]");
    const token = area.querySelector('input[name="__RequestVerificationToken"]').value;
    const items = [...area.querySelectorAll("[data-page]")].map(element => ({
        element, id: element.dataset.id, url: element.dataset.url, title: element.dataset.title,
        chosen: element.querySelector('input[type="checkbox"]'), blob: null, saved: false
    }));
    const waiting = () => items.filter(item => item.blob && !item.saved);

    const say = (item, text, kind = "text-body-secondary") => {
        const result = item.element.querySelector("[data-result]");
        result.className = "small " + kind;
        result.textContent = text;
    };

    const refresh = () => {
        const chosen = waiting().filter(item => item.chosen.checked).length;
        save.hidden = waiting().length === 0;
        save.disabled = chosen === 0;
        save.querySelector("span").textContent = `Запази избраните (${chosen})`;
        const left = items.filter(item => !item.blob && !item.saved).length;
        start.hidden = left === 0;
        start.querySelector("span").textContent = `Снимай страниците (${left})`;
    };

    const show = (item, { blob, blank }) => {
        const image = item.element.querySelector("img");
        if (item.blob) URL.revokeObjectURL(image.src);
        item.blob = blob;
        image.src = URL.createObjectURL(blob);
        image.hidden = false;
        item.element.querySelector("[data-empty]").hidden = true;
        item.chosen.disabled = false;
        item.chosen.checked = !blank;
        item.element.querySelector("[data-again]").hidden = !supported;
        if (blank) say(item, "Изглежда празна. Снимайте я пак ръчно.", "text-danger");
        else say(item, "Още не е запазена");
    };

    const busy = on => area.querySelectorAll("button, input").forEach(control => {
        if (on) { control.dataset.was = control.disabled; control.disabled = true; } else control.disabled = control.dataset.was === "true";
    });

    async function photograph(list, manual) {
        status.textContent = "";
        let camera, done = 0;
        busy(true);
        try {
            camera = await PageCamera.open();
            for (const item of list) {
                const picture = await camera.shoot(item.url, manual ? item.title : `${done + 1} от ${list.length}: ${item.title}`, manual);
                busy(false); // the controls of this item change for good
                show(item, picture);
                busy(true);
                done++;
            }
            status.textContent = manual ? "Снимката е готова." : `Снимани: ${done}. Прегледайте ги и запазете избраните.`;
        } catch (error) {
            status.textContent = error instanceof Stopped ? `Спряно. Снимани: ${done}.` : error.message;
        } finally {
            camera?.close();
            busy(false);
            refresh();
        }
    }

    async function send(item) {
        const body = new FormData();
        body.append("picture", item.blob, "page.jpg");
        body.append("__RequestVerificationToken", token);
        // the address is made by the server with id 0, which is replaced here
        const response = await fetch(area.dataset.saveUrl.replace(/\/0(?=$|\?)/, "/" + encodeURIComponent(item.id)),
            { method: "POST", body, credentials: "same-origin" });
        if (!response.ok) {
            throw new Error((await response.json().catch(() => ({}))).message || "Сървърът не прие снимката.");
        }
    }

    start.addEventListener("click", () => photograph(items.filter(item => !item.blob && !item.saved), false));
    items.forEach(item => {
        item.element.querySelector("[data-again]").addEventListener("click", () => photograph([item], true));
        item.chosen.addEventListener("change", refresh);
    });

    save.addEventListener("click", async () => {
        const list = waiting().filter(item => item.chosen.checked);
        let done = 0;
        busy(true);
        for (const item of list) {
            status.textContent = `Записва се ${done + 1} от ${list.length}…`;
            try {
                await send(item);
                item.saved = true;
                done++;
                say(item, "Запазена", "text-success");
            } catch (error) {
                say(item, error instanceof TypeError ? "Няма връзка със сайта. Опитайте пак." : error.message, "text-danger");
            }
        }
        busy(false);
        items.filter(item => item.saved).forEach(item => {
            item.chosen.disabled = true;
            item.element.querySelector("[data-again]").hidden = true;
        });
        status.textContent = done === list.length ? `Запазени: ${done}.` : `Запазени: ${done}. Неуспешни: ${list.length - done}.`;
        refresh();
    });

    addEventListener("beforeunload", event => {
        if (waiting().some(item => item.chosen.checked)) event.preventDefault();
    });

    area.querySelector("[data-unsupported]").hidden = supported;
    start.disabled = !supported;
    refresh();
}
