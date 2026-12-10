const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const scripts = ["radio-core.js", "radio-player.js"].map((file) =>
    fs.readFileSync(path.join(__dirname, "../../frontend/js", file), "utf8"));

function setup(play) {
    let now = 0;
    let tick;
    const timers = new Map();
    const document = new EventTarget();
    const audio = Object.assign(new EventTarget(), {
        currentTime: 0,
        duration: 180,
        paused: true,
        readyState: 4,
        HAVE_FUTURE_DATA: 3,
        play() {
            this.paused = false;
            return play && play();
        },
        pause() { this.paused = true; },
        load() {
            this.currentTime = 0;
            this.ended = false;
            this.error = null;
        },
        removeAttribute() { delete this.src; }
    });
    document.getElementById = (id) => id === "audio" ? audio : null;

    const context = {
        document,
        navigator: { userAgent: "test" },
        performance: { now: () => now },
        setInterval: (callback) => { tick = callback; },
        setTimeout(callback, delay) {
            const id = Symbol();
            timers.set(id, { callback, at: now + delay });
            return id;
        },
        clearTimeout: (id) => timers.delete(id),
        radioPresence: { start() {}, playing() {}, pause() {} },
        radioScreenWakeLock: { attach() {}, detach() {} }
    };
    context.window = context;
    vm.createContext(context);
    scripts.forEach((script) => vm.runInContext(script, context));

    const player = context.radioPlayer;
    const selected = [];
    const finished = [];
    const blocked = [];
    player.init({
        onQueueStarved() {},
        onTrackSelected: (track) => selected.push(track.url),
        onTrackStarted() {},
        onPlayBlocked: (track, diagnostics) => blocked.push({ track, diagnostics }),
        onTrackFinished: (track, reason, diagnostics, reconnecting) =>
            finished.push({ reason, diagnostics, reconnecting })
    });
    player.enqueue(["first", "second", "third", "fourth"].map((url) => ({ url })));
    player.start();

    return {
        player, audio, document, selected, finished, blocked,
        advance(ms) {
            now += ms;
            for (const [id, timer] of timers) {
                if (timer.at <= now) {
                    timers.delete(id);
                    timer.callback();
                }
            }
            tick();
        },
        emit(name) { audio.dispatchEvent(new Event(name)); }
    };
}

test("a background track with a frozen position advances immediately after the timeout", () => {
    const radio = setup();
    radio.audio.currentTime = 10;
    radio.advance(500);
    radio.document.hidden = true;
    radio.document.dispatchEvent(new Event("visibilitychange"));
    radio.advance(15000);

    assert.deepEqual(radio.selected, ["first", "second"]);
    assert.equal(radio.finished[0].reason, "progress-timeout");
    assert.equal(radio.finished[0].diagnostics.hiddenSeconds, 15);
});

test("readiness and timeupdate without position changes cannot keep a track alive", () => {
    const radio = setup();
    for (let second = 0; second < 20; second++) {
        radio.emit("canplay");
        radio.emit("playing");
        radio.emit("timeupdate");
        radio.advance(1000);
    }

    assert.deepEqual(radio.selected, ["first", "second"]);
    assert.equal(radio.finished[0].reason, "startup-timeout");
});

test("a buffer underrun has the same recovery deadline as any other stall", () => {
    const radio = setup();
    radio.audio.currentTime = 10;
    radio.advance(500);
    radio.audio.readyState = 2;
    radio.emit("waiting");
    radio.advance(15000);

    assert.deepEqual(radio.selected, ["first", "second"]);
    assert.equal(radio.finished[0].reason, "buffering-timeout");
});

test("normal suspend, sparse background ticks and manual pause keep the current track", () => {
    const radio = setup();
    radio.emit("suspend");
    radio.document.hidden = true;
    radio.document.dispatchEvent(new Event("visibilitychange"));
    radio.audio.currentTime = 25;
    radio.advance(25000);
    radio.player.setPaused(true);
    radio.advance(25000);
    radio.player.setPaused(false);
    radio.advance(1000);

    assert.deepEqual(radio.selected, ["first"]);
    assert.deepEqual(radio.finished, []);
});

test("repeated media errors back off after two immediate skips", () => {
    const radio = setup();
    for (let attempt = 0; attempt < 3; attempt++) {
        radio.audio.error = { code: 2, message: "timeout" };
        radio.emit("error");
    }

    assert.deepEqual(radio.selected, ["first", "second", "third"]);
    assert.equal(radio.finished[2].reconnecting, true);
    radio.advance(4999);
    assert.equal(radio.selected.length, 3);
    radio.advance(1);
    assert.equal(radio.selected[3], "fourth");
});

test("obsolete play rejection cannot skip a resumed track", async () => {
    let rejectOldPlay;
    const pending = new Promise((resolve, reject) => { rejectOldPlay = reject; });
    let calls = 0;
    const radio = setup(() => calls++ === 0 ? pending : Promise.resolve());
    radio.player.setPaused(true);
    radio.player.setPaused(false);
    rejectOldPlay({ name: "AbortError" });
    await Promise.resolve();

    assert.deepEqual(radio.selected, ["first"]);
    assert.deepEqual(radio.finished, []);
});

test("autoplay denial is reported and waits for the user", async () => {
    const radio = setup(() => Promise.reject({ name: "NotAllowedError" }));
    await Promise.resolve();
    radio.advance(30000);

    assert.deepEqual(radio.selected, ["first"]);
    assert.equal(radio.blocked[0].diagnostics.playErrorName, "NotAllowedError");
    assert.deepEqual(radio.finished, []);
});
