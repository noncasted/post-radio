const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const script = fs.readFileSync(path.join(__dirname, "../../frontend/js/radio-chat.js"), "utf8");
const namesScript = fs.readFileSync(path.join(__dirname, "../../frontend/js/radio-chat-names.js"), "utf8");

function mount(storage) {
    const document = new EventTarget();
    const nodes = {};
    function querySelector(selector) {
        const key = selector.replace(/^\[data-chat-(.+)\]$/, "$1");
        const classes = new Set();
        return nodes[key] ??= Object.assign(new EventTarget(), {
            hidden: true, querySelector, setAttribute() {}, select() {},
            focus() { document.activeElement = this; },
            blur() { document.activeElement = null; },
            classList: { contains: cls => classes.has(cls), add: cls => classes.add(cls), remove: cls => classes.delete(cls) }
        });
    }
    const window = {
        localStorage: storage,
        radioChatHistory: () => ({ followsLatest: () => false })
    };
    vm.runInNewContext(namesScript, { window });
    window.radioChatNames.generate = () => "Гость";
    vm.runInNewContext(script, { document, window });
    window.radioChat.mount({ querySelector });
    return { nodes, document };
}

test("chat replaces a saved admin imitation and rejects lookalikes in the name form", () => {
    const store = new Map([["radio.chat.name", "\u0391дмин"]]);
    const { nodes } = mount({ getItem: key => store.get(key), setItem: (key, value) => store.set(key, value) });
    nodes.edit.onclick();
    assert.equal(nodes.name.value, "Гость");

    for (const name of ["\u0391дмин", "Админ", "Aдмин", "Аdmin", "SuperADMIN", "αдМиН", "Ａｄｍｉｎ",
        "𝐀дмин", "Ад\u0301ми\u200bн", "Ａ д M и H", "Adміn", "\u202eнимдА"]) {
        nodes.name.value = name;
        nodes["name-form"].onsubmit({ preventDefault() {} });
        assert.equal(nodes.popup.hidden, false, name);
        assert.match(nodes["name-error"].textContent, /Админ/);
        assert.equal(store.get("radio.chat.name"), "Гость");
    }

    nodes.name.value = "Αлексей";
    nodes["name-form"].onsubmit({ preventDefault() {} });
    assert.equal(store.get("radio.chat.name"), "Αлексей");
});

test("Escape releases chat focus after focusing the input directly", () => {
    const { nodes, document } = mount(null);
    nodes.panel.contains = target => target === nodes.message;
    nodes.message.focus();
    nodes.panel.dispatchEvent(new Event("focusin"));
    document.dispatchEvent(Object.assign(new Event("keydown"), { key: "Escape" }));
    assert.equal(document.activeElement, null);
});

test("the first message click prompts once, saves the name and restores focus", () => {
    const store = new Map();
    const storage = { getItem: key => store.get(key), setItem: (key, value) => store.set(key, value) };
    const { nodes, document } = mount(storage);
    assert.equal(nodes.popup.hidden, true);
    nodes.message.onclick();
    assert.equal(nodes.popup.hidden, false);
    assert.equal(document.activeElement, nodes.name);
    nodes.name.value = "Слушатель";
    nodes["name-form"].onsubmit({ preventDefault() {} });
    assert.equal(document.activeElement, nodes.message);

    const next = mount(storage).nodes;
    next.message.onclick();
    assert.equal(next.popup.hidden, true);
    next.edit.onclick();
    assert.equal(next.popup.hidden, false);
    assert.equal(next.name.value, "Слушатель");
});

test("cancel keeps the suggested name without prompting again when storage is disabled", () => {
    const { nodes, document } = mount(null);
    nodes.message.onclick();
    nodes.cancel.onclick();
    assert.equal(document.activeElement, nodes.message);
    nodes.message.onclick();
    assert.equal(nodes.popup.hidden, true);
    nodes.edit.onclick();
    assert.equal(nodes.name.value, "Гость");
});

test("chat renders only admin attachments, keeps captions as text and retries a failed image once", () => {
    const historyScript = fs.readFileSync(path.join(__dirname, "../../frontend/js/radio-chat-history.js"), "utf8");
    const element = tag => ({
        tag, children: [], setAttribute() {},
        appendChild(child) { this.children.push(child); },
        insertBefore(child) { this.appendChild(child); }
    });
    const document = { createElement: element, createTextNode: text => ({ text }) };
    const log = element("div");
    let retry;
    const window = { setTimeout(callback) { retry = callback; } };
    vm.runInNewContext(historyScript, { window, document });
    const message = { name: "Ведущий", text: "<img>", sentAt: "2026-01-01T12:00:00Z" };
    window.radioChatHistory(log).receive([
        { ...message, id: 1, hasImage: true, isAdmin: false },
        { ...message, id: 2, isAdmin: true },
        { ...message, id: 3, isAdmin: true, hasImage: true }
    ], true);

    const [guest, textOnly, admin] = log.children;
    assert.equal(guest.children.at(-1).text, "<img>");
    assert.equal(textOnly.children.at(-1).text, "<img>");
    assert.equal(admin.children.at(-2).text, "<img>");
    const link = admin.children.at(-1);
    const image = link.children[0];
    assert.equal(link.href, "/api/radio/chat/messages/3/image");
    assert.equal(image.tag, "img");
    assert.equal(image.src, link.href);
    log.contains = node => node === image;
    image.onerror();
    image.src = "";
    retry();
    assert.equal(image.src, link.href);
    assert.equal(image.onerror, null);
});
