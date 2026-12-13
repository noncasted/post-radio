"use strict";

const byId = id => document.getElementById(id);
const pageSize = 12;
const statusLine = byId("status");
const original = byId("original");
let pictures = [];
let page = 0;

if (location.hostname.startsWith("pictures."))
    byId("radio").href = "https://" + location.hostname.slice("pictures.".length) + "/";

function message(text) {
    statusLine.hidden = !text;
    statusLine.textContent = text;
}

// Оставляем запас для радио, скачивания оригиналов и других вкладок.
const requestTimes = [];
let retryAfter = 0;
let loading = new AbortController();
let pending;

function resetLoading() {
    clearTimeout(pending);
    loading.abort();
    loading = new AbortController();
    original.removeAttribute("src");
    message("");
}

async function request(url, signal) {
    let retries = 0;
    for (;;) {
        signal.throwIfAborted();
        const now = Date.now();
        while (requestTimes.length && requestTimes[0] <= now - 5000)
            requestTimes.shift();

        const ready = Math.max(retryAfter, requestTimes.length >= 36 ? requestTimes[0] + 5000 : 0);
        if (ready > now) {
            message("Загрузка продолжится через несколько секунд…");
            await new Promise(resolve => setTimeout(resolve, ready - now));
            continue;
        }

        requestTimes.push(now);
        let response;
        try {
            response = await fetch(url, { signal });
        } catch (error) {
            if (signal.aborted || retries >= 3)
                throw error;
        }

        if (response?.status === 429) {
            const seconds = Number(response.headers.get("Retry-After")) || 5;
            retryAfter = Math.max(retryAfter, Date.now() + seconds * 1000);
        } else if (!response || (response.status >= 500 && retries < 3)) {
            retryAfter = Math.max(retryAfter, Date.now() + 1000 * 2 ** retries++);
        } else {
            return response;
        }
    }
}

function loadPictures(items, delay = 0) {
    const initialMessage = statusLine.textContent;
    const { signal } = loading;
    let failed = false;

    async function worker() {
        while (!signal.aborted && items.length) {
            const { image, url } = items.shift();
            try {
                const response = await request(url, signal);
                if (!response.ok)
                    throw new Error(response.status);
                const blob = await response.blob();
                if (signal.aborted)
                    return;

                const src = URL.createObjectURL(blob);
                signal.addEventListener("abort", () => URL.revokeObjectURL(src), { once: true });
                image.src = src;
                await image.decode();
                if (image === original && !signal.aborted) {
                    const resolution = image.naturalWidth + " × " + image.naturalHeight;
                    byId("details").textContent = resolution + "  ·  " + byId("details").textContent;
                }
            } catch {
                if (!signal.aborted) {
                    image.removeAttribute("src");
                    failed = true;
                }
            }
        }
    }

    pending = setTimeout(async () => {
        await Promise.all(Array.from({ length: Math.min(4, items.length) }, worker));
        if (!signal.aborted)
            message(failed ? "Не все изображения загрузились. Попробуйте обновить страницу." : initialMessage);
    }, delay);
}

function showPage(number, notice = "") {
    resetLoading();
    message(notice);
    const items = [];
    page = number;
    const start = page * pageSize;
    const pages = Math.ceil(pictures.length / pageSize);
    const grid = byId("grid");
    grid.replaceChildren();
    pictures.slice(start, start + pageSize).forEach((picture, offset) => {
        const link = document.createElement("a");
        link.href = "#" + picture.id;
        const image = new Image();
        image.alt = picture.description || "Фон " + (start + offset + 1);
        items.push({ image, url: picture.url });
        link.append(image);
        grid.append(link);
    });
    loadPictures(items, 160);
    byId("count").textContent = pictures.length;
    byId("page").textContent = (page + 1) + " / " + pages;
    byId("back").disabled = page === 0;
    byId("forward").disabled = page + 1 === pages;
    window.scrollTo(0, 0);
}

function render() {
    const id = location.hash.slice(1);
    const index = pictures.findIndex(picture => picture.id === id);
    byId("collection").hidden = index >= 0;
    byId("viewer").hidden = index < 0;
    if (index < 0) {
        showPage(page, id ? "Этот фон больше не доступен. Выберите другой из галереи." : "");
        return;
    }

    resetLoading();
    page = Math.floor(index / pageSize);
    const picture = pictures[index];
    const total = pictures.length;
    byId("position").textContent = (index + 1) + " / " + total;
    byId("previous").href = "#" + pictures[(index + total - 1) % total].id;
    byId("next").href = "#" + pictures[(index + 1) % total].id;
    const size = (picture.sizeBytes / 1048576).toLocaleString("ru", { maximumFractionDigits: 2 });
    byId("details").textContent = size + " МБ";
    original.alt = picture.description || "Фон " + (index + 1);
    loadPictures([{ image: original, url: picture.url }]);
    byId("download").href = picture.url;
    window.scrollTo(0, 0);
}

async function start() {
    try {
        const response = await request("/api/radio/pictures", loading.signal);
        if (!response.ok)
            throw new Error(response.status);
        pictures = await response.json();
    } catch {
        return message("Не удалось загрузить галерею. Обновите страницу чуть позже.");
    }

    if (!pictures.length)
        return message("Пока нет доступных фонов.");

    byId("back").onclick = () => showPage(page - 1);
    byId("forward").onclick = () => showPage(page + 1);
    window.addEventListener("hashchange", render);
    window.addEventListener("keydown", event => {
        if (byId("viewer").hidden || event.altKey || event.ctrlKey || event.metaKey)
            return;
        if (event.key === "Escape")
            location.hash = "";
        if (event.key === "ArrowRight")
            byId("next").click();
        if (event.key === "ArrowLeft")
            byId("previous").click();
    });
    render();
}

start();
