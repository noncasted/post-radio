const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const script = fs.readFileSync(path.join(__dirname,
    "../../backend/Orchestration/ConsoleGateway/wwwroot/js/console-chat.js"), "utf8");

function composer() {
    class DataTransfer {
        files = [];
        items = { add: file => this.files.push(file) };
    }
    const window = {};
    vm.runInNewContext(script, { window, Event, DataTransfer });
    const form = new EventTarget();
    form.input = new EventTarget();
    form.querySelector = () => form.input;
    window.consoleChat.attachComposer(form);
    form.paste = (...files) => {
        const event = new Event("paste", { cancelable: true });
        event.clipboardData = { files };
        form.dispatchEvent(event);
        return event.defaultPrevented;
    };
    return form;
}

test("pasting an image uses the current Blazor file input even after clearing an attachment", () => {
    const form = composer();
    for (const type of ["image/png", "image/gif"]) {
        form.input = new EventTarget();
        let changes = 0;
        form.input.addEventListener("change", () => changes++);
        const image = { type };
        assert.equal(form.paste(image), true);
        assert.deepEqual(form.input.files, [image]);
        assert.equal(changes, 1);
    }
});

test("plain text paste stays native and paste cannot replace an upload in progress", () => {
    const form = composer();
    const original = [{ type: "image/png" }];
    form.input.files = original;
    assert.equal(form.paste(), false);
    assert.equal(form.paste({ type: "text/plain" }), false);
    form.input.disabled = true;
    assert.equal(form.paste({ type: "image/jpeg" }), true);
    assert.equal(form.input.files, original);
});
