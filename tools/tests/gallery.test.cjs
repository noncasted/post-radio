const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const script = fs.readFileSync(path.join(__dirname, "../../frontend/pictures/gallery.js"), "utf8");

async function gallery(t, fetchImage) {
    t.mock.timers.enable({ apis: ["setTimeout", "Date"] });
    const pictures = Array.from({ length: 528 }, (_, i) => ({
        id: String(i), url: "/image/" + i, sizeBytes: 12345, description: "Фото " + i
    }));
    const nodes = {};
    class Element {
        children = [];
        append(child) { this.children.push(child); }
        replaceChildren() { this.children = []; }
        removeAttribute(name) { delete this[name]; }
        async decode() {}
    }
    const context = {
        setTimeout, clearTimeout, Date, AbortController, Image: Element,
        URL: { createObjectURL: value => value, revokeObjectURL() {} },
        location: { hostname: "pictures.post-radio.ru", hash: "" },
        document: {
            getElementById: id => nodes[id] ??= new Element(),
            createElement: () => new Element()
        },
        window: { addEventListener() {}, scrollTo() {} },
        fetch: async (url, options) => url === "/api/radio/pictures"
            ? { ok: true, json: async () => pictures }
            : fetchImage(url, options)
    };
    await vm.runInNewContext(script, context);
    return {
        nodes, context,
        images: () => nodes.grid.children.map(link => link.children[0].src),
        async tick(ms) {
            t.mock.timers.tick(ms);
            await new Promise(resolve => setImmediate(resolve));
        }
    };
}

const ok = url => ({ ok: true, blob: async () => url });
const limited = { status: 429, headers: { get: () => "5" } };

test("rapid navigation loads only the final page and retries 429 after Retry-After", async t => {
    const requests = [];
    const g = await gallery(t, url => {
        requests.push(url);
        return Date.now() < 5000 ? limited : ok(url);
    });
    for (let i = 0; i < 13; i++)
        g.nodes.forward.onclick();

    await g.tick(160);
    assert.equal(requests.length, 4);
    await g.tick(4999);
    assert.equal(requests.length, 4);
    await g.tick(1);
    assert.equal(g.nodes.page.textContent, "14 / 44");
    assert.deepEqual(g.images(), Array.from({ length: 12 }, (_, i) => "/image/" + (156 + i)));
    assert.equal(g.nodes.status.hidden, true);
});

test("changing views cancels stale loads and retains the original download URL", async t => {
    const signals = [];
    const g = await gallery(t, (url, { signal }) => {
        signals.push(signal);
        return signals.length <= 4 ? limited : ok(url);
    });
    await g.tick(160);
    g.context.location.hash = "#42";
    g.context.render();
    assert.ok(signals.every(signal => signal.aborted));
    await g.tick(0);
    await g.tick(5000);
    assert.equal(signals.length, 5);
    assert.equal(g.nodes.original.src, "/image/42");
    assert.equal(g.nodes.download.href, "/image/42");
    assert.equal(g.nodes.original.alt, "Фото 42");
});

test("the rolling request budget is shared across pages", async t => {
    let count = 0;
    const g = await gallery(t, url => {
        count++;
        return ok(url);
    });
    await g.tick(160);
    for (let i = 0; i < 3; i++) {
        g.nodes.forward.onclick();
        await g.tick(200);
    }
    assert.equal(count, 35);
    await g.tick(5000);
    assert.equal(count, 47);
    assert.equal(g.images()[11], "/image/47");
});
