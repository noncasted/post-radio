// ES5 slideshow with image preloading and cross-fades.
window.radioImages = window.radioImages || {};

(function (images) {
    var REFILL_THRESHOLD = 3;

    var state = {
        requestMore: null,
        urls: [],
        index: 0,
        intervalMs: 8000,
        fadeMs: 1000,
        timer: null,
        active: "b",
        pendingRefill: false,
        loading: false,
        slots: null
    };

    function findSlots() {
        var slot = function (name) {
            return {
                main: document.getElementById("image-" + name + "-main"),
                hideTimer: null
            };
        };

        var found = { a: slot("a"), b: slot("b") };

        return (found.a.main && found.b.main) ? found : null;
    }

    function setSlot(slot, url, visible) {
        window.clearTimeout(slot.hideTimer);
        slot.hideTimer = null;

        var image = slot.main;
        if (url !== null)
            image.src = url;

        image.style.opacity = visible ? "1" : "0";
        image.style.pointerEvents = visible ? "auto" : "none";

        if (visible) {
            image.style.visibility = "visible";
            return;
        }

        slot.hideTimer = window.setTimeout(function () {
            slot.hideTimer = null;
            image.style.visibility = "hidden";
        }, state.fadeMs + 50);
    }

    function preload(url, done) {
        if (!url) {
            done(false);
            return;
        }

        var image = new Image();
        var settled = false;
        var settle = function (ok) {
            if (settled)
                return;

            settled = true;
            done(ok);
        };

        image.onload = function () { settle(true); };
        image.onerror = function () { settle(false); };
        image.src = url;

        // A TV that never fires onload must not freeze the slideshow.
        window.setTimeout(function () { settle(false); }, 15000);
    }

    function nextUrl() {
        if (state.index === state.urls.length)
            return null;

        var url = state.urls[state.index];
        state.index++;

        if (state.urls.length - state.index <= REFILL_THRESHOLD && !state.pendingRefill) {
            state.pendingRefill = true;
            state.requestMore();
        }

        return url;
    }

    function step() {
        var slots = state.slots;
        if (!slots || state.loading)
            return;

        var url = nextUrl();

        if (url === null)
            return;

        state.loading = true;
        preload(url, function (ok) {
            if (state.slots !== slots)
                return;

            state.loading = false;
            if (!ok)
                return;

            var incoming = state.active === "a" ? slots.b : slots.a;
            var outgoing = state.active === "a" ? slots.a : slots.b;

            setSlot(incoming, url, true);
            setSlot(outgoing, null, false);
            state.active = state.active === "a" ? "b" : "a";
        });
    }

    function restartTimer() {
        if (state.timer !== null)
            window.clearInterval(state.timer);

        state.timer = window.setInterval(step, state.intervalMs);
    }

    images.start = function (requestMore, urls, options) {
        state.requestMore = requestMore;
        state.slots = findSlots();

        if (options) {
            if (options.intervalMs)
                state.intervalMs = options.intervalMs;

            if (options.fadeMs || options.fadeMs === 0)
                state.fadeMs = options.fadeMs;
        }

        state.urls = urls || [];
        state.index = 0;
        state.pendingRefill = false;
        state.loading = false;
        state.active = "b";
        if (state.slots) {
            var transition = "opacity " + state.fadeMs + "ms ease-in-out";
            state.slots.a.main.style.transition = transition;
            state.slots.b.main.style.transition = transition;
            setSlot(state.slots.a, null, false);
            setSlot(state.slots.b, null, false);
        }

        step();
        restartTimer();
    };

    images.append = function (urls) {
        state.pendingRefill = false;

        if (!state.slots || !urls || !urls.length)
            return;

        state.urls = state.urls.slice(state.index).concat(urls);
        state.index = 0;
    };

    images.dispose = function () {
        if (state.timer !== null) {
            window.clearInterval(state.timer);
            state.timer = null;
        }

        if (state.slots) {
            var slots = [state.slots.a, state.slots.b];

            for (var i = 0; i < slots.length; i++) {
                if (slots[i].hideTimer !== null) {
                    window.clearTimeout(slots[i].hideTimer);
                    slots[i].hideTimer = null;
                }
            }
        }

        state.requestMore = null;
        state.urls = [];
        state.index = 0;
        state.slots = null;
    };
})(window.radioImages);
