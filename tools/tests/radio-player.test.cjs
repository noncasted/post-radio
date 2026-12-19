const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

const scripts = ["radio-core.js", "radio-crossfade.js", "radio-player.js"].map((file) =>
    fs.readFileSync(path.join(__dirname, "../../frontend/js", file), "utf8"));

function setup(play) {
    let now = 0;
    let tick;
    const timers = new Map();
    const document = new EventTarget();
    const makeAudio = () => Object.assign(new EventTarget(), {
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
    const audio = makeAudio();
    const preload = makeAudio();
    document.getElementById = (id) => id === "audio" ? audio : preload;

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
        player, audio, preload, document, selected, finished, blocked,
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

function startFade(radio) {
    radio.audio.currentTime = 161;
    radio.advance(500);
    assert.equal(radio.preload.src, "second");
    assert.equal(radio.preload.paused, true);
    radio.audio.currentTime = 178;
    radio.emit("timeupdate");
    assert.equal(radio.preload.paused, false);
    assert.equal(radio.preload.volume, 0);
    radio.preload.dispatchEvent(new Event("playing"));
    radio.audio.currentTime = 179;
    radio.preload.currentTime = 1;
    radio.advance(1000);
}

test("crossfade keeps the incoming position and swaps the elements on every transition", () => {
    const radio = setup();
    startFade(radio);
    assert.ok(Math.abs(radio.audio.volume - Math.SQRT1_2 / 2) < 0.001);
    assert.ok(Math.abs(radio.preload.volume - radio.audio.volume) < 0.001);
    radio.audio.ended = true;
    radio.emit("ended");
    assert.equal(radio.preload.currentTime, 1);
    assert.equal(radio.preload.volume, 0.5);
    assert.equal(radio.audio.paused, true);
    assert.deepEqual(radio.selected, ["first", "second"]);
    radio.preload.currentTime = 178;
    radio.advance(500);
    radio.audio.dispatchEvent(new Event("playing"));
    radio.audio.currentTime = 2;
    radio.preload.ended = true;
    radio.preload.dispatchEvent(new Event("ended"));
    assert.deepEqual(radio.selected, ["first", "second", "third"]);
    assert.equal(radio.audio.currentTime, 2);
    assert.equal(radio.finished.length, 2);
});

test("pause, volume and playlist changes affect both elements", () => {
    const radio = setup();
    startFade(radio);
    radio.player.setPaused(true);
    assert.ok(radio.audio.paused && radio.preload.paused);
    radio.player.setVolume(0);
    assert.ok(radio.audio.muted && radio.preload.muted);
    radio.player.setVolume(0.8);
    radio.player.setPaused(false);
    assert.ok(!radio.audio.paused && !radio.preload.paused);
    assert.ok(Math.abs(radio.preload.volume - 0.8 * Math.SQRT1_2) < 0.001);
    radio.player.reset();
    assert.ok(radio.audio.paused && radio.preload.paused);
    assert.equal(radio.preload.src, undefined);
});

test("a failed overlap leaves the current volume intact and retries normally at the end", async () => {
    const radio = setup();
    radio.preload.play = () => Promise.reject({ name: "NotAllowedError" });
    radio.audio.currentTime = 178;
    radio.advance(500);
    await Promise.resolve();
    radio.audio.currentTime = 179;
    radio.advance(1000);
    assert.equal(radio.audio.volume, 0.5);
    radio.audio.ended = true;
    radio.emit("ended");
    assert.equal(radio.audio.src, "second");
    assert.deepEqual(radio.blocked, []);
});

test("incoming buffering restores the outgoing volume until playback resumes", () => {
    const radio = setup();
    startFade(radio);
    radio.preload.dispatchEvent(new Event("waiting"));
    assert.equal(radio.audio.volume, 0.5);
    assert.equal(radio.preload.volume, 0);
    radio.audio.currentTime = 179.5;
    radio.preload.dispatchEvent(new Event("playing"));
    radio.audio.currentTime = 179.75;
    radio.advance(250);
    assert.ok(Math.abs(radio.preload.volume - radio.audio.volume) < 0.001);
});

test("manual skip stops the overlap and cancels its scheduled volume changes", () => {
    const radio = setup();
    startFade(radio);
    radio.player.skip();
    radio.advance(500);
    assert.equal(radio.audio.src, "second");
    assert.equal(radio.audio.volume, 0.5);
    assert.ok(radio.preload.paused);
    assert.equal(radio.finished[0].reason, "skip-requested");
});
