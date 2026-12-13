const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const script = fs.readFileSync(path.join(__dirname, "../../frontend/js/radio-chat.js"), "utf8");

function mount(storage) {
    const document = new EventTarget();
    const nodes = {};
    function querySelector(selector) {
        const key = selector.replace(/^\[data-chat-(.+)\]$/, "$1");
        return nodes[key] ??= {
            hidden: true, querySelector, setAttribute() {}, select() {},
            focus() { document.activeElement = this; },
            classList: { contains() { return false; }, add() {} }
        };
    }
    const window = {
        localStorage: storage,
        radioChatNames: { generate: () => "Гость", isReserved: () => false },
        radioChatHistory: () => ({ followsLatest: () => false })
    };
    vm.runInNewContext(script, { document, window });
    window.radioChat.mount({ querySelector });
    return { nodes, document };
}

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
