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
        if (state.urls.length === 0)
            return null;

        var url = state.urls[state.index % state.urls.length];
        state.index++;

        if (state.urls.length - state.index <= REFILL_THRESHOLD && !state.pendingRefill) {
            state.pendingRefill = true;
            state.requestMore();
        }

        return url;
    }

    function step() {
        if (!state.slots)
            return;

        var url = nextUrl();

        if (url === null)
            return;

        preload(url, function (ok) {
            if (!ok || !state.slots)
                return;

            var incoming = state.active === "a" ? state.slots.b : state.slots.a;
            var outgoing = state.active === "a" ? state.slots.a : state.slots.b;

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

        if (!urls || !urls.length)
            return;

        // Keep the list bounded: drop what has already been shown.
        if (state.index > 0 && state.urls.length > 200) {
            state.urls = state.urls.slice(state.index);
            state.index = 0;
        }

        for (var i = 0; i < urls.length; i++)
            state.urls.push(urls[i]);

        if (state.timer === null)
            restartTimer();

        if (state.urls.length === urls.length)
            step();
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
