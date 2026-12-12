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

function showPage(number) {
    page = number;
    const start = page * pageSize;
    const pages = Math.ceil(pictures.length / pageSize);
    const grid = byId("grid");
    grid.replaceChildren();
    pictures.slice(start, start + pageSize).forEach((picture, offset) => {
        const link = document.createElement("a");
        link.href = "#" + picture.id;
        const image = new Image();
        image.loading = "lazy";
        image.alt = picture.description || "Фон " + (start + offset + 1);
        image.src = picture.url;
        link.append(image);
        grid.append(link);
    });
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
    message("");
    if (index < 0) {
        if (id)
            message("Этот фон больше не доступен. Выберите другой из галереи.");
        original.removeAttribute("src");
        showPage(page);
        return;
    }

    page = Math.floor(index / pageSize);
    const picture = pictures[index];
    const total = pictures.length;
    byId("position").textContent = (index + 1) + " / " + total;
    byId("previous").href = "#" + pictures[(index + total - 1) % total].id;
    byId("next").href = "#" + pictures[(index + 1) % total].id;
    byId("description").textContent = picture.description || "";
    const size = (picture.sizeBytes / 1048576).toLocaleString("ru", { maximumFractionDigits: 2 });
    byId("details").textContent = size + " МБ";
    original.onload = () => {
        const resolution = original.naturalWidth + " × " + original.naturalHeight;
        byId("details").textContent = resolution + "  ·  " + size + " МБ";
    };
    original.onerror = () => {
        if (original.hasAttribute("src"))
            message("Не удалось показать фон. Попробуйте скачать оригинал.");
    };
    original.alt = picture.description || "Фон " + (index + 1);
    original.src = picture.url;
    byId("download").href = picture.url;
    window.scrollTo(0, 0);
}

async function start() {
    try {
        const response = await fetch("/api/radio/pictures");
        if (response.status === 429)
            return message("Слишком много запросов. Обновите страницу через 5 секунд.");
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
